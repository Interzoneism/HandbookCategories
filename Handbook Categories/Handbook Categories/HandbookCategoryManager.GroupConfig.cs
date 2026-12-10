using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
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
        // Pinned groups ("order" set) sort below every page number, so they come first in their tab.
        private const int PinnedGroupSortBase = -2_000_000;
        private const int MaxPinnedGroupOrder = 1_000_000;

        private static readonly Dictionary<string, Regex> groupItemPatternCache = new(StringComparer.OrdinalIgnoreCase);

        // Page lookup from the last time groups were loaded, so saving a group can tell which
        // config entries still point at a page.
        private static Dictionary<string, GuiHandbookPage> lastGroupPageLookup;

        /// <summary>How one group's "items" list turned into pages on the last load.</summary>
        private sealed class GroupItemResolution
        {
            /// <summary>Pages that a wildcard or @mod entry matched (after exclusions).</summary>
            internal readonly HashSet<GuiHandbookPage> PatternPages = new();

            /// <summary>Plain codes with no page in this game, usually because their mod is off.</summary>
            internal readonly List<string> UnresolvedCodes = new();
        }

        private static void LoadGroupConfiguration()
        {
            if (capi == null)
            {
                groupConfig = HandbookGroupConfig.CreateDefault();
                groupConfigEntriesByHiddenCode.Clear();
                ResetNextGroupIdFromConfig();
                return;
            }

            HandbookGroupConfig loaded = capi.LoadModConfig<HandbookGroupConfig>(HandbookGroupConfig.ConfigFileName);
            bool shouldStore = false;

            if (loaded == null)
            {
                loaded = HandbookGroupConfig.CreateDefault();
                shouldStore = true;
            }
            else if (loaded.ConfigVersion < HandbookGroupConfig.CurrentVersion && loaded.Groups != null && loaded.Groups.Count > 0)
            {
                // The file is about to be rewritten in the new format; keep the old one in case.
                BackUpConfigFile(HandbookGroupConfig.ConfigFileName, "v1-backup");
            }

            groupConfig = loaded;
            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            if (NormalizeGroupConfiguration())
            {
                shouldStore = true;
            }

            if (shouldStore)
            {
                StoreGroupConfig();
            }
            else
            {
                ResetNextGroupIdFromConfig();
            }
        }

        private static bool NormalizeGroupConfiguration()
        {
            if (groupConfig == null)
            {
                groupConfig = HandbookGroupConfig.CreateDefault();
                groupConfigEntriesByHiddenCode.Clear();
                ResetNextGroupIdFromConfig();
                return false;
            }

            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            var normalizedGroups = new List<HandbookGroupConfigEntry>();
            var seenIds = new HashSet<int>();
            var seenHiddenCodes = new HashSet<string>(StringComparer.Ordinal);
            bool changed = false;

            if (groupConfig.ConfigVersion < HandbookGroupConfig.CurrentVersion)
            {
                groupConfig.ConfigVersion = HandbookGroupConfig.CurrentVersion;
                changed = true;
            }

            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                if (entry == null)
                {
                    changed = true;
                    continue;
                }

                if (entry.MemberPageCodes == null)
                {
                    entry.MemberPageCodes = new List<string>();
                    changed = true;
                }

                if (NormalizeGroupConfigEntry(entry, seenIds, seenHiddenCodes))
                {
                    changed = true;
                }

                normalizedGroups.Add(entry);
            }

            if (normalizedGroups.Count != groupConfig.Groups.Count)
            {
                changed = true;
            }

            groupConfig.Groups = normalizedGroups;

            groupConfigEntriesByHiddenCode.Clear();
            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                if (string.IsNullOrEmpty(entry?.HiddenCategoryCode))
                {
                    continue;
                }

                groupConfigEntriesByHiddenCode[entry.HiddenCategoryCode] = entry;
            }

            ResetNextGroupIdFromConfig();

            return changed;
        }

        private static bool NormalizeGroupConfigEntry(
            HandbookGroupConfigEntry entry,
            HashSet<int> seenIds,
            HashSet<string> seenHiddenCodes)
        {
            bool changed = MigrateLegacyGroupFields(entry);

            string trimmedName = entry.DisplayName?.Trim() ?? string.Empty;
            if (!string.Equals(trimmedName, entry.DisplayName, StringComparison.Ordinal))
            {
                entry.DisplayName = trimmedName;
                changed = true;
            }

            int id = entry.Id;
            if (id <= 0 || !seenIds.Add(id))
            {
                id = GetNextAvailableGroupId(seenIds);
                seenIds.Add(id);
                entry.Id = id;
                changed = true;
            }

            // Internal codes are worked out from the name and id each load instead of being saved,
            // so renaming a group in the file can't leave a stale code behind.
            string sanitizedName = Sanitize(string.IsNullOrWhiteSpace(entry.DisplayName) ? DefaultGroupName : entry.DisplayName);
            if (string.IsNullOrEmpty(sanitizedName))
            {
                sanitizedName = "group";
            }

            string suffix = entry.Id.ToString("D4", CultureInfo.InvariantCulture);
            entry.HiddenCategoryCode = string.Concat(GroupCategoryCodePrefix, sanitizedName, "-", suffix);
            entry.PageCode = string.Concat(GroupPageCodePrefix, sanitizedName, "-", suffix);
            seenHiddenCodes.Add(entry.HiddenCategoryCode);

            string category = string.IsNullOrWhiteSpace(entry.Category) ? null : entry.Category.Trim();
            if (!string.Equals(category, entry.Category, StringComparison.Ordinal))
            {
                entry.Category = category;
                changed = true;
            }

            entry.DisplayCategoryCode = GetCategoryCodeForGroupConfig(category);

            List<string> normalizedMembers = entry.MemberPageCodes
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Select(code => code.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!entry.MemberPageCodes.SequenceEqual(normalizedMembers, StringComparer.Ordinal))
            {
                entry.MemberPageCodes = normalizedMembers;
                changed = true;
            }

            string icon = string.IsNullOrWhiteSpace(entry.WeightSourcePageCode) ? null : entry.WeightSourcePageCode.Trim();
            if (!string.Equals(icon, entry.WeightSourcePageCode, StringComparison.Ordinal))
            {
                entry.WeightSourcePageCode = icon;
                changed = true;
            }

            if (entry.Order.HasValue)
            {
                int clamped = Math.Clamp(entry.Order.Value, -MaxPinnedGroupOrder, MaxPinnedGroupOrder);
                if (clamped != entry.Order.Value)
                {
                    entry.Order = clamped;
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// Moves a version 1 entry (displayName, displayCategoryCode, memberPageCodes, sortOrderHint...)
        /// onto the version 2 fields. Returns true when anything was moved, so the file gets rewritten.
        /// </summary>
        private static bool MigrateLegacyGroupFields(HandbookGroupConfigEntry entry)
        {
            bool migrated = false;

            if (entry.LegacyDisplayName != null)
            {
                if (string.IsNullOrWhiteSpace(entry.DisplayName))
                {
                    entry.DisplayName = entry.LegacyDisplayName;
                }

                entry.LegacyDisplayName = null;
                migrated = true;
            }

            if (entry.LegacyMemberPageCodes != null)
            {
                if (entry.MemberPageCodes == null || entry.MemberPageCodes.Count == 0)
                {
                    entry.MemberPageCodes = entry.LegacyMemberPageCodes;
                }

                entry.LegacyMemberPageCodes = null;
                migrated = true;
            }

            if (entry.LegacyWeightSourcePageCode != null)
            {
                if (string.IsNullOrWhiteSpace(entry.WeightSourcePageCode))
                {
                    entry.WeightSourcePageCode = entry.LegacyWeightSourcePageCode;
                }

                entry.LegacyWeightSourcePageCode = null;
                migrated = true;
            }

            if (entry.LegacyDisplayCategoryCode != null)
            {
                if (string.IsNullOrWhiteSpace(entry.Category))
                {
                    entry.Category = GetCategoryNameForGroupConfig(entry.LegacyDisplayCategoryCode);
                }

                entry.LegacyDisplayCategoryCode = null;
                migrated = true;
            }

            if (entry.LegacySortOrderHint.HasValue)
            {
                int hint = entry.LegacySortOrderHint.Value;

                // Groups made in game saved the clicked item's page number as both sortOrderHint
                // and pageNumber. A hint that no longer matches was changed by hand on purpose,
                // so it becomes an "order". Everything else goes back to sitting next to its items.
                bool editedByHand = hint >= 0
                    && hint != int.MaxValue
                    && (!entry.LegacyPageNumber.HasValue || entry.LegacyPageNumber.Value != hint);

                if (editedByHand && !entry.Order.HasValue)
                {
                    entry.Order = Math.Min(hint, MaxPinnedGroupOrder);
                }

                entry.LegacySortOrderHint = null;
                migrated = true;
            }

            if (entry.Id <= 0
                && (TryParseGroupIdSuffix(entry.LegacyHiddenCategoryCode, out int legacyId)
                    || TryParseGroupIdSuffix(entry.LegacyPageCode, out legacyId))
                && legacyId > 0)
            {
                entry.Id = legacyId;
                migrated = true;
            }

            if (entry.LegacyPageNumber.HasValue || entry.LegacyHiddenCategoryCode != null || entry.LegacyPageCode != null)
            {
                entry.LegacyPageNumber = null;
                entry.LegacyHiddenCategoryCode = null;
                entry.LegacyPageCode = null;
                migrated = true;
            }

            return migrated;
        }

        /// <summary>The tab code for a group's "category" name; null means the plain item list.</summary>
        private static string GetCategoryCodeForGroupConfig(string categoryName)
        {
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return null;
            }

            string trimmed = categoryName.Trim();

            // Tolerate a tab code pasted in from an old file.
            if (trimmed.StartsWith(CategoryCodePrefix, StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(CategoryCodePrefix.Length);
            }

            string sanitized = Sanitize(trimmed);
            return string.IsNullOrEmpty(sanitized) ? null : string.Concat(CategoryCodePrefix, sanitized);
        }

        /// <summary>The name to write as a group's "category" for a tab code.</summary>
        private static string GetCategoryNameForGroupConfig(string categoryCode)
        {
            if (string.IsNullOrWhiteSpace(categoryCode))
            {
                return null;
            }

            foreach (WordCategoryDefinition category in wordCategories)
            {
                if (category != null && string.Equals(category.CategoryCode, categoryCode, StringComparison.Ordinal))
                {
                    return category.CategoryName;
                }
            }

            if (displayNameByCategory.TryGetValue(categoryCode, out string displayName)
                && !string.IsNullOrWhiteSpace(displayName)
                && string.Equals(GetCategoryCodeForGroupConfig(displayName), categoryCode, StringComparison.Ordinal))
            {
                return displayName;
            }

            foreach (string builtInName in new[] { WoodGroupDisplayCategoryName, StoneGroupDisplayCategoryName, CeramicGroupDisplayCategoryName, EverythingGroupsDisplayCategoryName })
            {
                if (string.Equals(GetCategoryCodeForGroupConfig(builtInName), categoryCode, StringComparison.Ordinal))
                {
                    return builtInName;
                }
            }

            return categoryCode.StartsWith(CategoryCodePrefix, StringComparison.Ordinal)
                ? categoryCode.Substring(CategoryCodePrefix.Length)
                : categoryCode;
        }

        /// <summary>
        /// Keeps groups in a tab when the tab is renamed. Groups point at their tab by name, so
        /// without this a rename left every group in it pointing at a tab that no longer exists.
        /// </summary>
        private static void MoveGroupsToRenamedCategory(string oldCategoryCode, string newCategoryName)
        {
            if (groupConfig?.Groups == null || string.IsNullOrEmpty(oldCategoryCode) || string.IsNullOrWhiteSpace(newCategoryName))
            {
                return;
            }

            bool changed = false;
            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                if (entry != null && string.Equals(GetCategoryCodeForGroupConfig(entry.Category), oldCategoryCode, StringComparison.Ordinal))
                {
                    entry.Category = newCategoryName;
                    changed = true;
                }
            }

            if (changed)
            {
                StoreGroupConfig();
            }
        }

        private static int GetGroupSortHint(HandbookGroupConfigEntry entry, int naturalPosition)
        {
            if (entry?.Order is int order)
            {
                return PinnedGroupSortBase + Math.Clamp(order, -MaxPinnedGroupOrder, MaxPinnedGroupOrder);
            }

            return naturalPosition;
        }

        private static bool TryParseGroupItemToken(string token, out bool exclude, out string body)
        {
            exclude = false;
            body = token?.Trim();

            if (string.IsNullOrEmpty(body))
            {
                return false;
            }

            if (body[0] == '!' || body[0] == '-')
            {
                exclude = true;
                body = body.Substring(1).Trim();
            }

            if (body.StartsWith("game:", StringComparison.OrdinalIgnoreCase))
            {
                // Handbook codes leave out the vanilla domain ("item-knife-flint", not "item-game:knife-flint").
                body = body.Substring("game:".Length);
            }

            return body.Length > 0;
        }

        private static bool IsGroupItemPattern(string body)
        {
            return !string.IsNullOrEmpty(body) && (body[0] == '@' || body.IndexOf('*') >= 0 || body.IndexOf('?') >= 0);
        }

        /// <summary>An exact item: a full handbook code, or an item/block code without the "item-"/"block-" in front.</summary>
        private static GuiHandbookPage ResolveSingleGroupItem(string body, Dictionary<string, GuiHandbookPage> pageLookup)
        {
            if (string.IsNullOrEmpty(body) || pageLookup == null)
            {
                return null;
            }

            if (pageLookup.TryGetValue(body, out GuiHandbookPage page)
                || pageLookup.TryGetValue("item-" + body, out page)
                || pageLookup.TryGetValue("block-" + body, out page))
            {
                return page;
            }

            return null;
        }

        private static IEnumerable<GuiHandbookPage> MatchGroupItemPattern(string body, List<GuiHandbookPage> allPages)
        {
            if (allPages == null)
            {
                yield break;
            }

            if (body[0] == '@')
            {
                string domain = body.Substring(1).Trim().TrimEnd(':');
                if (domain.Length == 0)
                {
                    yield break;
                }

                foreach (GuiHandbookPage page in allPages)
                {
                    if (page != null && !page.IsDuplicate && string.Equals(GetPageDomain(page), domain, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return page;
                    }
                }

                yield break;
            }

            if (!groupItemPatternCache.TryGetValue(body, out Regex regex))
            {
                string expression = "^" + Regex.Escape(body).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                regex = new Regex(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                groupItemPatternCache[body] = regex;
            }

            foreach (GuiHandbookPage page in allPages)
            {
                string code = page?.PageCode;
                if (string.IsNullOrEmpty(code) || page.IsDuplicate)
                {
                    continue;
                }

                if (regex.IsMatch(code))
                {
                    yield return page;
                    continue;
                }

                string shortCode = StripPageClassPrefix(code);
                if (shortCode != null && regex.IsMatch(shortCode))
                {
                    yield return page;
                }
            }
        }

        private static string StripPageClassPrefix(string pageCode)
        {
            if (pageCode.StartsWith("item-", StringComparison.OrdinalIgnoreCase))
            {
                return pageCode.Substring("item-".Length);
            }

            if (pageCode.StartsWith("block-", StringComparison.OrdinalIgnoreCase))
            {
                return pageCode.Substring("block-".Length);
            }

            return null;
        }

        private static string GetPageDomain(GuiHandbookPage page)
        {
            if (page is GuiHandbookItemStackPage stackPage && stackPage.Stack?.Collectible?.Code != null)
            {
                return stackPage.Stack.Collectible.Code.Domain;
            }

            return null;
        }

        /// <summary>
        /// Turns a group's "items" list into pages. Plain codes are always included; exclusions
        /// (! or -) only take pages out of what wildcards and @mod entries matched.
        /// </summary>
        private static List<GuiHandbookPage> ResolveGroupItems(
            HandbookGroupConfigEntry entry,
            List<GuiHandbookPage> allPages,
            Dictionary<string, GuiHandbookPage> pageLookup,
            out GroupItemResolution resolution,
            out List<string> unmatchedPatterns)
        {
            resolution = new GroupItemResolution();
            unmatchedPatterns = null;
            var members = new List<GuiHandbookPage>();
            var seen = new HashSet<GuiHandbookPage>();
            var excluded = new HashSet<GuiHandbookPage>();

            foreach (string token in entry.MemberPageCodes)
            {
                if (!TryParseGroupItemToken(token, out bool exclude, out string body) || !exclude)
                {
                    continue;
                }

                if (IsGroupItemPattern(body))
                {
                    excluded.UnionWith(MatchGroupItemPattern(body, allPages));
                }
                else if (ResolveSingleGroupItem(body, pageLookup) is GuiHandbookPage single)
                {
                    excluded.Add(single);
                }
            }

            foreach (string token in entry.MemberPageCodes)
            {
                if (!TryParseGroupItemToken(token, out bool exclude, out string body) || exclude)
                {
                    continue;
                }

                if (IsGroupItemPattern(body))
                {
                    bool any = false;
                    foreach (GuiHandbookPage match in MatchGroupItemPattern(body, allPages).OrderBy(page => page.PageNumber))
                    {
                        any = true;
                        if (excluded.Contains(match))
                        {
                            continue;
                        }

                        resolution.PatternPages.Add(match);
                        if (seen.Add(match))
                        {
                            members.Add(match);
                        }
                    }

                    if (!any)
                    {
                        unmatchedPatterns ??= new List<string>();
                        unmatchedPatterns.Add(body);
                    }

                    continue;
                }

                GuiHandbookPage page = ResolveSingleGroupItem(body, pageLookup);
                if (page == null)
                {
                    resolution.UnresolvedCodes.Add(body);
                    continue;
                }

                if (seen.Add(page))
                {
                    members.Add(page);
                }
            }

            return members;
        }

        private static void LoadGroupPagesFromConfig(List<GuiHandbookPage> allPages)
        {
            // Every rebuild creates new group pages, so free the old ones' title textures
            // (GPU memory) and cached search data instead of leaking them each time.
            RetireGroupPages(activeGroupPages);
            groupItemResolutionByHiddenCode.Clear();
            lastGroupPageLookup = null;
            activeGroupPages.Clear();
            groupsByMemberPage.Clear();
            groupByHiddenCategoryCode.Clear();
            groupPagesByDisplayCategory.Clear();
            pendingGroupCreations.Clear();
            // Group navigation history is intentionally kept here. Categories are rebuilt
            // after every drag-and-drop or config save, and clearing the history then left
            // the player stranded inside a group with a dead Back button. Stale entries are
            // pruned in PruneGroupNavigationHistory once the groups have been re-registered.

            // With the Groups feature switched off, saved groups stay in the config but aren't shown.
            if (!groupsEnabled || groupConfig?.Groups == null || groupConfig.Groups.Count == 0 || allPages == null || allPages.Count == 0)
            {
                ResetNextGroupIdFromConfig();
                return;
            }

            Dictionary<string, GuiHandbookPage> pageLookup = allPages
                .Where(page => page != null && !string.IsNullOrEmpty(page.PageCode))
                .GroupBy(page => page.PageCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            lastGroupPageLookup = pageLookup;

            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                if (entry == null)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(entry.HiddenCategoryCode))
                {
                    groupConfigEntriesByHiddenCode[entry.HiddenCategoryCode] = entry;
                }

                List<GuiHandbookPage> members = ResolveGroupItems(entry, allPages, pageLookup, out GroupItemResolution resolution, out List<string> unmatchedPatterns);

                if (!string.IsNullOrEmpty(entry.HiddenCategoryCode))
                {
                    groupItemResolutionByHiddenCode[entry.HiddenCategoryCode] = resolution;
                }

                if (resolution.UnresolvedCodes.Count > 0)
                {
                    LogMissingGroupMembers(entry, resolution.UnresolvedCodes);
                }

                if (unmatchedPatterns != null)
                {
                    LogMissingGroupMembers(entry, unmatchedPatterns);
                }

                if (members.Count == 0)
                {
                    continue;
                }

                var groupPage = new GroupHandbookPage(
                    entry.PageCode,
                    entry.HiddenCategoryCode,
                    entry.DisplayCategoryCode,
                    entry.DisplayName,
                    members);

                GuiHandbookPage weightSource = null;
                if (!string.IsNullOrEmpty(entry.WeightSourcePageCode)
                    && TryParseGroupItemToken(entry.WeightSourcePageCode, out _, out string iconCode))
                {
                    weightSource = ResolveSingleGroupItem(iconCode, pageLookup);
                    if (weightSource == null)
                    {
                        LogMissingWeightSource(entry);
                    }
                }

                weightSource ??= members.FirstOrDefault();

                // Without an "order" the group sits where its icon item would be.
                int naturalPosition = weightSource?.PageNumber ?? members.Min(member => member.PageNumber);
                groupPage.PageNumber = Math.Max(0, naturalPosition);
                groupPage.SetSortOrderHint(GetGroupSortHint(entry, naturalPosition));

                groupPage.AdoptAppearanceFrom(weightSource);
                activeGroupPages.Add(groupPage);
            }

            ResetNextGroupIdFromConfig();
        }

        private static int GetNextAvailableGroupId(HashSet<int> seenIds)
        {
            int candidate = 1;

            if (seenIds != null && seenIds.Count > 0)
            {
                candidate = seenIds.Max() + 1;
            }

            if (seenIds == null)
            {
                return candidate;
            }

            while (seenIds.Contains(candidate))
            {
                candidate++;
            }

            return candidate;
        }

        private static void ResetNextGroupIdFromConfig()
        {
            nextGroupId = ComputeNextGroupIdFromConfig();
        }

        private static int ComputeNextGroupIdFromConfig()
        {
            if (groupConfig?.Groups == null || groupConfig.Groups.Count == 0)
            {
                return 1;
            }

            int maxId = 0;
            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                int id = ExtractGroupIdFromEntry(entry);
                if (id > maxId)
                {
                    maxId = id;
                }
            }

            return maxId > 0 ? maxId + 1 : 1;
        }

        private static int ExtractGroupIdFromEntry(HandbookGroupConfigEntry entry)
        {
            if (entry == null)
            {
                return 0;
            }

            if (entry.Id > 0)
            {
                return entry.Id;
            }

            if (TryParseGroupIdSuffix(entry.HiddenCategoryCode, out int hiddenId))
            {
                entry.Id = hiddenId;
                return hiddenId;
            }

            if (TryParseGroupIdSuffix(entry.PageCode, out int pageId))
            {
                entry.Id = pageId;
                return pageId;
            }

            return 0;
        }

        private static bool TryParseGroupIdSuffix(string value, out int id)
        {
            id = 0;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int dashIndex = value.LastIndexOf('-');
            if (dashIndex < 0 || dashIndex >= value.Length - 1)
            {
                return false;
            }

            string suffix = value.Substring(dashIndex + 1);
            return int.TryParse(suffix, out id);
        }


        private static void StoreGroupConfig()
        {
            groupConfig ??= HandbookGroupConfig.CreateDefault();
            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            NormalizeGroupConfiguration();

            if (capi == null)
            {
                ResetNextGroupIdFromConfig();
                return;
            }

            capi.StoreModConfig(groupConfig, HandbookGroupConfig.ConfigFileName);
            RememberConfigFileTimes();
            ResetNextGroupIdFromConfig();
        }


        private static HandbookGroupConfigEntry FindGroupConfigEntry(string hiddenCode)
        {
            if (groupConfig?.Groups == null || string.IsNullOrEmpty(hiddenCode))
            {
                return null;
            }

            foreach (HandbookGroupConfigEntry candidate in groupConfig.Groups)
            {
                if (candidate != null && string.Equals(candidate.HiddenCategoryCode, hiddenCode, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>Copies a group page's name and tab onto its config entry, keeping how the player spelled the tab.</summary>
        private static void CopyGroupPageToConfigEntry(GroupHandbookPage groupPage, HandbookGroupConfigEntry entry)
        {
            entry.DisplayName = groupPage.DisplayName ?? entry.DisplayName ?? string.Empty;

            string categoryCode = groupPage.DisplayCategoryCode;
            if (!string.Equals(GetCategoryCodeForGroupConfig(entry.Category), categoryCode, StringComparison.Ordinal))
            {
                entry.Category = GetCategoryNameForGroupConfig(categoryCode);
            }

            entry.DisplayCategoryCode = categoryCode;
        }

        private static void PersistGroupToConfig(
            GroupHandbookPage groupPage,
            GuiHandbookPage referencePage,
            int groupId)
        {
            if (groupPage == null)
            {
                return;
            }

            groupConfig ??= HandbookGroupConfig.CreateDefault();
            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (string.IsNullOrEmpty(hiddenCode))
            {
                return;
            }

            int id = groupId;
            if (id <= 0 && !TryParseGroupIdSuffix(hiddenCode, out id) && !TryParseGroupIdSuffix(groupPage.PageCode, out id))
            {
                id = ComputeNextGroupIdFromConfig();
            }

            string weightSourceCode = referencePage?.PageCode;
            if (string.IsNullOrWhiteSpace(weightSourceCode))
            {
                weightSourceCode = groupPage.Members?
                    .FirstOrDefault(page => !string.IsNullOrWhiteSpace(page?.PageCode))?
                    .PageCode;
            }

            HandbookGroupConfigEntry entry = FindGroupConfigEntry(hiddenCode);
            if (entry == null)
            {
                // New groups get no "order": they sit next to their items until the player pins them.
                entry = new HandbookGroupConfigEntry();
                groupConfig.Groups.Add(entry);
            }

            entry.Id = id > 0 ? id : entry.Id;
            entry.HiddenCategoryCode = hiddenCode;
            entry.PageCode = groupPage.PageCode ?? string.Empty;
            CopyGroupPageToConfigEntry(groupPage, entry);
            entry.WeightSourcePageCode = weightSourceCode;
            entry.MemberPageCodes = BuildConfigMemberCodes(groupPage, entry);

            groupConfigEntriesByHiddenCode[hiddenCode] = entry;

            StoreGroupConfig();
        }

        private static void UpdateConfigEntryMembers(GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return;
            }

            groupConfig ??= HandbookGroupConfig.CreateDefault();
            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (string.IsNullOrEmpty(hiddenCode))
            {
                return;
            }

            HandbookGroupConfigEntry entry = FindGroupConfigEntry(hiddenCode);
            if (entry == null)
            {
                entry = new HandbookGroupConfigEntry
                {
                    HiddenCategoryCode = hiddenCode,
                    PageCode = groupPage.PageCode ?? string.Empty
                };

                if (!TryParseGroupIdSuffix(hiddenCode, out int parsedId) && !TryParseGroupIdSuffix(groupPage.PageCode, out parsedId))
                {
                    parsedId = ComputeNextGroupIdFromConfig();
                }

                entry.Id = parsedId;
                groupConfig.Groups.Add(entry);
            }
            else
            {
                entry.PageCode = groupPage.PageCode ?? entry.PageCode;
            }

            CopyGroupPageToConfigEntry(groupPage, entry);
            entry.MemberPageCodes = BuildConfigMemberCodes(groupPage, entry);

            groupConfigEntriesByHiddenCode[hiddenCode] = entry;

            StoreGroupConfig();
        }

        /// <summary>
        /// The "items" list to save for a group after it changed in game. The player's own entries
        /// are kept as written (wildcards, @mods, exclusions, and codes whose mod is off right now);
        /// only items added in game are appended, and items taken out of a wildcard's matches get a
        /// "!" exclusion so they stay out.
        /// </summary>
        private static List<string> BuildConfigMemberCodes(GroupHandbookPage groupPage, HandbookGroupConfigEntry entry)
        {
            var codes = new List<string>();
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var members = new HashSet<GuiHandbookPage>(groupPage?.Members?.Where(page => page != null) ?? Enumerable.Empty<GuiHandbookPage>());
            var covered = new HashSet<GuiHandbookPage>();
            Dictionary<string, GuiHandbookPage> lookup = lastGroupPageLookup;

            GroupItemResolution resolution = null;
            string hiddenCode = groupPage?.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode))
            {
                groupItemResolutionByHiddenCode.TryGetValue(hiddenCode, out resolution);
            }

            void Add(string code)
            {
                if (!string.IsNullOrWhiteSpace(code) && seenCodes.Add(code.Trim()))
                {
                    codes.Add(code.Trim());
                }
            }

            if (entry?.MemberPageCodes != null)
            {
                foreach (string token in entry.MemberPageCodes)
                {
                    if (!TryParseGroupItemToken(token, out bool exclude, out string body))
                    {
                        continue;
                    }

                    if (IsGroupItemPattern(body))
                    {
                        Add(token);
                        continue;
                    }

                    GuiHandbookPage page = ResolveSingleGroupItem(body, lookup);

                    if (exclude)
                    {
                        // An item put back into the group in game no longer needs its exclusion.
                        if (page == null || !members.Contains(page))
                        {
                            Add(token);
                        }

                        continue;
                    }

                    if (page == null)
                    {
                        Add(token);
                    }
                    else if (members.Contains(page))
                    {
                        Add(token);
                        covered.Add(page);
                    }
                }
            }

            if (resolution != null)
            {
                foreach (GuiHandbookPage page in resolution.PatternPages)
                {
                    if (members.Contains(page))
                    {
                        covered.Add(page);
                    }
                }
            }

            if (groupPage?.Members != null)
            {
                foreach (GuiHandbookPage member in groupPage.Members)
                {
                    if (member != null && !covered.Contains(member))
                    {
                        Add(member.PageCode);
                    }
                }
            }

            if (resolution != null)
            {
                foreach (GuiHandbookPage page in resolution.PatternPages.OrderBy(page => page.PageNumber))
                {
                    if (!members.Contains(page) && !string.IsNullOrEmpty(page.PageCode))
                    {
                        Add("!" + page.PageCode);
                    }
                }
            }

            return codes;
        }

        private static void RemoveGroupFromConfig(GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return;
            }

            groupConfig ??= HandbookGroupConfig.CreateDefault();
            groupConfig.Groups ??= new List<HandbookGroupConfigEntry>();

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (string.IsNullOrEmpty(hiddenCode))
            {
                return;
            }

            HandbookGroupConfigEntry entry = null;
            int entryIndex = -1;
            for (int i = 0; i < groupConfig.Groups.Count; i++)
            {
                HandbookGroupConfigEntry candidate = groupConfig.Groups[i];
                if (candidate != null && string.Equals(candidate.HiddenCategoryCode, hiddenCode, StringComparison.Ordinal))
                {
                    entry = candidate;
                    entryIndex = i;
                    break;
                }
            }

            groupConfigEntriesByHiddenCode.Remove(hiddenCode);

            if (entryIndex < 0)
            {
                return;
            }

            groupConfig.Groups.RemoveAt(entryIndex);
            StoreGroupConfig();
        }

        private static void LogMissingGroupMembers(HandbookGroupConfigEntry entry, List<string> missingCodes)
        {
            if (entry == null || missingCodes == null || missingCodes.Count == 0)
            {
                return;
            }

            string label = string.IsNullOrWhiteSpace(entry.DisplayName)
                ? entry.HiddenCategoryCode ?? "unknown"
                : entry.DisplayName.Trim();

            string codes = string.Join(", ", missingCodes.Distinct(StringComparer.OrdinalIgnoreCase));
            capi?.Logger?.Debug("[HandbookCategories] Missing handbook pages for group \"{0}\" ({1}): {2}", label, entry.HiddenCategoryCode, codes);
        }

        private static void LogMissingWeightSource(HandbookGroupConfigEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.WeightSourcePageCode))
            {
                return;
            }

            string label = string.IsNullOrWhiteSpace(entry.DisplayName)
                ? entry.HiddenCategoryCode ?? "unknown"
                : entry.DisplayName.Trim();

            capi?.Logger?.Debug("[HandbookCategories] Missing icon source page \"{0}\" for group \"{1}\" ({2}).", entry.WeightSourcePageCode, label, entry.HiddenCategoryCode);
        }
    }
}
