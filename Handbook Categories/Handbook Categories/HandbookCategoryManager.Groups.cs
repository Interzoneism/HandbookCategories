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
        internal static bool TryHandleGroupShiftClick(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GuiHandbookPage selectedPage)
        {
            if (!enableGroupCreationHotkeys)
            {
                return false;
            }

            return TryHandleGroupClick(
                dialog,
                overviewGui,
                searchList,
                selectedPage,
                GetNormalizedPageCode,
                ExtractOrderedPageCodeWords,
                minimumWordCount: 3);
        }

        internal static bool TryHandleGroupCtrlClick(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GuiHandbookPage selectedPage)
        {
            if (!enableGroupCreationHotkeys)
            {
                return false;
            }

            return TryHandleGroupClick(
                dialog,
                overviewGui,
                searchList,
                selectedPage,
                GetLocalizedPageTitle,
                ExtractOrderedWordsPreservingCase,
                minimumWordCount: 2);
        }

        internal static bool TryHandleSinglePageGroupClick(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GuiHandbookPage selectedPage)
        {
            if (!enableGroupCreationHotkeys)
            {
                return false;
            }

            if (dialog == null || selectedPage == null)
            {
                return false;
            }

            if (selectedPage is GroupHandbookPage)
            {
                return true;
            }

            string displayCategoryCode = dialog.currentCatgoryCode;
            if (RejectGroupEditInAutoBuiltCategory(dialog, displayCategoryCode))
            {
                return true;
            }

            if (HasGroupInDisplayCategory(selectedPage, displayCategoryCode))
            {
                return true;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages || shownPages.Count == 0)
            {
                return false;
            }

            int selectedIndex = shownPages.IndexOf(selectedPage);
            if (selectedIndex < 0)
            {
                return false;
            }

            PendingGroupCreation pending = new(
                dialog,
                overviewGui,
                searchList,
                shownPages,
                new List<GuiHandbookPage> { selectedPage },
                selectedIndex,
                displayCategoryCode,
                selectedPage);

            pendingGroupCreations[dialog] = pending;

            string defaultName = GetDefaultGroupName(selectedPage);
            ShowGroupNamePrompt(pending, defaultName);

            return true;
        }

        private static bool HasGroupInDisplayCategory(GuiHandbookPage page, string displayCategoryCode)
        {
            if (page == null)
            {
                return false;
            }

            if (!groupsByMemberPage.TryGetValue(page, out List<GroupHandbookPage> groups) || groups == null || groups.Count == 0)
            {
                return false;
            }

            string targetKey = GetGroupDisplayKey(displayCategoryCode);

            foreach (GroupHandbookPage group in groups)
            {
                if (group == null)
                {
                    continue;
                }

                string groupKey = GetGroupDisplayKey(group.DisplayCategoryCode);
                if (string.Equals(groupKey, targetKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RegisterMemberToGroup(GuiHandbookPage member, GroupHandbookPage group)
        {
            if (member == null || group == null)
            {
                return;
            }

            if (!groupsByMemberPage.TryGetValue(member, out List<GroupHandbookPage> groups) || groups == null)
            {
                groups = new List<GroupHandbookPage>();
                groupsByMemberPage[member] = groups;
            }

            if (!groups.Contains(group))
            {
                groups.Add(group);
            }
        }

        private static void UnregisterMemberFromGroup(GuiHandbookPage member, GroupHandbookPage group)
        {
            if (member == null)
            {
                return;
            }

            if (!groupsByMemberPage.TryGetValue(member, out List<GroupHandbookPage> groups) || groups == null || groups.Count == 0)
            {
                return;
            }

            for (int i = groups.Count - 1; i >= 0; i--)
            {
                GroupHandbookPage existing = groups[i];
                if (existing == null || ReferenceEquals(existing, group))
                {
                    groups.RemoveAt(i);
                }
            }

            if (groups.Count == 0)
            {
                groupsByMemberPage.Remove(member);
            }
        }

        private static bool TryHandleGroupClick(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GuiHandbookPage selectedPage,
            System.Func<GuiHandbookPage, string> keySelector,
            System.Func<string, List<string>> wordExtractor,
            int minimumWordCount = 0)
        {
            if (dialog == null || selectedPage == null)
            {
                return false;
            }

            string displayCategoryCode = dialog.currentCatgoryCode;

            if (RejectGroupEditInAutoBuiltCategory(dialog, displayCategoryCode))
            {
                return true;
            }

            if (selectedPage is GroupHandbookPage existingGroup)
            {
                return TryRemoveGroupPage(dialog, overviewGui, searchList, existingGroup);
            }

            if (HasGroupInDisplayCategory(selectedPage, displayCategoryCode))
            {
                return false;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages || shownPages.Count == 0)
            {
                return false;
            }

            int selectedIndex = shownPages.IndexOf(selectedPage);
            if (selectedIndex < 0)
            {
                return false;
            }

            List<HiddenPageEntry> candidateEntries = new()
            {
                new HiddenPageEntry(selectedPage, selectedIndex)
            };

            string selectedKey = GetGroupingKey(selectedPage, keySelector);
            List<string> selectedWords = ExtractWordsForGrouping(selectedKey, wordExtractor);
            if (minimumWordCount > 0 && selectedWords.Count > 0 && selectedWords.Count < minimumWordCount)
            {
                return false;
            }
            if (selectedWords.Count == 0 && !string.IsNullOrWhiteSpace(selectedKey))
            {
                selectedWords.Add(selectedKey.Trim());
            }

            bool allowMatches = selectedWords.Count > 0;
            int? allowedDifferingIndex = null;

            foreach (int index in EnumerateGroupSearchOrder(shownPages.Count, selectedIndex))
            {
                if (shownPages[index] is not GuiHandbookPage candidate || ReferenceEquals(candidate, selectedPage))
                {
                    continue;
                }

                if (candidate is GroupHandbookPage || HasGroupInDisplayCategory(candidate, displayCategoryCode))
                {
                    continue;
                }

                string candidateKey = GetGroupingKey(candidate, keySelector);
                if (string.IsNullOrWhiteSpace(candidateKey))
                {
                    continue;
                }

                List<string> candidateWords = ExtractWordsForGrouping(candidateKey, wordExtractor);
                if (minimumWordCount > 0 && candidateWords.Count > 0 && candidateWords.Count < minimumWordCount)
                {
                    continue;
                }
                if (candidateWords.Count == 0)
                {
                    candidateWords.Add(candidateKey.Trim());
                }

                if (!allowMatches)
                {
                    continue;
                }

                if (!TitlesMatchAllowingOneWordDifference(selectedWords, candidateWords, out int differingIndex))
                {
                    continue;
                }

                if (allowedDifferingIndex.HasValue)
                {
                    if (differingIndex >= 0 && allowedDifferingIndex.Value != differingIndex)
                    {
                        continue;
                    }
                }
                else if (differingIndex >= 0)
                {
                    allowedDifferingIndex = differingIndex;
                }

                candidateEntries.Add(new HiddenPageEntry(candidate, index));
            }

            candidateEntries.Sort((a, b) => a.Index.CompareTo(b.Index));

            List<GuiHandbookPage> members = new();
            foreach (HiddenPageEntry entry in candidateEntries)
            {
                if (entry?.Page == null)
                {
                    continue;
                }

                if (!members.Contains(entry.Page))
                {
                    members.Add(entry.Page);
                }
            }

            if (members.Count == 0)
            {
                members.Add(selectedPage);
            }

            int insertIndex = candidateEntries.Count > 0
                ? Math.Max(0, candidateEntries.Min(entry => entry.Index))
                : selectedIndex;

            PendingGroupCreation pending = new(
                dialog,
                overviewGui,
                searchList,
                shownPages,
                members,
                insertIndex,
                dialog.currentCatgoryCode,
                selectedPage);

            pendingGroupCreations[dialog] = pending;

            string defaultName = GetDefaultGroupName(selectedPage);
            ShowGroupNamePrompt(pending, defaultName);

            return true;
        }

        private static IEnumerable<int> EnumerateGroupSearchOrder(int pageCount, int selectedIndex)
        {
            if (pageCount <= 0)
            {
                yield break;
            }

            if (selectedIndex < 0)
            {
                selectedIndex = 0;
            }
            else if (selectedIndex >= pageCount)
            {
                selectedIndex = pageCount - 1;
            }

            for (int index = selectedIndex + 1; index < pageCount; index++)
            {
                yield return index;
            }

            for (int index = selectedIndex - 1; index >= 0; index--)
            {
                yield return index;
            }
        }

        internal static bool TryAddPageToGroup(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GroupHandbookPage groupPage,
            GuiHandbookPage memberPage)
        {
            if (dialog == null || groupPage == null || memberPage == null)
            {
                return false;
            }

            if (ReferenceEquals(groupPage, memberPage) || memberPage is GroupHandbookPage)
            {
                return false;
            }

            if (RejectGroupEditInAutoBuiltCategory(dialog, groupPage.DisplayCategoryCode))
            {
                return false;
            }

            if (HasGroupInDisplayCategory(memberPage, groupPage.DisplayCategoryCode))
            {
                return false;
            }

            bool added = groupPage.AddMembers(new[] { memberPage });
            if (!added)
            {
                return false;
            }

            RegisterMemberToGroup(memberPage, groupPage);

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode))
            {
                pagesByCategory[hiddenCode] = groupPage.Members
                    .Where(page => page != null)
                    .ToList();
            }

            UpdateConfigEntryMembers(groupPage);

            if (ShownPagesField?.GetValue(dialog) is List<IFlatListItem> shownPages)
            {
                int index = shownPages.IndexOf(memberPage);
                if (index >= 0)
                {
                    shownPages.RemoveAt(index);

                    searchList?.CalcTotalHeight();

                    if (overviewGui != null)
                    {
                        UpdateScrollArea(overviewGui, GetListHeight(dialog));
                    }
                }
            }

            CenterSearchListOnPage(overviewGui, searchList, groupPage);
            AddRowHighlight(groupPage, CollapseHighlightColor, RowHighlightDurationMs);

            return true;
        }

        internal static bool TryRemovePageFromGroup(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GroupHandbookPage groupPage,
            GuiHandbookPage memberPage)
        {
            if (dialog == null || groupPage == null || memberPage == null)
            {
                return false;
            }

            bool removed = groupPage.RemoveMember(memberPage);
            if (!removed)
            {
                return false;
            }

            UnregisterMemberFromGroup(memberPage, groupPage);

            string hiddenCode = groupPage.HiddenCategoryCode;
            List<GuiHandbookPage> remainingMembers = groupPage.Members
                .Where(page => page != null)
                .ToList();

            if (!string.IsNullOrEmpty(hiddenCode))
            {
                if (remainingMembers.Count > 0)
                {
                    pagesByCategory[hiddenCode] = remainingMembers;
                }
                else
                {
                    pagesByCategory.Remove(hiddenCode);
                }
            }

            List<IFlatListItem> shownPages = null;
            if (ShownPagesField?.GetValue(dialog) is List<IFlatListItem> currentPages && currentPages != null)
            {
                shownPages = currentPages;
                RemovePageFromShownPages(currentPages, memberPage);
            }

            if (remainingMembers.Count == 0)
            {
                if (TryRemoveGroupPage(dialog, overviewGui, searchList, groupPage))
                {
                    return true;
                }

                HandleEmptyGroupRemoval(dialog, overviewGui, searchList, groupPage, shownPages);
                return true;
            }

            UpdateConfigEntryMembers(groupPage);

            searchList ??= overviewGui?.GetFlatList("stacklist");
            searchList?.CalcTotalHeight();

            if (overviewGui != null)
            {
                UpdateScrollArea(overviewGui, GetListHeight(dialog));
            }

            return true;
        }

        private static string GetGroupingKey(GuiHandbookPage page, System.Func<GuiHandbookPage, string> selector)
        {
            if (page == null)
            {
                return string.Empty;
            }

            string key = selector?.Invoke(page);
            if (!string.IsNullOrWhiteSpace(key))
            {
                return key;
            }

            return GetNormalizedPageCode(page);
        }

        private static List<string> ExtractWordsForGrouping(string key, System.Func<string, List<string>> extractor)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return new List<string>();
            }

            List<string> words = extractor?.Invoke(key) ?? new List<string>();

            if (words.Count == 0)
            {
                return new List<string>();
            }

            List<string> filtered = new(words.Count);
            for (int i = 0; i < words.Count; i++)
            {
                string word = words[i];
                if (!string.IsNullOrWhiteSpace(word))
                {
                    filtered.Add(word.Trim());
                }
            }

            return filtered;
        }

        private static string GetDefaultGroupName(GuiHandbookPage selectedPage)
        {
            string title = GetLocalizedPageTitle(selectedPage);
            if (string.IsNullOrWhiteSpace(title))
            {
                return DefaultGroupName;
            }

            string trimmed = TrimCategoryNameToMaximum(title, out _);
            return string.IsNullOrWhiteSpace(trimmed) ? DefaultGroupName : trimmed;
        }

        private static void ShowGroupNamePrompt(PendingGroupCreation pending, string initialName)
        {
            if (pending == null)
            {
                return;
            }

            ICoreClientAPI api = capi;
            if (api == null)
            {
                return;
            }

            string sanitizedInitial = GetSanitizedInitialGroupName(initialName);
            string recentGroupName = GetSanitizedInitialGroupName(lastCreatedGroupName);
            if (!string.IsNullOrWhiteSpace(recentGroupName))
            {
                sanitizedInitial = recentGroupName;
            }

            if (string.IsNullOrWhiteSpace(sanitizedInitial))
            {
                sanitizedInitial = DefaultGroupName;
            }

            sanitizedInitial = TrimCategoryNameToMaximum(sanitizedInitial, out _);
            if (string.IsNullOrWhiteSpace(sanitizedInitial))
            {
                sanitizedInitial = DefaultGroupName;
            }

            var prompt = new CreateCategoryPromptDialog(
                api,
                result => FinalizePendingGroupCreation(pending, result.Name),
                GetCreateCategoryPromptTitle(),
                GetCreateCategoryPromptMessage(),
                GetCreateCategoryPromptPlaceholder(),
                GetCreateCategoryPromptOkText(),
                GetCreateCategoryPromptCancelText(),
                $"handbookcategories-groupprompt-{Guid.NewGuid():N}",
                sanitizedInitial);

            prompt.TryOpen();
        }

        private static string GetSanitizedInitialGroupName(string proposedName)
        {
            if (string.IsNullOrWhiteSpace(proposedName))
            {
                return null;
            }

            string trimmed = TrimCategoryNameToMaximum(proposedName, out _);
            return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
        }

        private static void FinalizePendingGroupCreation(PendingGroupCreation pending, string chosenName)
        {
            if (pending == null)
            {
                return;
            }

            pendingGroupCreations.Remove(pending.Dialog);

            List<GuiHandbookPage> members = pending.Members?.Where(page => page != null).ToList();
            if (members == null || members.Count == 0)
            {
                return;
            }

            string displayName = string.IsNullOrWhiteSpace(chosenName) ? DefaultGroupName : chosenName.Trim();
            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = DefaultGroupName;
            }

            lastCreatedGroupName = displayName;

            // Creating a group while looking inside another group used to nest the new group
            // inside that group (its displayCategoryCode became the group's hidden code), so it
            // showed up "inside the last group" and nowhere else. Treat it as splitting the group
            // instead: the new group goes into the same tab as the group being viewed.
            if (TryGetGroupByHiddenCode(pending.DisplayCategoryCode, out GroupHandbookPage sourceGroup)
                && TryGetGroupReturnCategory(pending.Dialog, pending.DisplayCategoryCode, out string parentCategory))
            {
                pending.SourceGroup = sourceGroup;
                pending.DisplayCategoryCode = parentCategory;
            }

            string normalizedName = NormalizeGroupName(displayName);
            if (string.IsNullOrEmpty(normalizedName))
            {
                normalizedName = NormalizeGroupName(DefaultGroupName);
            }

            if (TryMergeMembersWithExistingGroup(pending, members, normalizedName))
            {
                return;
            }

            int assignedId = nextGroupId++;
            string uniqueSuffix = $"{assignedId:D4}";
            string sanitized = Sanitize(displayName);
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "group";
            }
            string hiddenCategoryCode = $"{GroupCategoryCodePrefix}{sanitized}-{uniqueSuffix}";
            string pageCode = $"{GroupPageCodePrefix}{sanitized}-{uniqueSuffix}";

            var groupPage = new GroupHandbookPage(pageCode, hiddenCategoryCode, pending.DisplayCategoryCode, displayName, members);
            GuiHandbookPage referencePage = pending.SelectedPage ?? members.FirstOrDefault();
            if (referencePage != null)
            {
                groupPage.PageNumber = referencePage.PageNumber;
            }
            else
            {
                groupPage.PageNumber = pending.SelectedPage?.PageNumber ?? 0;
            }

            int sortHint = referencePage?.PageNumber ?? int.MaxValue;
            groupPage.SetSortOrderHint(sortHint);
            groupPage.AdoptAppearanceFrom(referencePage);

            RegisterGroupPage(groupPage);
            PersistGroupToConfig(groupPage, referencePage, assignedId);

            if (pending.SourceGroup != null)
            {
                FinishGroupSplit(pending, groupPage);
                return;
            }

            ReplaceMembersWithGroup(pending, groupPage);
        }

        /// <summary>
        /// Completes a group created from inside another group: moves the picked pages out of the
        /// group being viewed, returns to that group's tab and highlights the new group there.
        /// </summary>
        private static void FinishGroupSplit(PendingGroupCreation pending, GroupHandbookPage targetGroup)
        {
            GuiDialogHandbook dialog = pending?.Dialog;
            GroupHandbookPage sourceGroup = pending?.SourceGroup;
            if (dialog == null || sourceGroup == null || targetGroup == null)
            {
                return;
            }

            if (string.Equals(dialog.currentCatgoryCode, sourceGroup.HiddenCategoryCode, StringComparison.Ordinal)
                && !TryHandleGroupBackNavigation(dialog))
            {
                if (!string.IsNullOrEmpty(pending.DisplayCategoryCode))
                {
                    dialog.selectTab(pending.DisplayCategoryCode);
                }
                else
                {
                    dialog.currentCatgoryCode = null;
                    dialog.FilterItems();
                }
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            GuiElementFlatList searchList = overviewGui?.GetFlatList("stacklist");

            HashSet<GuiHandbookPage> sourceMembers = sourceGroup.Members.Where(page => page != null).ToHashSet();
            foreach (GuiHandbookPage member in (pending.Members ?? new List<GuiHandbookPage>()).Where(page => page != null).ToList())
            {
                if (sourceMembers.Contains(member))
                {
                    TryRemovePageFromGroup(dialog, overviewGui, searchList, sourceGroup, member);
                }
            }

            dialog.FilterItems();

            overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            searchList = overviewGui?.GetFlatList("stacklist");
            if (overviewGui != null && searchList != null)
            {
                CenterSearchListOnPage(overviewGui, searchList, targetGroup);
            }

            AddRowHighlight(targetGroup, CollapseHighlightColor, RowHighlightDurationMs);
            UpdateBackButtonState(dialog);
        }

        private static void ReplaceMembersWithGroup(PendingGroupCreation pending, GroupHandbookPage groupPage)
        {
            if (pending == null || groupPage == null)
            {
                return;
            }

            List<IFlatListItem> shownPages = pending.ShownPages;
            if (shownPages == null)
            {
                return;
            }

            foreach (GuiHandbookPage member in groupPage.Members)
            {
                if (member == null)
                {
                    continue;
                }

                shownPages.Remove(member);
            }

            int insertIndex = Math.Clamp(pending.InsertIndex, 0, shownPages.Count);
            int existingIndex = shownPages.IndexOf(groupPage);
            if (existingIndex >= 0)
            {
                shownPages.RemoveAt(existingIndex);
                if (existingIndex < insertIndex)
                {
                    insertIndex = Math.Max(0, insertIndex - 1);
                }
            }

            insertIndex = Math.Clamp(insertIndex, 0, shownPages.Count);
            shownPages.Insert(insertIndex, groupPage);

            if (pending.SearchList != null)
            {
                pending.SearchList.CalcTotalHeight();
            }

            if (pending.OverviewGui != null)
            {
                UpdateScrollArea(pending.OverviewGui, GetListHeight(pending.Dialog));
            }

            if (pending.OverviewGui != null && pending.SearchList != null)
            {
                CenterSearchListOnPage(pending.OverviewGui, pending.SearchList, groupPage);
            }

            AddRowHighlight(groupPage, CollapseHighlightColor, RowHighlightDurationMs);
        }

        private static bool TryMergeMembersWithExistingGroup(
            PendingGroupCreation pending,
            List<GuiHandbookPage> members,
            string normalizedName)
        {
            if (pending == null || members == null || members.Count == 0 || string.IsNullOrEmpty(normalizedName))
            {
                return false;
            }

            if (!TryFindExistingGroupForName(pending, normalizedName, out GroupHandbookPage existingGroup))
            {
                return false;
            }

            if (pending.SourceGroup != null && ReferenceEquals(existingGroup, pending.SourceGroup))
            {
                // The name matches the group being viewed, so the pages are already where
                // they were asked to go. Leave everything as it is.
                return true;
            }

            List<GuiHandbookPage> filteredMembers = members
                .Where(page => page != null)
                .ToList();

            if (filteredMembers.Count == 0)
            {
                return false;
            }

            HashSet<GuiHandbookPage> existingMembers = existingGroup.Members
                .Where(page => page != null)
                .ToHashSet();

            List<GuiHandbookPage> additions = filteredMembers
                .Where(page => !existingMembers.Contains(page))
                .ToList();

            bool addedMembers = additions.Count > 0 && existingGroup.AddMembers(additions);

            if (addedMembers)
            {
                foreach (GuiHandbookPage page in additions)
                {
                    RegisterMemberToGroup(page, existingGroup);
                }

                string hiddenCode = existingGroup.HiddenCategoryCode;
                if (!string.IsNullOrEmpty(hiddenCode))
                {
                    pagesByCategory[hiddenCode] = existingGroup.Members
                        .Where(page => page != null)
                        .ToList();
                }

                UpdateConfigEntryMembers(existingGroup);
            }

            if (pending.SourceGroup != null)
            {
                FinishGroupSplit(pending, existingGroup);
                return true;
            }

            ReplaceMembersWithGroup(pending, existingGroup);
            return true;
        }

        private static bool TryFindExistingGroupForName(
            PendingGroupCreation pending,
            string normalizedName,
            out GroupHandbookPage groupPage)
        {
            groupPage = null;

            if (pending == null || string.IsNullOrEmpty(normalizedName))
            {
                return false;
            }

            string displayCategory = pending.DisplayCategoryCode;
            string selectedCategory = pending.SelectedPage?.CategoryCode;

            List<string> searchCategories = BuildGroupSearchCategories(displayCategory, selectedCategory);

            foreach (string category in searchCategories)
            {
                if (!TryGetGroupPagesForCategory(category, out List<GroupHandbookPage> groups) || groups == null)
                {
                    continue;
                }

                foreach (GroupHandbookPage group in groups)
                {
                    if (group == null)
                    {
                        continue;
                    }

                    if (!MatchesPendingDisplayCategory(group, displayCategory, selectedCategory))
                    {
                        continue;
                    }

                    string existingNormalized = NormalizeGroupName(group.DisplayName);
                    if (string.Equals(existingNormalized, normalizedName, StringComparison.Ordinal))
                    {
                        groupPage = group;
                        return true;
                    }
                }
            }

            return false;
        }

        private static List<string> BuildGroupSearchCategories(string displayCategory, string selectedCategory)
        {
            var searchCategories = new List<string>();
            var seenCategories = new HashSet<string>();

            void AddCategory(string category)
            {
                if (seenCategories.Add(category))
                {
                    searchCategories.Add(category);
                }
            }

            if (string.IsNullOrEmpty(displayCategory))
            {
                if (!string.IsNullOrEmpty(selectedCategory))
                {
                    AddCategory(selectedCategory);
                }

                AddCategory(displayCategory);
            }
            else
            {
                AddCategory(displayCategory);

                if (!string.IsNullOrEmpty(selectedCategory))
                {
                    AddCategory(selectedCategory);
                }
            }

            AddCategory(null);

            return searchCategories;
        }

        private static bool MatchesPendingDisplayCategory(
            GroupHandbookPage groupPage,
            string pendingDisplayCategory,
            string selectedCategory)
        {
            if (groupPage == null)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(pendingDisplayCategory))
            {
                return string.Equals(groupPage.DisplayCategoryCode, pendingDisplayCategory, StringComparison.Ordinal);
            }

            if (!string.IsNullOrEmpty(selectedCategory))
            {
                if (groupPage.DisplayCategoryCode == null)
                {
                    return true;
                }

                return string.Equals(groupPage.DisplayCategoryCode, selectedCategory, StringComparison.Ordinal);
            }

            return groupPage.DisplayCategoryCode == null;
        }

        private static void RegisterGroupPage(GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return;
            }

            if (!activeGroupPages.Contains(groupPage))
            {
                activeGroupPages.Add(groupPage);
            }

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode))
            {
                groupByHiddenCategoryCode[hiddenCode] = groupPage;
                pagesByCategory[hiddenCode] = groupPage.Members.Where(page => page != null).ToList();
                displayNameByCategory[hiddenCode] = groupPage.DisplayName;
                translationKeyByCategory[hiddenCode] = null;
                tabBackgroundByCategory[hiddenCode] = HandbookCategoryColors.GetDefaultBackgroundColor();
            }

            foreach (GuiHandbookPage member in groupPage.Members)
            {
                RegisterMemberToGroup(member, groupPage);
            }

            AddGroupToDisplayCategory(groupPage.DisplayCategoryCode, groupPage);
        }

        private static void AddGroupToDisplayCategory(string categoryCode, GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return;
            }

            string key = GetGroupDisplayKey(categoryCode);
            if (!groupPagesByDisplayCategory.TryGetValue(key, out List<GroupHandbookPage> list) || list == null)
            {
                list = new List<GroupHandbookPage>();
                groupPagesByDisplayCategory[key] = list;
            }

            if (!list.Contains(groupPage))
            {
                list.Add(groupPage);
            }
        }

        private static void RemoveGroupFromDisplayCategory(string categoryCode, GroupHandbookPage groupPage)
        {
            string key = GetGroupDisplayKey(categoryCode);
            if (!groupPagesByDisplayCategory.TryGetValue(key, out List<GroupHandbookPage> list) || list == null)
            {
                return;
            }

            list.Remove(groupPage);

            if (list.Count == 0)
            {
                groupPagesByDisplayCategory.Remove(key);
            }
        }

        private static void RemoveNavigationStatesFor(GuiDialogHandbook dialog, string hiddenCategoryCode)
        {
            if (dialog == null || string.IsNullOrEmpty(hiddenCategoryCode))
            {
                return;
            }

            if (!navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack) || stack.Count == 0)
            {
                return;
            }

            Stack<NavigationEntry> retained = new();
            while (stack.Count > 0)
            {
                NavigationEntry entry = stack.Pop();
                if (entry == null)
                {
                    continue;
                }

                bool referencesRemovedGroup = !entry.IsDetail
                    && (string.Equals(entry.CategoryCode, hiddenCategoryCode, StringComparison.Ordinal)
                        || string.Equals(entry.EnteredGroupHiddenCode, hiddenCategoryCode, StringComparison.Ordinal));

                if (!referencesRemovedGroup)
                {
                    retained.Push(entry);
                }
            }

            while (retained.Count > 0)
            {
                stack.Push(retained.Pop());
            }

            if (stack.Count == 0)
            {
                navigationHistory.Remove(dialog);
            }
        }

        private static bool TryRemoveGroupPage(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GroupHandbookPage groupPage)
        {
            if (dialog == null || groupPage == null)
            {
                return false;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages || shownPages.Count == 0)
            {
                return false;
            }

            int index = shownPages.IndexOf(groupPage);
            if (index < 0)
            {
                return false;
            }

            shownPages.RemoveAt(index);

            List<GuiHandbookPage> members = groupPage.Members.Where(page => page != null).ToList();
            int insertIndex = index;
            foreach (GuiHandbookPage member in members)
            {
                shownPages.Insert(insertIndex++, member);
            }

            if (searchList != null)
            {
                searchList.CalcTotalHeight();
            }

            if (overviewGui != null)
            {
                UpdateScrollArea(overviewGui, GetListHeight(dialog));
            }

            if (overviewGui != null && searchList != null && members.Count > 0)
            {
                CenterSearchListOnPage(overviewGui, searchList, members[0]);
            }

            AddRowHighlights(members, RestoreHighlightColor, RowHighlightDurationMs);

            RemoveNavigationStatesFor(dialog, groupPage.HiddenCategoryCode);
            pendingGroupCreations.Remove(dialog);

            UnregisterGroupPage(groupPage);
            RemoveGroupFromConfig(groupPage);
            groupPage.DisposeTexture();

            return true;
        }

        private static void HandleEmptyGroupRemoval(
            GuiDialogHandbook dialog,
            GuiComposer overviewGui,
            GuiElementFlatList searchList,
            GroupHandbookPage groupPage,
            List<IFlatListItem> shownPages)
        {
            if (groupPage == null)
            {
                return;
            }

            if (shownPages != null)
            {
                RemovePageFromShownPages(shownPages, groupPage);
            }

            RemoveNavigationStatesFor(dialog, groupPage.HiddenCategoryCode);
            pendingGroupCreations.Remove(dialog);

            UnregisterGroupPage(groupPage);
            RemoveGroupFromConfig(groupPage);
            groupPage.DisposeTexture();

            searchList ??= overviewGui?.GetFlatList("stacklist");
            searchList?.CalcTotalHeight();

            if (overviewGui != null)
            {
                UpdateScrollArea(overviewGui, GetListHeight(dialog));
            }
        }

        private static void RemovePageFromShownPages(List<IFlatListItem> shownPages, GuiHandbookPage memberPage)
        {
            if (shownPages == null || shownPages.Count == 0 || memberPage == null)
            {
                return;
            }

            string memberCode = memberPage.PageCode;

            for (int i = shownPages.Count - 1; i >= 0; i--)
            {
                if (shownPages[i] is not GuiHandbookPage page)
                {
                    continue;
                }

                if (ReferenceEquals(page, memberPage))
                {
                    shownPages.RemoveAt(i);
                    return;
                }

                if (!string.IsNullOrEmpty(memberCode)
                    && !string.IsNullOrEmpty(page.PageCode)
                    && string.Equals(page.PageCode, memberCode, StringComparison.OrdinalIgnoreCase))
                {
                    shownPages.RemoveAt(i);
                    return;
                }
            }
        }

        private static void UnregisterGroupPage(GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return;
            }

            activeGroupPages.Remove(groupPage);
            pageSearchDataCache.TryRemove(groupPage, out _);

            foreach (GuiHandbookPage member in groupPage.Members)
            {
                UnregisterMemberFromGroup(member, groupPage);
            }

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode))
            {
                groupByHiddenCategoryCode.Remove(hiddenCode);
                pagesByCategory.Remove(hiddenCode);
                displayNameByCategory.Remove(hiddenCode);
                translationKeyByCategory.Remove(hiddenCode);
                tabBackgroundByCategory.Remove(hiddenCode);
            }

            RemoveGroupFromDisplayCategory(groupPage.DisplayCategoryCode, groupPage);
        }

        private static bool TryGetGroupPagesForCategory(string categoryCode, out List<GroupHandbookPage> groups)
        {
            string key = GetGroupDisplayKey(categoryCode);
            if (!groupPagesByDisplayCategory.TryGetValue(key, out List<GroupHandbookPage> existing) || existing == null)
            {
                groups = null;
                return false;
            }

            groups = existing.Where(group => group != null).ToList();
            return groups.Count > 0;
        }

        internal static bool TryGetGroupByHiddenCode(string hiddenCategoryCode, out GroupHandbookPage groupPage)
        {
            if (!string.IsNullOrEmpty(hiddenCategoryCode)
                && groupByHiddenCategoryCode.TryGetValue(hiddenCategoryCode, out GroupHandbookPage existing)
                && existing != null)
            {
                groupPage = existing;
                return true;
            }

            groupPage = null;
            return false;
        }

        internal static bool TryGetActiveGroupContext(
            GuiDialogHandbook dialog,
            string hiddenCategoryCode,
            out GroupHandbookPage groupPage,
            out string displayCategoryCode)
        {
            groupPage = null;
            displayCategoryCode = null;

            if (string.IsNullOrEmpty(hiddenCategoryCode))
            {
                return false;
            }

            string contextCategory = GetActiveGroupDisplayCategory(dialog, hiddenCategoryCode);
            if (!string.IsNullOrEmpty(contextCategory)
                && TryFindGroupForDisplayCategory(contextCategory, hiddenCategoryCode, out GroupHandbookPage contextualGroup))
            {
                groupPage = contextualGroup;
                displayCategoryCode = contextCategory;
                return true;
            }

            if (TryGetGroupByHiddenCode(hiddenCategoryCode, out GroupHandbookPage existingGroup))
            {
                groupPage = existingGroup;
                displayCategoryCode = existingGroup?.DisplayCategoryCode;
                return true;
            }

            return false;
        }

        private static bool TryFindGroupForDisplayCategory(
            string displayCategoryCode,
            string hiddenCategoryCode,
            out GroupHandbookPage groupPage)
        {
            groupPage = null;

            string key = GetGroupDisplayKey(displayCategoryCode);
            if (!groupPagesByDisplayCategory.TryGetValue(key, out List<GroupHandbookPage> groups) || groups == null)
            {
                return false;
            }

            foreach (GroupHandbookPage candidate in groups)
            {
                if (candidate == null)
                {
                    continue;
                }

                if (string.Equals(candidate.HiddenCategoryCode, hiddenCategoryCode, StringComparison.Ordinal))
                {
                    groupPage = candidate;
                    return true;
                }
            }

            return false;
        }

        private static string GetActiveGroupDisplayCategory(GuiDialogHandbook dialog, string hiddenCategoryCode)
        {
            if (dialog == null || string.IsNullOrEmpty(hiddenCategoryCode))
            {
                return null;
            }

            if (!navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack) || stack == null || stack.Count == 0)
            {
                return null;
            }

            foreach (NavigationEntry entry in stack)
            {
                if (entry == null || entry.IsDetail)
                {
                    continue;
                }

                if (string.Equals(entry.EnteredGroupHiddenCode, hiddenCategoryCode, StringComparison.Ordinal))
                {
                    return entry.CategoryCode;
                }
            }

            return null;
        }

        private static string GetGroupDisplayKey(string categoryCode)
        {
            return categoryCode ?? EverythingCategoryKey;
        }

        /// <summary>
        /// Frees what a group page holds outside the managed heap. The texture is recreated on
        /// demand, so this is safe even if the page is drawn once more before the list refreshes.
        /// </summary>
        private static void RetireGroupPages(IEnumerable<GroupHandbookPage> groups)
        {
            if (groups == null)
            {
                return;
            }

            foreach (GroupHandbookPage group in groups)
            {
                if (group == null)
                {
                    continue;
                }

                group.DisposeTexture();
                pageSearchDataCache.TryRemove(group, out _);
            }
        }

        private static void RestoreGroupCategories()
        {
            if (activeGroupPages.Count == 0)
            {
                return;
            }

            foreach (GroupHandbookPage group in activeGroupPages)
            {
                if (group == null)
                {
                    continue;
                }

                string hiddenCode = group.HiddenCategoryCode;
                if (string.IsNullOrEmpty(hiddenCode))
                {
                    continue;
                }

                List<GuiHandbookPage> members = group.Members.Where(page => page != null).ToList();
                pagesByCategory[hiddenCode] = members;
                displayNameByCategory[hiddenCode] = group.DisplayName;
                translationKeyByCategory[hiddenCode] = null;
                tabBackgroundByCategory[hiddenCode] = HandbookCategoryColors.GetDefaultBackgroundColor();

                foreach (GuiHandbookPage member in members)
                {
                    RegisterMemberToGroup(member, group);
                }

                groupByHiddenCategoryCode[hiddenCode] = group;

                AddGroupToDisplayCategory(group.DisplayCategoryCode, group);
            }
        }

        private static void ClearGroupData()
        {
            RetireGroupPages(activeGroupPages);
            groupItemResolutionByHiddenCode.Clear();
            activeGroupPages.Clear();
            groupsByMemberPage.Clear();
            groupByHiddenCategoryCode.Clear();
            groupPagesByDisplayCategory.Clear();
            pendingGroupCreations.Clear();
            navigationHistory.Clear();
            ResetNextGroupIdFromConfig();
        }

        private static void CenterSearchListOnPage(GuiComposer overviewGui, GuiElementFlatList searchList, GuiHandbookPage selectedPage)
        {
            if (overviewGui == null || searchList == null || selectedPage == null)
            {
                return;
            }

            GuiElementScrollbar scrollbar = overviewGui.GetScrollbar("scrollbar");
            if (scrollbar == null)
            {
                return;
            }

            List<IFlatListItem> elements = searchList.Elements;
            if (elements == null || elements.Count == 0)
            {
                return;
            }

            ElementBounds listBounds = searchList.Bounds;
            if (listBounds != null && listBounds.RequiresRecalculation)
            {
                listBounds.CalcWorldBounds();
            }

            ElementBounds insideBounds = searchList.insideBounds;
            if (insideBounds != null && insideBounds.RequiresRecalculation)
            {
                insideBounds.CalcWorldBounds();
            }

            double visibleHeight = listBounds?.InnerHeight ?? 0.0;
            double totalHeight = insideBounds?.fixedHeight ?? 0.0;
            double maxScroll = Math.Max(0.0, totalHeight - visibleHeight);

            double rowHeight = searchList.unscaledCellHeight + searchList.unscaledCellSpacing;
            if (rowHeight <= 0.0 || visibleHeight <= 0.0)
            {
                return;
            }

            double accumulatedHeight = 0.0;

            foreach (IFlatListItem element in elements)
            {
                if (!element.Visible)
                {
                    continue;
                }

                double rowCenter = accumulatedHeight + (rowHeight * 0.5);

                if (ReferenceEquals(element, selectedPage))
                {
                    double target = rowCenter - (visibleHeight * 0.5);
                    float clamped = (float)Math.Clamp(target, 0.0, maxScroll);
                    scrollbar.CurrentYPosition = clamped;
                    scrollbar.TriggerChanged();
                    return;
                }

                accumulatedHeight += rowHeight;
            }
        }

        private static void AddRowHighlight(GuiHandbookPage page, int color, long durationMs)
        {
            if (page == null || durationMs <= 0)
            {
                return;
            }

            long now = GetCurrentMilliseconds();
            rowHighlights[page] = new RowHighlight(color, now + durationMs);
        }

        private static void AddRowHighlights(IEnumerable<GuiHandbookPage> pages, int color, long durationMs)
        {
            if (pages == null)
            {
                return;
            }

            foreach (GuiHandbookPage page in pages)
            {
                AddRowHighlight(page, color, durationMs);
            }
        }

        internal static void RenderFlatListHighlights(GuiElementFlatList list, ICoreClientAPI api)
        {
            if (list == null || api == null || rowHighlights.Count == 0)
            {
                return;
            }

            ElementBounds bounds = list.Bounds;
            ElementBounds insideBounds = list.insideBounds;
            List<IFlatListItem> elements = list.Elements;

            if (bounds == null || insideBounds == null || elements == null || elements.Count == 0)
            {
                return;
            }

            double width = bounds.InnerWidth;
            if (width <= 0.0)
            {
                return;
            }

            double baseX = bounds.absX;
            double baseY = bounds.absY;
            double rowOffset = insideBounds.absY;
            double rowPadding = GuiElement.scaled(list.unscalledYPad);
            double rowHeight = GuiElement.scaled(list.unscaledCellHeight);
            double rowStep = GuiElement.scaled(list.unscaledCellHeight + list.unscaledCellSpacing);

            long now = GetCurrentMilliseconds();

            foreach (IFlatListItem element in elements)
            {
                if (!element.Visible)
                {
                    continue;
                }

                if (element is GuiHandbookPage page && TryGetHighlightColor(page, now, out int color))
                {
                    float rowCenter = (float)(5.0 + baseY + rowOffset);
                    float top = rowCenter - (float)rowPadding;
                    api.Render.RenderRectangle((float)baseX, top, 500f, (float)width, (float)rowHeight, color);
                }

                rowOffset += rowStep;
            }

            RemoveExpiredHighlights(now);
        }

        private static long GetCurrentMilliseconds()
        {
            return capi?.ElapsedMilliseconds ?? Environment.TickCount64;
        }

        private static bool TryGetHighlightColor(GuiHandbookPage page, long currentTime, out int color)
        {
            color = 0;

            if (page == null)
            {
                return false;
            }

            if (!rowHighlights.TryGetValue(page, out RowHighlight highlight) || highlight == null)
            {
                return false;
            }

            if (highlight.ExpiresAtMs <= currentTime)
            {
                rowHighlights.Remove(page);
                return false;
            }

            color = highlight.Color;
            return true;
        }

        private static void RemoveExpiredHighlights(long currentTime)
        {
            if (rowHighlights.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<GuiHandbookPage, RowHighlight> entry in rowHighlights.ToList())
            {
                RowHighlight highlight = entry.Value;
                if (highlight == null || highlight.ExpiresAtMs <= currentTime)
                {
                    rowHighlights.Remove(entry.Key);
                }
            }
        }

        private static string NormalizeGroupName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            return name.Trim().ToLowerInvariant();
        }
    }
}
