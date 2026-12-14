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
            internal HandbookGroupingCandidate(GuiHandbookItemStackPage page, AssetLocation groupingCode)
            {
                Page = page;
                GroupingCode = groupingCode;
            }

            internal GuiHandbookItemStackPage Page { get; }

            internal AssetLocation GroupingCode { get; }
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
                    && page.Stack?.Collectible?.Code != null)
                .Select(page => new HandbookGroupingCandidate(page, GetCodeForHandbookGrouping(page.Stack)))
                .Where(candidate => candidate.GroupingCode != null)
                .ToList();

            var claimedPages = new HashSet<GuiHandbookPage>();

            // Comparing every seed's wildcards against every page made this quadratic in the
            // number of pages. Bucket the pages by domain and skip pages whose code can't match
            // the wildcard's literal start before calling WildcardUtil.Match.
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

            foreach (HandbookGroupingCandidate seed in candidates)
            {
                if (claimedPages.Contains(seed.Page))
                {
                    continue;
                }

                List<AssetLocation> wildcards = GetHandbookGroupWildcards(seed.Page.Stack);
                if (wildcards.Count == 0)
                {
                    continue;
                }

                var members = new List<GuiHandbookItemStackPage> { seed.Page };
                var memberSet = new HashSet<GuiHandbookItemStackPage> { seed.Page };

                foreach (AssetLocation wildcard in wildcards)
                {
                    IEnumerable<HandbookGroupingCandidate> pool;
                    if (wildcard.Domain == "*")
                    {
                        pool = candidates;
                    }
                    else if (candidatesByDomain.TryGetValue(wildcard.Domain ?? string.Empty, out List<HandbookGroupingCandidate> bucket))
                    {
                        pool = bucket;
                    }
                    else
                    {
                        continue;
                    }

                    string literalPrefix = GetWildcardLiteralPrefix(wildcard.Path);

                    foreach (HandbookGroupingCandidate candidate in pool)
                    {
                        if (claimedPages.Contains(candidate.Page) || memberSet.Contains(candidate.Page))
                        {
                            continue;
                        }

                        if (literalPrefix.Length > 0
                            && !candidate.GroupingCode.Path.StartsWith(literalPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (WildcardUtil.Match(wildcard, candidate.GroupingCode) && memberSet.Add(candidate.Page))
                        {
                            members.Add(candidate.Page);
                        }
                    }
                }

                // A one-item group only adds another click without reducing the list.
                if (members.Count <= 1)
                {
                    continue;
                }

                foreach (GuiHandbookItemStackPage member in members)
                {
                    claimedPages.Add(member);
                }

                members.Sort((left, right) => left.PageNumber.CompareTo(right.PageNumber));

                string displayName = BuildDefaultHandbookGroupDisplayName(members, wildcards);
                string sanitized = Sanitize(displayName);
                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = Sanitize(wildcards[0].Path);
                }

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = "defaultgroup";
                }

                int sortHint = members.Min(member => member.PageNumber);
                groups.Add(new VariantGroupCreationInfo(
                    displayName,
                    sanitized,
                    members,
                    sortHint,
                    DefaultHandbookGroupHiddenCodePrefix,
                    DefaultHandbookGroupPageCodePrefix));
            }

            return groups;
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
            IReadOnlyList<AssetLocation> wildcards)
        {
            List<string> commonTitleWords = FindCommonTitleWords(members);
            List<string> wildcardWords = ExtractWildcardLiteralWords(wildcards?.FirstOrDefault()?.Path);

            bool commonMatchesWildcard = commonTitleWords.Count == 1
                && wildcardWords.Any(word => string.Equals(word, commonTitleWords[0], StringComparison.OrdinalIgnoreCase));

            string name;
            if (commonTitleWords.Count > 1 || commonMatchesWildcard || wildcardWords.Count == 0)
            {
                name = string.Join(" ", commonTitleWords);
            }
            else
            {
                name = string.Join(" ", wildcardWords);
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                name = GetLocalizedPageTitle(members?.FirstOrDefault());
            }

            return FormatStoneGroupDisplayName(string.IsNullOrWhiteSpace(name) ? DefaultGroupName : name);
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
