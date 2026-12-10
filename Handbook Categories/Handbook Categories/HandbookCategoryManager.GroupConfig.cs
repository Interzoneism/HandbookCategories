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

            groupConfig = loaded ?? HandbookGroupConfig.CreateDefault();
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
                groupConfig.Groups = normalizedGroups;
                changed = true;
            }
            else if (!ReferenceEquals(groupConfig.Groups, normalizedGroups))
            {
                groupConfig.Groups = normalizedGroups;
            }

            groupConfigEntriesByHiddenCode.Clear();
            foreach (HandbookGroupConfigEntry entry in groupConfig.Groups)
            {
                if (entry?.HiddenCategoryCode == null)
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
            bool changed = false;

            entry.DisplayName ??= string.Empty;

            int id = entry.Id;
            if (id <= 0 && !TryParseGroupIdSuffix(entry.HiddenCategoryCode, out id) && !TryParseGroupIdSuffix(entry.PageCode, out id))
            {
                id = GetNextAvailableGroupId(seenIds);
                changed = true;
            }

            if (id <= 0)
            {
                id = GetNextAvailableGroupId(seenIds);
                changed = true;
            }

            entry.Id = id;

            if (!seenIds.Add(entry.Id))
            {
                int newId = GetNextAvailableGroupId(seenIds);
                entry.Id = newId;
                seenIds.Add(newId);
                changed = true;
            }

            string sanitizedName = Sanitize(string.IsNullOrWhiteSpace(entry.DisplayName) ? DefaultGroupName : entry.DisplayName);
            if (string.IsNullOrEmpty(sanitizedName))
            {
                sanitizedName = "group";
            }

            string preferredHiddenCode = string.Concat(GroupCategoryCodePrefix, sanitizedName, "-", entry.Id.ToString("D4"));
            if (string.IsNullOrEmpty(entry.HiddenCategoryCode) || !seenHiddenCodes.Add(entry.HiddenCategoryCode))
            {
                entry.HiddenCategoryCode = preferredHiddenCode;
                seenHiddenCodes.Add(entry.HiddenCategoryCode);
                changed = true;
            }

            if (string.IsNullOrEmpty(entry.PageCode))
            {
                entry.PageCode = string.Concat(GroupPageCodePrefix, sanitizedName, "-", entry.Id.ToString("D4"));
                changed = true;
            }

            List<string> normalizedMembers = entry.MemberPageCodes
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Select(code => code.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (!entry.MemberPageCodes.SequenceEqual(normalizedMembers, StringComparer.OrdinalIgnoreCase))
            {
                entry.MemberPageCodes = normalizedMembers;
                changed = true;
            }

            if (!string.IsNullOrEmpty(entry.WeightSourcePageCode))
            {
                string trimmed = entry.WeightSourcePageCode.Trim();
                if (!string.Equals(entry.WeightSourcePageCode, trimmed, StringComparison.Ordinal))
                {
                    entry.WeightSourcePageCode = trimmed;
                    changed = true;
                }
            }

            if (entry.SortOrderHint < 0)
            {
                entry.SortOrderHint = int.MaxValue;
                changed = true;
            }

            if (entry.PageNumber < 0)
            {
                entry.PageNumber = 0;
                changed = true;
            }

            return changed;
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

        private static void LoadGroupPagesFromConfig(List<GuiHandbookPage> allPages)
        {
            // Every rebuild creates new group pages, so free the old ones' title textures
            // (GPU memory) and cached search data instead of leaking them each time.
            RetireGroupPages(activeGroupPages);
            unresolvedMemberCodesByHiddenCode.Clear();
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

                var members = new List<GuiHandbookPage>();
                List<string> missingCodes = null;

                foreach (string memberCode in entry.MemberPageCodes)
                {
                    if (string.IsNullOrWhiteSpace(memberCode))
                    {
                        continue;
                    }

                    if (pageLookup.TryGetValue(memberCode, out GuiHandbookPage page))
                    {
                        if (!members.Contains(page))
                        {
                            members.Add(page);
                        }
                    }
                    else
                    {
                        missingCodes ??= new List<string>();
                        missingCodes.Add(memberCode);
                    }
                }

                if (missingCodes != null && missingCodes.Count > 0)
                {
                    LogMissingGroupMembers(entry, missingCodes);

                    // Remember them so editing the group in game doesn't delete them from the
                    // config (they are usually pages from a mod that is switched off right now).
                    if (!string.IsNullOrEmpty(entry.HiddenCategoryCode))
                    {
                        unresolvedMemberCodesByHiddenCode[entry.HiddenCategoryCode] = missingCodes;
                    }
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

                groupPage.PageNumber = entry.PageNumber;
                groupPage.SetSortOrderHint(entry.SortOrderHint);

                GuiHandbookPage weightSource = null;
                if (!string.IsNullOrEmpty(entry.WeightSourcePageCode))
                {
                    pageLookup.TryGetValue(entry.WeightSourcePageCode, out weightSource);
                    if (weightSource == null)
                    {
                        LogMissingWeightSource(entry);
                    }
                }

                if (weightSource == null)
                {
                    weightSource = members.FirstOrDefault();
                }

                groupPage.AdoptAppearanceFrom(weightSource);
                activeGroupPages.Add(groupPage);
            }

            ResetNextGroupIdFromConfig();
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
            ResetNextGroupIdFromConfig();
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

            List<string> memberCodes = BuildConfigMemberCodes(groupPage);

            string weightSourceCode = referencePage?.PageCode;
            if (string.IsNullOrWhiteSpace(weightSourceCode))
            {
                weightSourceCode = groupPage.Members?
                    .FirstOrDefault(page => !string.IsNullOrWhiteSpace(page?.PageCode))?
                    .PageCode;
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

            if (entry == null)
            {
                entry = new HandbookGroupConfigEntry();
                groupConfig.Groups.Add(entry);
                entryIndex = groupConfig.Groups.Count - 1;
            }

            entry.Id = id > 0 ? id : entry.Id;
            entry.HiddenCategoryCode = hiddenCode;
            entry.PageCode = groupPage.PageCode ?? string.Empty;
            entry.DisplayCategoryCode = groupPage.DisplayCategoryCode;
            entry.DisplayName = groupPage.DisplayName ?? string.Empty;
            entry.SortOrderHint = groupPage.SortOrderHint;
            entry.PageNumber = groupPage.PageNumber;
            entry.WeightSourcePageCode = weightSourceCode;
            entry.MemberPageCodes = memberCodes;

            groupConfig.Groups[entryIndex] = entry;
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

            if (entry == null)
            {
                entry = new HandbookGroupConfigEntry
                {
                    HiddenCategoryCode = hiddenCode,
                    PageCode = groupPage.PageCode ?? string.Empty,
                    DisplayCategoryCode = groupPage.DisplayCategoryCode,
                    DisplayName = groupPage.DisplayName ?? string.Empty,
                    SortOrderHint = groupPage.SortOrderHint,
                    PageNumber = groupPage.PageNumber
                };

                if (!TryParseGroupIdSuffix(hiddenCode, out int parsedId) && !TryParseGroupIdSuffix(groupPage.PageCode, out parsedId))
                {
                    parsedId = ComputeNextGroupIdFromConfig();
                }

                entry.Id = parsedId;
                groupConfig.Groups.Add(entry);
                entryIndex = groupConfig.Groups.Count - 1;
            }
            else
            {
                entry.PageCode = groupPage.PageCode ?? entry.PageCode;
                entry.DisplayCategoryCode = groupPage.DisplayCategoryCode;
                entry.DisplayName = groupPage.DisplayName ?? entry.DisplayName;
                entry.SortOrderHint = groupPage.SortOrderHint;
                entry.PageNumber = groupPage.PageNumber;
            }

            entry.MemberPageCodes = BuildConfigMemberCodes(groupPage);

            groupConfig.Groups[entryIndex] = entry;
            groupConfigEntriesByHiddenCode[hiddenCode] = entry;

            StoreGroupConfig();
        }

        /// <summary>
        /// The member codes to save for a group: its current members, plus members the config
        /// listed that aren't loaded in this game, so they come back when their mod is enabled again.
        /// </summary>
        private static List<string> BuildConfigMemberCodes(GroupHandbookPage groupPage)
        {
            var codes = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (groupPage?.Members != null)
            {
                foreach (GuiHandbookPage member in groupPage.Members)
                {
                    string code = member?.PageCode;
                    if (!string.IsNullOrWhiteSpace(code) && seen.Add(code))
                    {
                        codes.Add(code);
                    }
                }
            }

            string hiddenCode = groupPage?.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode)
                && unresolvedMemberCodesByHiddenCode.TryGetValue(hiddenCode, out List<string> unresolved)
                && unresolved != null)
            {
                foreach (string code in unresolved)
                {
                    if (!string.IsNullOrWhiteSpace(code) && seen.Add(code))
                    {
                        codes.Add(code);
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
