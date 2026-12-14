using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    internal static partial class HandbookCategoryManager
    {
        internal static bool ShouldDisplayEverythingGroupsCategory => createEverythingGrouped
            && orderedCategories.Contains(EverythingGroupsDisplayCategoryCode);

        internal static string GetEverythingGroupsCategoryCode()
        {
            return createEverythingGrouped ? EverythingGroupsDisplayCategoryCode : null;
        }

        /// <summary>
        /// True for tabs the mod rebuilds from scratch (Everything (Auto) and the wood, stone and
        /// ceramic variant tabs). Groups made or changed there would be dropped on the next
        /// rebuild, so group creation is refused in them. A group opened from one of these tabs
        /// counts as the tab itself.
        /// </summary>
        internal static bool IsAutoBuiltCategory(GuiDialogHandbook dialog, string categoryCode)
        {
            if (string.IsNullOrEmpty(categoryCode))
            {
                return false;
            }

            if (TryGetGroupReturnCategory(dialog, categoryCode, out string returnCategory))
            {
                categoryCode = returnCategory;
            }

            return string.Equals(categoryCode, EverythingGroupsDisplayCategoryCode, StringComparison.Ordinal)
                || string.Equals(categoryCode, WoodGroupDisplayCategoryCode, StringComparison.Ordinal)
                || string.Equals(categoryCode, StoneGroupDisplayCategoryCode, StringComparison.Ordinal)
                || string.Equals(categoryCode, CeramicGroupDisplayCategoryCode, StringComparison.Ordinal);
        }

        private static bool RejectGroupEditInAutoBuiltCategory(GuiDialogHandbook dialog, string categoryCode)
        {
            if (!IsAutoBuiltCategory(dialog, categoryCode))
            {
                return false;
            }

            string tabCode = TryGetGroupReturnCategory(dialog, categoryCode, out string returnCategory) ? returnCategory : categoryCode;
            string tabName = tabCode != null && displayNameByCategory.TryGetValue(tabCode, out string name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : "This tab";

            string template = Lang.GetMatchingIfExists("enhancedhandbook:groups-autobuilt-blocked");
            if (string.IsNullOrWhiteSpace(template))
            {
                template = "[Enhanced Handbook] {0} is built automatically, so groups can't be made or changed there (they would be lost). Switch to one of your own tabs to make a group.";
            }

            capi?.ShowChatMessage(string.Format(template, tabName));
            return true;
        }

        private sealed class HandbookGroupingCandidate
        {
            internal HandbookGroupingCandidate(GuiHandbookItemStackPage page)
            {
                Page = page;
                GroupingCode = GetCodeForHandbookGrouping(page.Stack);
                Wildcards = GetHandbookGroupWildcards(page.Stack)
                    .OrderBy(location => location.ToString(), StringComparer.Ordinal)
                    .ToList();
                ExplicitKey = string.Join("|", Wildcards.Select(location => location.ToString()));
                Title = GetLocalizedPageTitle(page);
                Variant = page.Stack.Collectible.Variant == null
                    ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : page.Stack.Collectible.Variant.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
                StackAttributeKey = page.Stack.Attributes?.ToJsonToken() ?? string.Empty;
                TryParseVariantTemplate(page.Stack.Collectible.Code.Path, Variant, out string root, out List<string> order);
                TemplateRoot = root;
                VariantOrder = order ?? new List<string>();
                VariantTuple = string.Join("\u001f", VariantOrder.Select(key => Variant.TryGetValue(key, out string value) ? value : string.Empty));
                DressType = GetArmorDressType(page.Stack);
            }

            internal GuiHandbookItemStackPage Page { get; }

            internal AssetLocation GroupingCode { get; }

            internal List<AssetLocation> Wildcards { get; }

            internal string ExplicitKey { get; }

            internal string Title { get; }

            internal Dictionary<string, string> Variant { get; }

            internal string StackAttributeKey { get; }

            internal string TemplateRoot { get; }

            internal List<string> VariantOrder { get; }

            internal string VariantTuple { get; }

            internal EnumCharacterDressType? DressType { get; }

            internal string SchemaKey => TemplateRoot == null
                ? null
                : string.Join("|", Page.Stack.Collectible.Code.Domain, Page.Stack.Class.ToString(), TemplateRoot, string.Join(",", VariantOrder));
        }

        private sealed class HandbookGroupProposal
        {
            internal string Kind;
            internal string Key;
            internal string Concept;
            internal List<AssetLocation> Wildcards = new();
            internal List<HandbookGroupingCandidate> Members = new();
            internal HashSet<HandbookGroupingCandidate> Owners = new();
            internal int Specificity;
        }

        private static List<VariantGroupCreationInfo> CollectDefaultHandbookGroupInfos(IEnumerable<GuiHandbookPage> allPages)
        {
            var groups = new List<VariantGroupCreationInfo>();
            if (allPages == null)
            {
                return groups;
            }

            List<HandbookGroupingCandidate> candidates = allPages
                .OfType<GuiHandbookItemStackPage>()
                .Where(page => page != null
                    && page is not GuiHandbookGroupedItemstackPage
                    && !page.IsDuplicate
                    && page.Stack?.Collectible?.Code != null
                    && !IsMemberOfConfiguredGroup(page))
                .Select(page => new HandbookGroupingCandidate(page))
                .Where(candidate => candidate.GroupingCode != null)
                .OrderBy(candidate => candidate.Page.PageNumber)
                .ToList();

            var claimedPages = new HashSet<GuiHandbookPage>();
            var proposals = new List<HandbookGroupProposal>();
            proposals.AddRange(BuildArmorSetProposals(candidates));
            proposals.AddRange(BuildExplicitGroupProposals(candidates));
            proposals.AddRange(BuildInheritedTaxonomyProposals(candidates));

            foreach (HandbookGroupProposal proposal in proposals
                .OrderBy(proposal => GetProposalPriority(proposal.Kind))
                .ThenByDescending(proposal => proposal.Specificity)
                .ThenBy(proposal => proposal.Members.Count == 0 ? int.MaxValue : proposal.Members.Min(member => member.Page.PageNumber))
                .ThenBy(proposal => proposal.Key, StringComparer.Ordinal))
            {
                List<HandbookGroupingCandidate> available = proposal.Members
                    .Where(candidate => !claimedPages.Contains(candidate.Page))
                    .Distinct()
                    .OrderBy(candidate => candidate.Page.PageNumber)
                    .ToList();
                if (available.Count <= 1)
                {
                    continue;
                }

                foreach (HandbookGroupingCandidate member in available)
                {
                    claimedPages.Add(member.Page);
                }

                string displayName = proposal.Kind == "armor"
                    ? BuildArmorSetDisplayName(available)
                    : BuildDefaultHandbookGroupDisplayName(available.Select(member => member.Page).ToList(), proposal.Wildcards, proposal.Concept);
                List<List<HandbookGroupingCandidate>> buckets = SplitHandbookGroup(available);
                for (int index = 0; index < buckets.Count; index++)
                {
                    List<GuiHandbookItemStackPage> members = buckets[index].Select(member => member.Page).ToList();
                    string bucketName = buckets.Count == 1 ? displayName : FormatGroupPartName(displayName, index + 1, buckets.Count);
                    string stableKey = proposal.Kind + "-" + StableHash(proposal.Key) + (buckets.Count == 1 ? string.Empty : "-" + (index + 1).ToString(CultureInfo.InvariantCulture));
                    groups.Add(new VariantGroupCreationInfo(
                        bucketName,
                        Sanitize(bucketName),
                        members,
                        members.Min(member => member.PageNumber),
                        DefaultHandbookGroupHiddenCodePrefix,
                        DefaultHandbookGroupPageCodePrefix,
                        stableKey));
                }
            }

            return groups;
        }

        private static bool IsMemberOfConfiguredGroup(GuiHandbookPage page)
        {
            return page != null
                && groupsByMemberPage.TryGetValue(page, out List<GroupHandbookPage> memberships)
                && memberships != null
                && memberships.Any(group => group != null
                    && !string.IsNullOrWhiteSpace(group.HiddenCategoryCode)
                    && groupConfigEntriesByHiddenCode.ContainsKey(group.HiddenCategoryCode));
        }

        private static int GetProposalPriority(string kind) => kind == "armor" ? 0 : kind == "explicit" ? 1 : 2;

        private static List<HandbookGroupProposal> BuildExplicitGroupProposals(List<HandbookGroupingCandidate> candidates)
        {
            var proposals = new List<HandbookGroupProposal>();
            foreach (IGrouping<string, HandbookGroupingCandidate> family in candidates
                .Where(candidate => candidate.Wildcards.Count > 0)
                .GroupBy(candidate => candidate.ExplicitKey, StringComparer.Ordinal))
            {
                List<AssetLocation> wildcards = family.First().Wildcards;
                var proposal = new HandbookGroupProposal
                {
                    Kind = "explicit",
                    Key = "explicit|" + family.Key,
                    Wildcards = wildcards,
                    Owners = new HashSet<HandbookGroupingCandidate>(family),
                    Specificity = wildcards.Sum(GetWildcardSpecificity)
                };
                proposals.Add(proposal);
            }

            // Matching every proposal's wildcards against every candidate is quadratic in the
            // number of pages, so find each proposal's matches once through the domain/prefix
            // index and remember which proposals can claim each candidate.
            var candidatesByDomain = BuildCandidatesByDomain(candidates);
            var claimantsByCandidate = new Dictionary<HandbookGroupingCandidate, List<HandbookGroupProposal>>();
            foreach (HandbookGroupProposal proposal in proposals)
            {
                var matched = new HashSet<HandbookGroupingCandidate>(proposal.Owners);
                foreach (AssetLocation wildcard in proposal.Wildcards)
                {
                    matched.UnionWith(FindWildcardMatches(wildcard, candidates, candidatesByDomain));
                }

                foreach (HandbookGroupingCandidate candidate in matched)
                {
                    if (!claimantsByCandidate.TryGetValue(candidate, out List<HandbookGroupProposal> claimants))
                    {
                        claimants = new List<HandbookGroupProposal>();
                        claimantsByCandidate[candidate] = claimants;
                    }

                    claimants.Add(proposal);
                }
            }

            foreach (HandbookGroupingCandidate candidate in candidates)
            {
                if (!claimantsByCandidate.TryGetValue(candidate, out List<HandbookGroupProposal> claimants))
                {
                    continue;
                }

                HandbookGroupProposal winner = claimants
                    .OrderByDescending(proposal => proposal.Owners.Contains(candidate))
                    .ThenByDescending(proposal => proposal.Specificity)
                    .ThenBy(proposal => proposal.Key, StringComparer.Ordinal)
                    .FirstOrDefault();
                winner?.Members.Add(candidate);
            }
            ILookup<string, HandbookGroupingCandidate> candidatesBySchema = candidates
                .Where(candidate => candidate.SchemaKey != null)
                .ToLookup(candidate => candidate.SchemaKey, StringComparer.Ordinal);
            foreach (HandbookGroupProposal proposal in proposals)
            {
                proposal.Concept = DerivePatternConcept(proposal.Wildcards, proposal.Members);
                string taxonomyConcept = FindRelatedTaxonomyConcept(proposal.Owners.FirstOrDefault(), candidatesBySchema);
                if (!string.IsNullOrWhiteSpace(taxonomyConcept)
                    && (string.IsNullOrWhiteSpace(proposal.Concept) || proposal.Concept.Length > taxonomyConcept.Length))
                {
                    proposal.Concept = taxonomyConcept;
                }
            }
            return proposals;
        }

        private static string FindRelatedTaxonomyConcept(HandbookGroupingCandidate seed, ILookup<string, HandbookGroupingCandidate> candidatesBySchema)
        {
            if (seed?.SchemaKey == null)
            {
                return null;
            }
            HashSet<string> seedTuples = candidatesBySchema[seed.SchemaKey]
                .Select(candidate => candidate.VariantTuple).ToHashSet(StringComparer.Ordinal);
            return candidatesBySchema
                .Where(group => group.Key != seed.SchemaKey
                    && group.First().Page.Stack.Class == seed.Page.Stack.Class
                    && string.Equals(group.First().Page.Stack.Collectible.Code.Domain, seed.Page.Stack.Collectible.Code.Domain, StringComparison.Ordinal)
                    && group.First().VariantOrder.SequenceEqual(seed.VariantOrder, StringComparer.Ordinal))
                .Select(group => new
                {
                    Group = group,
                    Overlap = group.Count(candidate => seedTuples.Contains(candidate.VariantTuple))
                })
                .Where(match => match.Overlap >= Math.Min(4, seedTuples.Count)
                    && match.Overlap * 5 >= Math.Min(seedTuples.Count, match.Group.Count()) * 4)
                .Select(match => TryFindSharedConcept(seed.TemplateRoot, match.Group.First().TemplateRoot, out string concept) ? concept : null)
                .Where(concept => concept != null)
                .OrderByDescending(concept => concept.Length)
                .ThenBy(concept => concept, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private static int GetWildcardSpecificity(AssetLocation wildcard)
        {
            return wildcard?.Path?.Count(character => char.IsLetterOrDigit(character)) ?? 0;
        }

        private static List<HandbookGroupProposal> BuildArmorSetProposals(List<HandbookGroupingCandidate> candidates)
        {
            var proposals = new List<HandbookGroupProposal>();
            foreach (IGrouping<string, HandbookGroupingCandidate> schema in candidates
                .Where(candidate => candidate.DressType.HasValue && candidate.SchemaKey != null)
                .GroupBy(candidate => candidate.SchemaKey, StringComparer.Ordinal))
            {
                List<HandbookGroupingCandidate> members = schema.ToList();
                string slotAxis = members.First().VariantOrder.FirstOrDefault(axis => IsArmorSlotAxis(members, axis));
                if (slotAxis == null)
                {
                    continue;
                }

                foreach (IGrouping<string, HandbookGroupingCandidate> set in members.GroupBy(candidate => BuildArmorIdentity(candidate, slotAxis), StringComparer.Ordinal))
                {
                    List<HandbookGroupingCandidate> setMembers = set.OrderBy(candidate => candidate.Page.PageNumber).ToList();
                    if (setMembers.Select(member => member.DressType.Value).Distinct().Count() < 2)
                    {
                        continue;
                    }
                    proposals.Add(new HandbookGroupProposal
                    {
                        Kind = "armor",
                        Key = "armor|" + schema.Key + "|" + set.Key,
                        Members = setMembers,
                        Specificity = int.MaxValue
                    });
                }
            }
            return proposals;
        }

        private static bool IsArmorSlotAxis(List<HandbookGroupingCandidate> members, string axis)
        {
            var valueToDress = new Dictionary<string, EnumCharacterDressType>(StringComparer.Ordinal);
            var dressToValue = new Dictionary<EnumCharacterDressType, string>();
            foreach (HandbookGroupingCandidate member in members)
            {
                if (!member.Variant.TryGetValue(axis, out string value)
                    || (valueToDress.TryGetValue(value, out EnumCharacterDressType existingDress) && existingDress != member.DressType.Value)
                    || (dressToValue.TryGetValue(member.DressType.Value, out string existingValue) && !string.Equals(existingValue, value, StringComparison.Ordinal)))
                {
                    return false;
                }
                valueToDress[value] = member.DressType.Value;
                dressToValue[member.DressType.Value] = value;
            }
            return dressToValue.Count >= 2;
        }

        private static string BuildArmorIdentity(HandbookGroupingCandidate candidate, string slotAxis)
        {
            return string.Join("|", candidate.VariantOrder.Where(axis => axis != slotAxis)
                .Select(axis => axis + "=" + candidate.Variant[axis])) + "|attrs=" + candidate.StackAttributeKey;
        }

        private static EnumCharacterDressType? GetArmorDressType(ItemStack stack)
        {
            CollectibleBehaviorWearable wearable = stack?.Collectible?.GetCollectibleBehavior<CollectibleBehaviorWearable>(true);
            if (wearable == null)
            {
                return null;
            }
            EnumCharacterDressType dressType = wearable.GetDressType(new DummySlot(stack));
            return dressType == EnumCharacterDressType.ArmorHead
                || dressType == EnumCharacterDressType.ArmorBody
                || dressType == EnumCharacterDressType.ArmorLegs
                ? dressType
                : null;
        }

        private static List<HandbookGroupProposal> BuildInheritedTaxonomyProposals(List<HandbookGroupingCandidate> candidates)
        {
            var proposals = new List<HandbookGroupProposal>();
            List<IGrouping<string, HandbookGroupingCandidate>> cohorts = candidates
                .Where(candidate => candidate.SchemaKey != null)
                .GroupBy(candidate => candidate.SchemaKey, StringComparer.Ordinal)
                .ToList();
            foreach (IGrouping<string, HandbookGroupingCandidate> targetGroup in cohorts.Where(group => group.Count() >= InheritedTaxonomyMinimumSize && group.All(candidate => candidate.Wildcards.Count == 0)))
            {
                List<HandbookGroupingCandidate> target = targetGroup.ToList();
                var matches = new List<(IGrouping<string, HandbookGroupingCandidate> Source, string Concept)>();
                foreach (IGrouping<string, HandbookGroupingCandidate> sourceGroup in cohorts.Where(group => group.Any(candidate => candidate.Wildcards.Count > 0)))
                {
                    List<HandbookGroupingCandidate> source = sourceGroup.ToList();
                    if (target[0].Page.Stack.Class != source[0].Page.Stack.Class
                        || !string.Equals(target[0].Page.Stack.Collectible.Code.Domain, source[0].Page.Stack.Collectible.Code.Domain, StringComparison.Ordinal)
                        || !target[0].VariantOrder.SequenceEqual(source[0].VariantOrder, StringComparer.Ordinal)
                        || !new HashSet<string>(source.Select(candidate => candidate.VariantTuple), StringComparer.Ordinal).IsSupersetOf(target.Select(candidate => candidate.VariantTuple))
                        || !TryFindSharedConcept(target[0].TemplateRoot, source[0].TemplateRoot, out string sharedConcept)
                        || !HaveConsistentTitleRelationship(target, source))
                    {
                        continue;
                    }
                    matches.Add((sourceGroup, sharedConcept));
                }
                if (matches.Select(match => match.Concept).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
                {
                    continue;
                }
                string concept = matches[0].Concept;
                proposals.Add(new HandbookGroupProposal
                {
                    Kind = "taxonomy",
                    Key = "taxonomy|" + targetGroup.Key + "|" + concept,
                    Concept = concept,
                    Members = target.OrderBy(candidate => candidate.Page.PageNumber).ToList(),
                    Specificity = concept.Length
                });
            }
            return proposals;
        }

        private static bool HaveConsistentTitleRelationship(List<HandbookGroupingCandidate> target, List<HandbookGroupingCandidate> source)
        {
            Dictionary<string, HandbookGroupingCandidate> sourceByTuple = source.GroupBy(candidate => candidate.VariantTuple).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
            var signatures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int related = 0;
            foreach (HandbookGroupingCandidate candidate in target)
            {
                if (!sourceByTuple.TryGetValue(candidate.VariantTuple, out HandbookGroupingCandidate twin)
                    || !TryGetTitleRelationship(candidate.Title, twin.Title, out string signature))
                {
                    continue;
                }
                related++;
                signatures[signature] = signatures.TryGetValue(signature, out int count) ? count + 1 : 1;
            }
            return related * 10 >= target.Count * 9 && signatures.Values.DefaultIfEmpty(0).Max() * 10 >= target.Count * 9;
        }

        private static bool TryGetTitleRelationship(string left, string right, out string signature)
        {
            signature = null;
            List<string> a = ExtractOrderedWordsPreservingCase(left);
            List<string> b = ExtractOrderedWordsPreservingCase(right);
            if (a.Count == 0 || b.Count == 0)
            {
                return false;
            }
            if (a.SequenceEqual(b, StringComparer.OrdinalIgnoreCase))
            {
                signature = "same";
                return true;
            }
            if (TryFindContainedWords(a, b, out string relation))
            {
                signature = "left-" + relation;
                return true;
            }
            if (TryFindContainedWords(b, a, out relation))
            {
                signature = "right-" + relation;
                return true;
            }
            return false;
        }

        private static bool TryFindContainedWords(List<string> shorter, List<string> longer, out string relation)
        {
            relation = null;
            if (shorter.Count >= longer.Count)
            {
                return false;
            }
            for (int start = 0; start <= longer.Count - shorter.Count; start++)
            {
                if (shorter.Where((word, index) => !string.Equals(word, longer[start + index], StringComparison.OrdinalIgnoreCase)).Any())
                {
                    continue;
                }
                string prefix = string.Join(" ", longer.Take(start)).ToLowerInvariant();
                string suffix = string.Join(" ", longer.Skip(start + shorter.Count)).ToLowerInvariant();
                relation = prefix + "|" + suffix;
                return true;
            }
            return false;
        }

        private static bool TryFindSharedConcept(string left, string right, out string concept)
        {
            concept = null;
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            {
                return false;
            }
            string a = new string(left.ToLowerInvariant().Where(char.IsLetter).ToArray());
            string b = new string(right.ToLowerInvariant().Where(char.IsLetter).ToArray());
            for (int length = Math.Min(a.Length, b.Length); length >= 4; length--)
            {
                for (int start = 0; start <= a.Length - length; start++)
                {
                    string value = a.Substring(start, length);
                    if (b.Contains(value, StringComparison.Ordinal))
                    {
                        concept = value;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryParseVariantTemplate(string path, Dictionary<string, string> variants, out string root, out List<string> order)
        {
            root = null;
            order = null;
            if (string.IsNullOrWhiteSpace(path) || variants == null || variants.Count == 0 || variants.Count > 8)
            {
                return false;
            }
            List<KeyValuePair<string, string>> declaredOrder = variants.ToList();
            string declaredSuffix = "-" + string.Join("-", declaredOrder.Select(variant => variant.Value));
            if (declaredOrder.All(variant => !string.IsNullOrEmpty(variant.Value))
                && path.EndsWith(declaredSuffix, StringComparison.Ordinal)
                && path.Length > declaredSuffix.Length)
            {
                root = path.Substring(0, path.Length - declaredSuffix.Length);
                order = declaredOrder.Select(variant => variant.Key).ToList();
                return true;
            }
            var results = new List<(string Root, List<string> Order)>();
            PeelVariantSuffix(path, variants, new HashSet<string>(StringComparer.Ordinal), new List<string>(), results);
            List<(string Root, List<string> Order)> unique = results
                .GroupBy(result => result.Root + "|" + string.Join(",", result.Order), StringComparer.Ordinal)
                .Select(group => group.First()).ToList();
            if (unique.Count != 1)
            {
                return false;
            }
            root = unique[0].Root;
            order = unique[0].Order;
            return true;
        }

        private static void PeelVariantSuffix(string remaining, Dictionary<string, string> variants, HashSet<string> used, List<string> reverseOrder, List<(string Root, List<string> Order)> results)
        {
            if (used.Count == variants.Count)
            {
                results.Add((remaining, reverseOrder.AsEnumerable().Reverse().ToList()));
                return;
            }
            foreach (KeyValuePair<string, string> variant in variants)
            {
                string suffix = "-" + variant.Value;
                if (used.Contains(variant.Key) || string.IsNullOrEmpty(variant.Value) || !remaining.EndsWith(suffix, StringComparison.Ordinal))
                {
                    continue;
                }
                used.Add(variant.Key);
                reverseOrder.Add(variant.Key);
                PeelVariantSuffix(remaining.Substring(0, remaining.Length - suffix.Length), variants, used, reverseOrder, results);
                reverseOrder.RemoveAt(reverseOrder.Count - 1);
                used.Remove(variant.Key);
            }
        }

        private static Dictionary<string, List<HandbookGroupingCandidate>> BuildCandidatesByDomain(List<HandbookGroupingCandidate> candidates)
        {
            var candidatesByDomain = new Dictionary<string, List<HandbookGroupingCandidate>>(StringComparer.Ordinal);
            foreach (HandbookGroupingCandidate candidate in candidates)
            {
                string domain = candidate.GroupingCode.Domain ?? string.Empty;
                if (!candidatesByDomain.TryGetValue(domain, out List<HandbookGroupingCandidate> bucket))
                {
                    bucket = new List<HandbookGroupingCandidate>();
                    candidatesByDomain[domain] = bucket;
                }

                bucket.Add(candidate);
            }

            return candidatesByDomain;
        }

        /// <summary>
        /// Candidates whose grouping code matches the wildcard. Only looks in the wildcard's
        /// domain and skips codes that can't start with its literal prefix before calling
        /// WildcardUtil.Match.
        /// </summary>
        private static IEnumerable<HandbookGroupingCandidate> FindWildcardMatches(
            AssetLocation wildcard,
            List<HandbookGroupingCandidate> candidates,
            Dictionary<string, List<HandbookGroupingCandidate>> candidatesByDomain)
        {
            IEnumerable<HandbookGroupingCandidate> pool;
            if (wildcard.Domain == "*")
            {
                pool = candidates;
            }
            else if (!candidatesByDomain.TryGetValue(wildcard.Domain ?? string.Empty, out List<HandbookGroupingCandidate> bucket))
            {
                yield break;
            }
            else
            {
                pool = bucket;
            }

            string literalPrefix = GetWildcardLiteralPrefix(wildcard.Path);
            foreach (HandbookGroupingCandidate candidate in pool)
            {
                if (literalPrefix.Length > 0
                    && !candidate.GroupingCode.Path.StartsWith(literalPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (WildcardUtil.Match(wildcard, candidate.GroupingCode))
                {
                    yield return candidate;
                }
            }
        }

        /// <summary>
        /// The part of a wildcard path before its first '*', which every matching code must start
        /// with (ignoring case, like WildcardUtil). Empty for regex wildcards ("@...").
        /// </summary>
        private static string GetWildcardLiteralPrefix(string wildcardPath)
        {
            if (string.IsNullOrEmpty(wildcardPath) || wildcardPath[0] == '@')
            {
                return string.Empty;
            }

            int starIndex = wildcardPath.IndexOf('*');
            return starIndex < 0 ? wildcardPath : wildcardPath.Substring(0, starIndex);
        }

        private static AssetLocation GetCodeForHandbookGrouping(ItemStack stack)
        {
            CollectibleObject collectible = stack?.Collectible;
            if (collectible?.Code == null)
            {
                return null;
            }

            IHandbookGrouping grouping = collectible.GetCollectibleInterface<IHandbookGrouping>();
            return grouping?.GetCodeForHandbookGrouping(stack) ?? collectible.Code;
        }

        private static List<AssetLocation> GetHandbookGroupWildcards(ItemStack stack)
        {
            var wildcards = new List<AssetLocation>();
            CollectibleObject collectible = stack?.Collectible;
            if (collectible?.Code == null)
            {
                return wildcards;
            }

            string[] configuredGroups = collectible.Attributes?["handbook"]?["groupBy"]?.AsArray<string>(null, "game");
            if (configuredGroups == null || configuredGroups.Length == 0)
            {
                return wildcards;
            }

            IHandbookGrouping grouping = collectible.GetCollectibleInterface<IHandbookGrouping>();

            foreach (string configuredGroup in configuredGroups)
            {
                if (string.IsNullOrWhiteSpace(configuredGroup))
                {
                    continue;
                }

                string wildcard = grouping?.GetWildcardForHandbookGrouping(configuredGroup, stack) ?? configuredGroup;
                if (string.IsNullOrWhiteSpace(wildcard))
                {
                    continue;
                }

                AssetLocation location = wildcard.Contains(':')
                    ? new AssetLocation(wildcard)
                    : new AssetLocation(collectible.Code.Domain, wildcard);

                if (!wildcards.Contains(location))
                {
                    wildcards.Add(location);
                }
            }

            return wildcards;
        }

        private static string BuildDefaultHandbookGroupDisplayName(
            IReadOnlyList<GuiHandbookItemStackPage> members,
            IReadOnlyList<AssetLocation> wildcards,
            string conceptHint = null)
        {
            List<string> commonTitleWords = FindCommonTitleWords(members);
            List<string> conceptWords = !string.IsNullOrWhiteSpace(conceptHint)
                ? HumanizeCodeWords(conceptHint)
                : HumanizeCodeWords(DerivePatternConcept(wildcards, null));
            string graphemeAffix = commonTitleWords.Count == 0 ? FindCommonTitleGraphemeAffix(members) : null;
            var nameWords = new List<string>(commonTitleWords);
            if (conceptWords.Count > 0 && !conceptWords.Any(concept => commonTitleWords.Any(word => string.Equals(word, concept, StringComparison.OrdinalIgnoreCase))))
            {
                nameWords.AddRange(conceptWords);
            }
            string name = !string.IsNullOrWhiteSpace(graphemeAffix)
                ? graphemeAffix
                : string.Join(" ", nameWords.Distinct(StringComparer.OrdinalIgnoreCase));

            if (string.IsNullOrWhiteSpace(name))
            {
                name = conceptWords.Count > 0 ? string.Join(" ", conceptWords) : GetLocalizedPageTitle(members?.FirstOrDefault());
            }

            return FormatStoneGroupDisplayName(string.IsNullOrWhiteSpace(name) ? DefaultGroupName : name);
        }

        private static string FindCommonTitleGraphemeAffix(IReadOnlyList<GuiHandbookItemStackPage> members)
        {
            List<List<string>> titles = members?.Select(member => GetTextElements(GetLocalizedPageTitle(member))).Where(elements => elements.Count > 0).ToList();
            if (titles == null || titles.Count < 2)
            {
                return null;
            }
            int prefixLength = 0;
            while (titles.All(title => title.Count > prefixLength)
                && titles.Skip(1).All(title => string.Equals(title[prefixLength], titles[0][prefixLength], StringComparison.CurrentCultureIgnoreCase)))
            {
                prefixLength++;
            }
            int suffixLength = 0;
            while (titles.All(title => title.Count > suffixLength)
                && titles.Skip(1).All(title => string.Equals(title[title.Count - suffixLength - 1], titles[0][titles[0].Count - suffixLength - 1], StringComparison.CurrentCultureIgnoreCase)))
            {
                suffixLength++;
            }
            string prefix = string.Concat(titles[0].Take(prefixLength)).Trim();
            string suffix = string.Concat(titles[0].Skip(titles[0].Count - suffixLength)).Trim();
            string best = GetTextElements(prefix).Count >= GetTextElements(suffix).Count ? prefix : suffix;
            return GetTextElements(best).Count >= 2 && best.Any(char.IsLetter) ? best.Trim(' ', '-', ':', ',', '.', '(', ')') : null;
        }

        private static List<string> GetTextElements(string value)
        {
            var result = new List<string>();
            TextElementEnumerator enumerator = StringInfo.GetTextElementEnumerator(value ?? string.Empty);
            while (enumerator.MoveNext())
            {
                result.Add(enumerator.GetTextElement());
            }
            return result;
        }

        private static string DerivePatternConcept(IReadOnlyList<AssetLocation> wildcards, IReadOnlyList<HandbookGroupingCandidate> members)
        {
            if (wildcards == null || wildcards.Count == 0)
            {
                return null;
            }
            List<List<string>> wordSets = wildcards.Select(wildcard => ExtractWildcardLiteralWords(wildcard?.Path)).Where(words => words.Count > 0).ToList();
            if (wordSets.Count == 0)
            {
                return null;
            }
            List<string> common = wordSets[0].Where(word => wordSets.Skip(1).All(words => words.Contains(word, StringComparer.OrdinalIgnoreCase))).ToList();
            if (common.Count > 0)
            {
                return string.Join("-", common);
            }
            AssetLocation dominant = wildcards
                .OrderByDescending(wildcard => members?.Count(member => WildcardUtil.Match(wildcard, member.GroupingCode)) ?? 0)
                .ThenByDescending(GetWildcardSpecificity)
                .ThenBy(wildcard => wildcard.ToString(), StringComparer.Ordinal)
                .First();
            return string.Join("-", ExtractWildcardLiteralWords(dominant.Path));
        }

        private static List<string> HumanizeCodeWords(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new List<string>();
            }
            return ExtractOrderedWordsPreservingCase(value.Replace('-', ' '))
                .Select(word => word.Length == 0 ? word : char.ToUpper(word[0], CultureInfo.CurrentCulture) + word.Substring(1))
                .ToList();
        }

        private static string BuildArmorSetDisplayName(IReadOnlyList<HandbookGroupingCandidate> members)
        {
            List<string> words = FindCommonTitleWords(members.Select(member => member.Page).ToList());
            words.RemoveAll(word => string.Equals(word, "armor", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "head", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "body", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "leg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "legs", StringComparison.OrdinalIgnoreCase)
                || string.Equals(word, "helmet", StringComparison.OrdinalIgnoreCase));
            var descriptorWords = new List<string>(words.Distinct(StringComparer.OrdinalIgnoreCase));
            HandbookGroupingCandidate first = members.First();
            foreach (string axis in first.VariantOrder)
            {
                List<string> values = members.Select(member => member.Variant.TryGetValue(axis, out string value) ? value : null)
                    .Distinct(StringComparer.Ordinal).ToList();
                if (values.Count != 1 || values[0] == null)
                {
                    continue;
                }
                foreach (string valueWord in LocalizeVariantValue(values[0]))
                {
                    if (!descriptorWords.Contains(valueWord, StringComparer.OrdinalIgnoreCase))
                    {
                        descriptorWords.Add(valueWord);
                    }
                }
            }
            string descriptor = string.Join(" ", descriptorWords);
            string suffix = GetOptionalTranslation(ArmorSetTranslationKey);
            if (string.IsNullOrWhiteSpace(suffix) || string.Equals(suffix, ArmorSetTranslationKey, StringComparison.Ordinal))
            {
                suffix = "Armor Set";
            }
            return string.IsNullOrWhiteSpace(descriptor) ? suffix : descriptor + " " + suffix;
        }

        private static List<string> LocalizeVariantValue(string value)
        {
            foreach (string key in new[] { "material-" + value, "color-" + value, "variant-" + value })
            {
                string translated = GetOptionalTranslation(key);
                if (!string.IsNullOrWhiteSpace(translated) && !string.Equals(translated, key, StringComparison.Ordinal))
                {
                    return ExtractOrderedWordsPreservingCase(translated);
                }
            }
            var result = new List<string>();
            foreach (string word in HumanizeCodeWords(value))
            {
                string code = word.ToLowerInvariant();
                string colorKey = "color-" + code;
                string materialKey = "material-" + code;
                string translated = GetOptionalTranslation(colorKey);
                if (string.IsNullOrWhiteSpace(translated) || string.Equals(translated, colorKey, StringComparison.Ordinal))
                {
                    translated = GetOptionalTranslation(materialKey);
                }
                result.Add(!string.IsNullOrWhiteSpace(translated)
                    && !string.Equals(translated, materialKey, StringComparison.Ordinal) ? translated : word);
            }
            return result;
        }

        private static List<List<HandbookGroupingCandidate>> SplitHandbookGroup(List<HandbookGroupingCandidate> members)
        {
            if (members.Count <= DefaultHandbookGroupMaximumSize)
            {
                return new List<List<HandbookGroupingCandidate>> { members };
            }
            List<List<HandbookGroupingCandidate>> cohorts = BuildAtomicCohorts(members);
            int bucketCount = (int)Math.Ceiling(members.Count / (double)DefaultHandbookGroupMaximumSize);
            var buckets = new List<List<HandbookGroupingCandidate>>();
            int remainingMembers = members.Count;
            int remainingBuckets = bucketCount;
            var current = new List<HandbookGroupingCandidate>();
            foreach (List<HandbookGroupingCandidate> cohort in cohorts)
            {
                int targetSize = (int)Math.Ceiling(remainingMembers / (double)remainingBuckets);
                if (current.Count > 0 && current.Count + cohort.Count > targetSize && buckets.Count < bucketCount - 1)
                {
                    buckets.Add(current);
                    remainingMembers -= current.Count;
                    remainingBuckets--;
                    current = new List<HandbookGroupingCandidate>();
                }
                current.AddRange(cohort);
            }
            if (current.Count > 0)
            {
                buckets.Add(current);
            }
            return buckets;
        }

        private static List<List<HandbookGroupingCandidate>> BuildAtomicCohorts(List<HandbookGroupingCandidate> members)
        {
            int[] parents = Enumerable.Range(0, members.Count).ToArray();
            int Find(int index)
            {
                while (parents[index] != index)
                {
                    parents[index] = parents[parents[index]];
                    index = parents[index];
                }
                return index;
            }
            void Union(int left, int right)
            {
                int leftRoot = Find(left);
                int rightRoot = Find(right);
                if (leftRoot != rightRoot)
                {
                    parents[rightRoot] = leftRoot;
                }
            }
            foreach (IGrouping<string, int> titleGroup in members.Select((member, index) => (member, index))
                .GroupBy(entry => NormalizeAtomicTitle(entry.member.Title), entry => entry.index, StringComparer.OrdinalIgnoreCase))
            {
                int first = titleGroup.First();
                foreach (int index in titleGroup.Skip(1))
                {
                    Union(first, index);
                }
            }
            string lowAxis = members.SelectMany(member => member.Variant.Keys).Distinct(StringComparer.Ordinal)
                .Select(axis => new { Axis = axis, Count = members.Select(member => member.Variant.TryGetValue(axis, out string value) ? value : null).Distinct(StringComparer.Ordinal).Count() })
                .Where(entry => entry.Count > 1 && entry.Count <= 4)
                .OrderBy(entry => entry.Count).ThenBy(entry => entry.Axis, StringComparer.Ordinal)
                .Select(entry => entry.Axis).FirstOrDefault();
            if (lowAxis != null)
            {
                foreach (IGrouping<string, int> tupleGroup in members.Select((member, index) => (member, index))
                    .GroupBy(entry => string.Join("|", entry.member.VariantOrder.Where(axis => axis != lowAxis).Select(axis => axis + "=" + entry.member.Variant[axis])), entry => entry.index, StringComparer.Ordinal))
                {
                    int first = tupleGroup.First();
                    foreach (int index in tupleGroup.Skip(1))
                    {
                        Union(first, index);
                    }
                }
            }
            return members.Select((member, index) => (member, index))
                .GroupBy(entry => Find(entry.index))
                .Select(group => group.Select(entry => entry.member).OrderBy(member => member.Page.PageNumber).ToList())
                .OrderBy(group => group[0].Page.PageNumber).ToList();
        }

        private static string NormalizeAtomicTitle(string title)
        {
            string value = (title ?? string.Empty).Trim();
            int open = value.LastIndexOf('(');
            return open > 0 && value.EndsWith(")", StringComparison.Ordinal) ? value.Substring(0, open).Trim() : value;
        }

        private static string FormatGroupPartName(string name, int part, int total)
        {
            string translated = GetOptionalTranslation(GroupPartTranslationKey, name, part, total);
            return string.IsNullOrWhiteSpace(translated) || string.Equals(translated, GroupPartTranslationKey, StringComparison.Ordinal)
                ? string.Format(CultureInfo.CurrentCulture, "{0} ({1}/{2})", name, part, total)
                : translated;
        }

        private static string GetOptionalTranslation(string key, params object[] arguments)
        {
            try
            {
                return Lang.GetMatchingIfExists(key, arguments);
            }
            catch (ArgumentNullException)
            {
                // Lang is not initialized in isolated tests; the caller supplies the English fallback.
                return null;
            }
        }

        private static string StableHash(string value)
        {
            ulong hash = 14695981039346656037UL;
            foreach (byte valueByte in Encoding.UTF8.GetBytes(value ?? string.Empty))
            {
                hash ^= valueByte;
                hash *= 1099511628211UL;
            }
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }

        private static List<string> FindCommonTitleWords(IReadOnlyList<GuiHandbookItemStackPage> members)
        {
            if (members == null || members.Count == 0)
            {
                return new List<string>();
            }

            List<string> firstTitleWords = ExtractOrderedWordsPreservingCase(GetLocalizedPageTitle(members[0]));
            if (firstTitleWords.Count == 0)
            {
                return firstTitleWords;
            }

            List<HashSet<string>> remainingTitleWords = members
                .Skip(1)
                .Select(member => new HashSet<string>(
                    ExtractOrderedWordsPreservingCase(GetLocalizedPageTitle(member)),
                    StringComparer.OrdinalIgnoreCase))
                .ToList();

            return firstTitleWords
                .Where(word => !string.IsNullOrWhiteSpace(word)
                    && word.Any(char.IsLetter)
                    && remainingTitleWords.All(words => words.Contains(word)))
                .ToList();
        }

        private static List<string> ExtractWildcardLiteralWords(string wildcardPath)
        {
            var words = new List<string>();
            if (string.IsNullOrWhiteSpace(wildcardPath))
            {
                return words;
            }

            int metaIndex = wildcardPath.IndexOfAny(new[] { '*', '@', '{', '(', '[', '?' });
            string literalPrefix = metaIndex >= 0 ? wildcardPath.Substring(0, metaIndex) : wildcardPath;

            foreach (string word in ExtractOrderedWordsPreservingCase(literalPrefix))
            {
                if (!string.IsNullOrWhiteSpace(word) && word.Any(char.IsLetter))
                {
                    words.Add(word);
                }
            }

            return words;
        }

        private static void RemoveEverythingGroupCategory()
        {
            List<GroupHandbookPage> existingGroups = activeGroupPages
                .Where(group => group != null
                    && string.Equals(group.DisplayCategoryCode, EverythingGroupsDisplayCategoryCode, StringComparison.Ordinal))
                .ToList();

            foreach (GroupHandbookPage group in existingGroups)
            {
                UnregisterGroupPage(group);
            }

            pagesByCategory.Remove(EverythingGroupsDisplayCategoryCode);
            displayNameByCategory.Remove(EverythingGroupsDisplayCategoryCode);
            translationKeyByCategory.Remove(EverythingGroupsDisplayCategoryCode);
            tabBackgroundByCategory.Remove(EverythingGroupsDisplayCategoryCode);
            orderedCategories.Remove(EverythingGroupsDisplayCategoryCode);

            string displayKey = GetGroupDisplayKey(EverythingGroupsDisplayCategoryCode);
            groupPagesByDisplayCategory.Remove(displayKey);
        }
        private static void CreateEverythingGroupsCategory(List<GuiHandbookPage> allPages)
        {
            if (allPages == null || allPages.Count == 0)
            {
                return;
            }

            // Which pages belong together only depends on the page list, and working it out is
            // the slowest part of a rebuild, so reuse it until the handbook reloads its pages.
            if (!ReferenceEquals(defaultGroupInfosSource, allPages)
                || defaultGroupInfosSourceCount != allPages.Count
                || defaultGroupInfos == null)
            {
                defaultGroupInfos = CollectDefaultHandbookGroupInfos(allPages);
                defaultGroupInfosSource = allPages;
                defaultGroupInfosSourceCount = allPages.Count;
            }

            List<VariantGroupCreationInfo> groupInfos = defaultGroupInfos;
            List<GroupHandbookPage> createdGroups = RegisterVariantGroups(groupInfos, EverythingGroupsDisplayCategoryCode, null);

            PopulateEverythingGroupsCategory(allPages, createdGroups);
        }

        private static void PopulateEverythingGroupsCategory(List<GuiHandbookPage> allPages, List<GroupHandbookPage> createdGroups)
        {
            if (createdGroups == null || createdGroups.Count == 0)
            {
                return;
            }

            List<GuiHandbookPage> categoryPages = BuildEverythingGroupsCategoryPages(allPages, createdGroups);
            if (categoryPages == null || categoryPages.Count == 0)
            {
                return;
            }

            pagesByCategory[EverythingGroupsDisplayCategoryCode] = categoryPages;
            displayNameByCategory[EverythingGroupsDisplayCategoryCode] = EverythingGroupsDisplayCategoryName;
            translationKeyByCategory[EverythingGroupsDisplayCategoryCode] = null;
            tabBackgroundByCategory[EverythingGroupsDisplayCategoryCode] = HandbookCategoryColors.GetDefaultBackgroundColor();

            if (!orderedCategories.Contains(EverythingGroupsDisplayCategoryCode))
            {
                orderedCategories.Add(EverythingGroupsDisplayCategoryCode);
            }
        }

        private static List<GuiHandbookPage> BuildEverythingGroupsCategoryPages(List<GuiHandbookPage> allPages, List<GroupHandbookPage> groups)
        {
            var result = new List<GuiHandbookPage>();

            if (allPages == null || allPages.Count == 0)
            {
                return result;
            }

            if (groups == null || groups.Count == 0)
            {
                result.AddRange(allPages.Where(page => page != null));
                return result;
            }

            var groupLookup = new Dictionary<GuiHandbookPage, GroupHandbookPage>();
            foreach (GroupHandbookPage group in groups)
            {
                if (!ShouldDisplayGroupInCategory(group, EverythingGroupsDisplayCategoryCode) || group?.Members == null)
                {
                    continue;
                }

                foreach (GuiHandbookPage member in group.Members)
                {
                    if (member == null)
                    {
                        continue;
                    }

                    if (!groupLookup.ContainsKey(member))
                    {
                        groupLookup[member] = group;
                    }
                }
            }

            var insertedGroups = new HashSet<GroupHandbookPage>();

            foreach (GuiHandbookPage page in allPages)
            {
                if (page == null)
                {
                    continue;
                }

                if (groupLookup.TryGetValue(page, out GroupHandbookPage group) && group != null)
                {
                    if (insertedGroups.Add(group))
                    {
                        result.Add(group);
                    }

                    continue;
                }

                result.Add(page);
            }

            foreach (GroupHandbookPage group in groups)
            {
                if (!ShouldDisplayGroupInCategory(group, EverythingGroupsDisplayCategoryCode) || insertedGroups.Contains(group))
                {
                    continue;
                }

                result.Add(group);
            }

            return result;
        }

        private static bool ShouldDisplayGroupInCategory(GroupHandbookPage group, string categoryCode)
        {
            if (group == null)
            {
                return false;
            }

            if (string.Equals(categoryCode, EverythingGroupsDisplayCategoryCode, StringComparison.Ordinal))
            {
                return CountGroupMembers(group) > 1 || IsConfiguredGroup(group);
            }

            return true;
        }

        private static bool IsConfiguredGroup(GroupHandbookPage group)
        {
            string hiddenCode = group?.HiddenCategoryCode;
            return !string.IsNullOrEmpty(hiddenCode) && groupConfigEntriesByHiddenCode.ContainsKey(hiddenCode);
        }

        private static int CountGroupMembers(GroupHandbookPage group)
        {
            return group?.Members?.Count(member => member != null) ?? 0;
        }
    }
}
