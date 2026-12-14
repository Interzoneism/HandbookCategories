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
        private static void PruneGroupNavigationHistory()
        {
            if (groupNavigationHistory.Count == 0)
            {
                return;
            }

            foreach (GuiDialogHandbook dialog in groupNavigationHistory.Keys.ToList())
            {
                if (!groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack) || stack == null)
                {
                    groupNavigationHistory.Remove(dialog);
                    continue;
                }

                List<GroupNavigationState> kept = stack
                    .Where(state => state != null
                        && !string.IsNullOrEmpty(state.HiddenCategoryCode)
                        && groupByHiddenCategoryCode.ContainsKey(state.HiddenCategoryCode))
                    .ToList();

                if (kept.Count == stack.Count)
                {
                    continue;
                }

                if (kept.Count == 0)
                {
                    groupNavigationHistory.Remove(dialog);
                    continue;
                }

                stack.Clear();
                for (int i = kept.Count - 1; i >= 0; i--)
                {
                    stack.Push(kept[i]);
                }
            }
        }

        private static void PushGroupNavigation(GuiDialogHandbook dialog, string hiddenCategoryCode, string previousCategoryCode, float scrollPosition)
        {
            if (dialog == null || string.IsNullOrEmpty(hiddenCategoryCode))
            {
                return;
            }

            if (!groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack))
            {
                stack = new Stack<GroupNavigationState>();
                groupNavigationHistory[dialog] = stack;
            }

            stack.Push(new GroupNavigationState(previousCategoryCode, hiddenCategoryCode, scrollPosition));
        }

        internal static void SynchronizeActiveGroupWithCurrentCategory(GuiDialogHandbook dialog)
        {
            // Group navigation is keyed directly from currentCatgoryCode and browse history.
            // Keep this hook for the FilterItems patch and for compatibility with older
            // builds that tracked a second per-dialog copy of the active group code.
            if (dialog == null)
            {
                return;
            }
        }

        private static bool TryGetActiveGroupNavigationState(GuiDialogHandbook dialog, out GroupNavigationState state)
        {
            state = null;

            if (dialog == null)
            {
                return false;
            }

            EnsureNavigationStateForCurrentGroup(dialog);

            if (!groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack) || stack == null || stack.Count == 0)
            {
                return false;
            }

            if (!TryGetActiveGroupHiddenCategoryCode(dialog, stack, out string hiddenCategoryCode))
            {
                return false;
            }

            foreach (GroupNavigationState candidate in stack)
            {
                if (candidate != null && string.Equals(candidate.HiddenCategoryCode, hiddenCategoryCode, StringComparison.Ordinal))
                {
                    state = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// When the dialog is showing a group's contents but no navigation state exists for it
        /// (for example the history was lost, or the group was entered some other way), record
        /// one that returns to the group's own category so Back always has somewhere to go.
        /// </summary>
        private static void EnsureNavigationStateForCurrentGroup(GuiDialogHandbook dialog)
        {
            string currentCode = dialog?.currentCatgoryCode;
            if (string.IsNullOrEmpty(currentCode)
                || !groupByHiddenCategoryCode.TryGetValue(currentCode, out GroupHandbookPage groupPage)
                || groupPage == null)
            {
                return;
            }

            if (groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack)
                && stack != null
                && stack.Any(state => state != null && string.Equals(state.HiddenCategoryCode, currentCode, StringComparison.Ordinal)))
            {
                return;
            }

            string returnCategory;
            float scrollPosition = 0f;
            if (persistentGroupReturnByCode.TryGetValue("grpback_" + currentCode, out (string ReturnCategory, float ScrollPosition) persistentReturn))
            {
                returnCategory = persistentReturn.ReturnCategory;
                scrollPosition = persistentReturn.ScrollPosition;
            }
            else
            {
                returnCategory = ResolveGroupDisplayCategoryCode(groupPage);
            }

            if (string.Equals(returnCategory, currentCode, StringComparison.Ordinal))
            {
                returnCategory = null;
            }

            PushGroupNavigation(dialog, currentCode, returnCategory, scrollPosition);
        }

        /// <summary>
        /// Returns the category a group's Back button leads to, or null when the code is not a group.
        /// </summary>
        internal static bool TryGetGroupReturnCategory(GuiDialogHandbook dialog, string hiddenCategoryCode, out string returnCategory)
        {
            returnCategory = null;
            if (string.IsNullOrEmpty(hiddenCategoryCode)
                || !groupByHiddenCategoryCode.TryGetValue(hiddenCategoryCode, out GroupHandbookPage groupPage)
                || groupPage == null)
            {
                return false;
            }

            if (persistentGroupReturnByCode.TryGetValue("grpback_" + hiddenCategoryCode, out (string ReturnCategory, float ScrollPosition) persistentReturn))
            {
                returnCategory = persistentReturn.ReturnCategory;
            }
            else
            {
                returnCategory = GetActiveGroupDisplayCategory(dialog, hiddenCategoryCode) ?? ResolveGroupDisplayCategoryCode(groupPage);
            }

            // Follow nested (legacy) groups up to a real tab.
            int guard = 0;
            while (!string.IsNullOrEmpty(returnCategory)
                && groupByHiddenCategoryCode.TryGetValue(returnCategory, out GroupHandbookPage parent)
                && parent != null
                && guard++ < 8)
            {
                returnCategory = ResolveGroupDisplayCategoryCode(parent);
            }

            return true;
        }

        internal static bool IsGroupHiddenCategory(string categoryCode)
        {
            return !string.IsNullOrEmpty(categoryCode) && groupByHiddenCategoryCode.ContainsKey(categoryCode);
        }

        internal static void RestoreGroupView(GuiDialogHandbook dialog, string hiddenCategoryCode)
        {
            if (dialog == null || !IsGroupHiddenCategory(hiddenCategoryCode))
            {
                return;
            }

            if (string.Equals(dialog.currentCatgoryCode, hiddenCategoryCode, StringComparison.Ordinal))
            {
                return;
            }

            if (TryGetGroupReturnCategory(dialog, hiddenCategoryCode, out string returnCategory) && !string.IsNullOrEmpty(returnCategory))
            {
                EnsureActiveTabMatchesCategory(dialog, returnCategory);
            }

            dialog.currentCatgoryCode = hiddenCategoryCode;
            dialog.FilterItems();
            UpdateBackButtonState(dialog);
        }

        private static bool HasBrowseHistory(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            if (BrowseHistoryField.GetValue(dialog) is ICollection history)
            {
                return history.Count > 0;
            }

            return false;
        }

        internal static bool ShouldEnableBackButton(GuiDialogHandbook dialog, bool baseEnabled)
        {
            if (dialog == null)
            {
                return baseEnabled;
            }

            return baseEnabled || TryGetActiveGroupNavigationState(dialog, out _);
        }

        internal static void UpdateBackButtonState(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            GuiElementTextButton backButton = overviewGui?.GetButton("backButton");
            if (backButton == null)
            {
                return;
            }

            bool hasHistory = HasBrowseHistory(dialog);
            bool isViewingGroupPage = TryGetActiveGroupNavigationState(dialog, out _);
            bool shouldEnable = hasHistory || isViewingGroupPage;
            if (backButton.Enabled != shouldEnable)
            {
                backButton.Enabled = shouldEnable;
            }

            backButton.SetActive(false);
        }

        internal static bool TryHandleGroupPageMouseDown(GuiDialogHandbook dialog, GuiHandbookPage selectedPage)
        {
            if (dialog == null || selectedPage is not GroupHandbookPage groupPage)
            {
                return false;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages)
            {
                return false;
            }

            if (!shownPages.Contains(groupPage))
            {
                return false;
            }

            return TryActivateGroupPage(dialog, groupPage);
        }

        internal static bool TryHandleGroupPageClick(GuiDialogHandbook dialog, int index)
        {
            if (dialog == null)
            {
                return false;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages)
            {
                return false;
            }

            if (index < 0 || index >= shownPages.Count)
            {
                return false;
            }

            if (shownPages[index] is not GroupHandbookPage groupPage)
            {
                return false;
            }

            return TryActivateGroupPage(dialog, groupPage);
        }

        private static bool TryActivateGroupPage(GuiDialogHandbook dialog, GroupHandbookPage groupPage)
        {
            if (dialog == null || groupPage == null)
            {
                return false;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            GuiElementScrollbar scrollbar = overviewGui?.GetScrollbar("scrollbar");
            float scrollPosition = scrollbar?.CurrentYPosition ?? 0f;

            string previousCategory = DetermineGroupReturnCategory(groupPage, dialog.currentCatgoryCode);

            PushGroupNavigation(dialog, groupPage.HiddenCategoryCode, previousCategory, scrollPosition);
            persistentGroupReturnByCode["grpback_" + groupPage.HiddenCategoryCode] = (previousCategory, scrollPosition);

            dialog.currentCatgoryCode = groupPage.HiddenCategoryCode;
            dialog.FilterItems();

            RestoreOverviewScroll(dialog, 0f);

            UpdateBackButtonState(dialog);

            return true;
        }

        private static string DetermineGroupReturnCategory(GroupHandbookPage groupPage, string fallbackCategoryCode)
        {
            string displayCategory = ResolveGroupDisplayCategoryCode(groupPage);

            if (!string.IsNullOrEmpty(displayCategory))
            {
                return displayCategory;
            }

            return fallbackCategoryCode;
        }

        private static string ResolveGroupDisplayCategoryCode(GroupHandbookPage groupPage)
        {
            if (groupPage == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(groupPage.DisplayCategoryCode))
            {
                return groupPage.DisplayCategoryCode;
            }

            string hiddenCode = groupPage.HiddenCategoryCode;
            if (!string.IsNullOrEmpty(hiddenCode)
                && groupByHiddenCategoryCode.TryGetValue(hiddenCode, out GroupHandbookPage registered)
                && registered != null
                && !string.IsNullOrEmpty(registered.DisplayCategoryCode))
            {
                return registered.DisplayCategoryCode;
            }

            foreach (KeyValuePair<string, List<GroupHandbookPage>> entry in groupPagesByDisplayCategory)
            {
                List<GroupHandbookPage> groups = entry.Value;
                if (groups == null)
                {
                    continue;
                }

                foreach (GroupHandbookPage candidate in groups)
                {
                    if (!ReferenceEquals(candidate, groupPage))
                    {
                        continue;
                    }

                    string categoryCode = ResolveDisplayCategoryFromKey(entry.Key);
                    if (!string.IsNullOrEmpty(categoryCode))
                    {
                        return categoryCode;
                    }
                }
            }

            return null;
        }

        private static string ResolveDisplayCategoryFromKey(string key)
        {
            if (string.IsNullOrEmpty(key) || string.Equals(key, EverythingCategoryKey, StringComparison.Ordinal))
            {
                return null;
            }

            return key;
        }

        internal static bool ShouldLetVanillaHandleBack(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history && history.Count > 0)
                {
                    BrowseHistoryElement top = history.Peek();
                    if (top?.Page == null)
                    {
                        return false;
                    }

                    if (!(top.Page is GroupHandbookPage))
                    {
                        if (history.Count == 1 && TryGetActiveGroupNavigationState(dialog, out _))
                        {
                            return false;
                        }

                        return true;
                    }
                    else
                    {
                        GroupHandbookPage groupPage = (GroupHandbookPage)top.Page;
                        string hiddenCategoryCode = groupPage.HiddenCategoryCode;

                        if (!groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack)
                            || stack == null
                            || stack.Count == 0
                            || string.IsNullOrEmpty(hiddenCategoryCode)
                            || !stack.Any(state => state != null && string.Equals(state.HiddenCategoryCode, hiddenCategoryCode, StringComparison.Ordinal)))
                        {
                            return true;
                        }

                        return false;
                    }
                }
            }
            catch
            {
                // Ignore reflection failures.
            }

            return false;
        }

        internal static bool TryHandleGroupBackNavigation(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return false;
            }

            if (!groupNavigationHistory.TryGetValue(dialog, out Stack<GroupNavigationState> stack) || stack.Count == 0)
            {
                return false;
            }

            Stack<GroupNavigationState> retained = new();
            GroupNavigationState target = null;

            if (!TryGetActiveGroupHiddenCategoryCode(dialog, stack, out string hiddenCategoryCode))
            {
                return false;
            }

            while (stack.Count > 0)
            {
                GroupNavigationState state = stack.Pop();
                if (target == null && string.Equals(hiddenCategoryCode, state.HiddenCategoryCode, StringComparison.Ordinal))
                {
                    target = state;
                    break;
                }

                retained.Push(state);
            }

            while (retained.Count > 0)
            {
                stack.Push(retained.Pop());
            }

            if (stack.Count == 0)
            {
                groupNavigationHistory.Remove(dialog);
            }

            if (target == null)
            {
                return false;
            }

            ClearBrowseHistory(dialog);

            string persistentKey = "grpback_" + hiddenCategoryCode;
            string previousCategory;
            float scrollToRestore;
            if (persistentGroupReturnByCode.TryGetValue(persistentKey, out (string ReturnCategory, float ScrollPosition) persistentReturn))
            {
                previousCategory = persistentReturn.ReturnCategory;
                scrollToRestore = persistentReturn.ScrollPosition;
            }
            else
            {
                previousCategory = target.PreviousCategoryCode;
                scrollToRestore = target.ScrollPosition;
            }

            if (IsGroupHiddenCategory(previousCategory))
            {
                // Going back from a group inside a group (e.g. Grouped Recipes > Tools >
                // Grindstones). Rebuild the overview first: that resets currentCatgoryCode to a
                // real tab, which used to throw away the parent group so its contents showed
                // under the wrong tab and the next Back did nothing. Then re-enter the parent.
                dialog.ReloadPage();
                dialog.currentCatgoryCode = previousCategory;
                dialog.FilterItems();
                RestoreOverviewScroll(dialog, scrollToRestore);

                if (TryGetGroupReturnCategory(dialog, previousCategory, out string parentTab) && !string.IsNullOrEmpty(parentTab))
                {
                    EnsureActiveTabMatchesCategory(dialog, parentTab);
                }

                UpdateBackButtonState(dialog);
                return true;
            }

            if (!string.IsNullOrEmpty(previousCategory))
            {
                dialog.selectTab(previousCategory);
            }
            else
            {
                dialog.currentCatgoryCode = previousCategory;
                dialog.FilterItems();
            }

            dialog.ReloadPage();
            RestoreOverviewScroll(dialog, scrollToRestore);

            if (!string.IsNullOrEmpty(previousCategory))
            {
                EnsureActiveTabMatchesCategory(dialog, previousCategory);
            }

            UpdateBackButtonState(dialog);

            return true;
        }

        internal static bool TryHandleGroupMemberDetailBack(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            if (!TryGetActiveGroupNavigationState(dialog, out GroupNavigationState activeState))
            {
                return false;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history && history.Count == 1)
                {
                    BrowseHistoryElement top = history.Peek();
                    if (top?.Page != null && !(top.Page is GroupHandbookPage))
                    {
                        string hiddenCode = activeState?.HiddenCategoryCode;
                        ClearBrowseHistory(dialog);
                        dialog.ReloadPage();
                        if (!string.IsNullOrEmpty(hiddenCode))
                        {
                            dialog.currentCatgoryCode = hiddenCode;
                        }
                        UpdateBackButtonState(dialog);
                        return true;
                    }
                }
            }
            catch
            {
                // Ignore reflection failures.
            }

            return false;
        }

        private static bool TryGetActiveGroupHiddenCategoryCode(
            GuiDialogHandbook dialog,
            Stack<GroupNavigationState> stack,
            out string hiddenCategoryCode)
        {
            hiddenCategoryCode = null;

            if (dialog == null || stack == null || stack.Count == 0)
            {
                return false;
            }

            string currentCode = dialog.currentCatgoryCode;
            if (!string.IsNullOrEmpty(currentCode)
                && stack.Any(state => state != null
                    && string.Equals(state.HiddenCategoryCode, currentCode, StringComparison.Ordinal)))
            {
                hiddenCategoryCode = currentCode;
                return true;
            }

            if (TryGetGroupHiddenCategoryFromBrowseHistory(dialog, out string historyHiddenCode)
                && stack.Any(state => state != null
                    && string.Equals(state.HiddenCategoryCode, historyHiddenCode, StringComparison.Ordinal)))
            {
                hiddenCategoryCode = historyHiddenCode;
                return true;
            }

            return false;
        }

        private static bool TryGetGroupHiddenCategoryFromBrowseHistory(
            GuiDialogHandbook dialog,
            out string hiddenCategoryCode)
        {
            hiddenCategoryCode = null;

            if (dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history && history.Count > 0)
                {
                    BrowseHistoryElement top = history.Peek();
                    if (top?.Page is GroupHandbookPage groupPage)
                    {
                        hiddenCategoryCode = groupPage.HiddenCategoryCode;
                        return !string.IsNullOrEmpty(hiddenCategoryCode);
                    }
                }
            }
            catch
            {
                // Ignore reflection failures and fall back to the default behaviour.
            }

            return false;
        }

        private static void ClearBrowseHistory(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history)
                {
                    history.Clear();
                }
            }
            catch
            {
                // Ignore reflection failures.
            }
        }

        private static void RestoreDialogSearchText(GuiDialogHandbook dialog, string searchText)
        {
            if (dialog == null)
            {
                return;
            }

            CurrentSearchTextField?.SetValue(dialog, searchText);

            try
            {
                if (OverviewGuiField?.GetValue(dialog) is GuiComposer overview)
                {
                    overview.GetTextInput("searchField")?.SetValue(searchText ?? string.Empty);
                }
            }
            catch
            {
                // The private search state is still restored if the input is unavailable.
            }
        }

        private static void RestoreOverviewScroll(GuiDialogHandbook dialog, float scrollPosition)
        {
            if (dialog == null)
            {
                return;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            if (overviewGui == null)
            {
                return;
            }

            UpdateScrollArea(overviewGui, GetListHeight(dialog));

            GuiElementFlatList list = overviewGui.GetFlatList("stacklist");
            GuiElementScrollbar scrollbar = overviewGui.GetScrollbar("scrollbar");
            if (list == null || scrollbar == null)
            {
                return;
            }

            ElementBounds listBounds = list.Bounds;
            if (listBounds != null && listBounds.RequiresRecalculation)
            {
                listBounds.CalcWorldBounds();
            }

            ElementBounds insideBounds = list.insideBounds;
            if (insideBounds != null && insideBounds.RequiresRecalculation)
            {
                insideBounds.CalcWorldBounds();
            }

            double visibleHeight = listBounds?.InnerHeight ?? 0.0;
            double totalHeight = insideBounds?.fixedHeight ?? 0.0;
            float clamped = float.IsNaN(scrollPosition)
                ? 0f
                : Math.Clamp(scrollPosition, 0f, (float)Math.Max(0.0, totalHeight - visibleHeight));

            scrollbar.CurrentYPosition = clamped;
            scrollbar.TriggerChanged();
        }

        private static void EnsureActiveTabMatchesCategory(GuiDialogHandbook dialog, string categoryCode)
        {
            if (dialog == null || string.IsNullOrEmpty(categoryCode))
            {
                return;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            if (overviewGui?.GetVerticalTab("verticalTabs") is not GuiElementVerticalTabs tabsElement)
            {
                return;
            }

            if (VerticalTabsField?.GetValue(tabsElement) is not GuiTab[] tabs || tabs.Length == 0)
            {
                return;
            }

            for (int i = 0; i < tabs.Length; i++)
            {
                if (tabs[i] is HandbookTab tab && string.Equals(tab.CategoryCode, categoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    tabsElement.SetValue(i, triggerHandler: false);
                    return;
                }
            }
        }
    }
}
