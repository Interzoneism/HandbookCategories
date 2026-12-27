using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    internal static partial class HandbookCategoryManager
    {
        private static readonly MethodInfo InitDetailGuiMethod = AccessTools.Method(typeof(GuiDialogHandbook), "initDetailGui");
        private static readonly FieldInfo DetailViewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "detailViewGui");
        private static readonly FieldInfo PageNumberByPageCodeField = AccessTools.Field(typeof(GuiDialogHandbook), "pageNumberByPageCode");
        private static readonly FieldInfo AllHandbookPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "allHandbookPages");
        private static readonly FieldInfo DialogCapiField = AccessTools.Field(typeof(GuiDialog), "capi");

        private static bool HasLiveGui(GuiDialogHandbook dialog)
        {
            return dialog != null
                && DialogCapiField?.GetValue(dialog) != null
                && OverviewGuiField?.GetValue(dialog) is GuiComposer;
        }

        private static void PruneGroupNavigationHistory()
        {
            if (navigationHistory.Count == 0)
            {
                return;
            }

            foreach (GuiDialogHandbook dialog in navigationHistory.Keys.ToList())
            {
                if (!navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack) || stack == null)
                {
                    navigationHistory.Remove(dialog);
                    continue;
                }

                List<NavigationEntry> kept = stack
                    .Where(entry => entry != null
                        && (entry.IsDetail
                            || string.IsNullOrEmpty(entry.CategoryCode)
                            || !entry.CategoryCode.StartsWith(GroupCategoryCodePrefix, StringComparison.Ordinal)
                            || groupByHiddenCategoryCode.ContainsKey(entry.CategoryCode)))
                    .ToList();

                if (kept.Count == stack.Count)
                {
                    continue;
                }

                if (kept.Count == 0)
                {
                    navigationHistory.Remove(dialog);
                    continue;
                }

                stack.Clear();
                for (int i = kept.Count - 1; i >= 0; i--)
                {
                    stack.Push(kept[i]);
                }
            }
        }

        private static void PushNavigationEntry(GuiDialogHandbook dialog, NavigationEntry entry)
        {
            if (dialog == null || entry == null)
            {
                return;
            }

            if (!navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack))
            {
                stack = new Stack<NavigationEntry>();
                navigationHistory[dialog] = stack;
            }

            stack.Push(entry);
        }

        internal static void ClearNavigationHistory(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return;
            }

            navigationHistory.Remove(dialog);
            UpdateBackButtonState(dialog);
        }

        internal static bool HasNavigationHistory(GuiDialogHandbook dialog)
        {
            return dialog != null
                && navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack)
                && stack != null
                && stack.Count > 0;
        }

        internal static void SynchronizeActiveGroupWithCurrentCategory(GuiDialogHandbook dialog)
        {
            // Group navigation is keyed directly from currentCatgoryCode and navigationHistory.
            // Keep this hook for the FilterItems patch and compatibility.
            if (dialog == null)
            {
                return;
            }
        }

        /// <summary>
        /// Returns the real tab category a group leads back to, or false when the code is not a group.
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

            returnCategory = GetActiveGroupDisplayCategory(dialog, hiddenCategoryCode)
                ?? ResolveGroupDisplayCategoryCode(groupPage);

            // Follow nested groups up to a real tab.
            int guard = 0;
            while (!string.IsNullOrEmpty(returnCategory)
                && groupByHiddenCategoryCode.TryGetValue(returnCategory, out GroupHandbookPage parent)
                && parent != null
                && guard++ < 8)
            {
                string next = GetActiveGroupDisplayCategory(dialog, returnCategory)
                    ?? ResolveGroupDisplayCategoryCode(parent);
                if (string.Equals(next, returnCategory, StringComparison.Ordinal))
                {
                    break;
                }

                returnCategory = next;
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

            if (TryGetGroupReturnCategory(dialog, hiddenCategoryCode, out string returnCategory))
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

        private static bool TryGetCurrentDetailEntry(GuiDialogHandbook dialog, out BrowseHistoryElement detailElement)
        {
            detailElement = null;
            if (dialog == null || BrowseHistoryField == null)
            {
                return false;
            }

            if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history
                && history.Count > 0)
            {
                BrowseHistoryElement top = history.Peek();
                if (top?.Page != null)
                {
                    detailElement = top;
                    return true;
                }
            }

            return false;
        }

        internal static bool ShouldEnableBackButton(GuiDialogHandbook dialog, bool baseEnabled)
        {
            if (dialog == null)
            {
                return baseEnabled;
            }

            return baseEnabled
                || HasNavigationHistory(dialog)
                || IsGroupHiddenCategory(dialog.currentCatgoryCode);
        }

        internal static void UpdateBackButtonState(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            GuiElementTextButton backButton = overviewGui.FindElement<GuiElementTextButton>("backButton");
            if (backButton == null)
            {
                return;
            }

            bool shouldEnable = ShouldEnableBackButton(dialog, HasBrowseHistory(dialog));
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

            NavigationEntry snapshot = CaptureCurrentOverviewSnapshot(dialog, enteredGroupHiddenCode: groupPage.HiddenCategoryCode);
            PushNavigationEntry(dialog, snapshot);

            dialog.currentCatgoryCode = groupPage.HiddenCategoryCode;
            if (HasLiveGui(dialog))
            {
                dialog.FilterItems();
                RestoreOverviewScroll(dialog, 0f);
            }
            UpdateBackButtonState(dialog);

            return true;
        }

        internal static void RecordBeforeListItemOpen(GuiDialogHandbook dialog, int index)
        {
            if (dialog == null)
            {
                return;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages
                || index < 0
                || index >= shownPages.Count)
            {
                return;
            }

            if (shownPages[index] is not GuiHandbookPage || shownPages[index] is GroupHandbookPage)
            {
                return;
            }

            PushNavigationEntry(dialog, CaptureCurrentOverviewSnapshot(dialog));
        }

        internal static void RecordBeforeOpenDetailPage(GuiDialogHandbook dialog, string pageCode)
        {
            if (dialog == null || string.IsNullOrEmpty(pageCode))
            {
                return;
            }

            if (PageNumberByPageCodeField?.GetValue(dialog) is not Dictionary<string, int> pageIndexByCode
                || !pageIndexByCode.TryGetValue(pageCode, out int pageIndex))
            {
                return;
            }

            if (AllHandbookPagesField?.GetValue(dialog) is not List<GuiHandbookPage> allPages
                || pageIndex < 0
                || pageIndex >= allPages.Count)
            {
                return;
            }

            GuiHandbookPage targetPage = allPages[pageIndex];
            if (TryGetCurrentDetailEntry(dialog, out BrowseHistoryElement currentDetail))
            {
                if (ReferenceEquals(currentDetail.Page, targetPage))
                {
                    return;
                }

                PushNavigationEntry(dialog, NavigationEntry.ForDetail(currentDetail.Page, currentDetail.PosY));
                return;
            }

            PushNavigationEntry(dialog, CaptureCurrentOverviewSnapshot(dialog));
        }

        internal static void RecordBeforeSearch(GuiDialogHandbook dialog, string text)
        {
            if (dialog == null)
            {
                return;
            }

            if (TryGetCurrentDetailEntry(dialog, out BrowseHistoryElement currentDetail))
            {
                PushNavigationEntry(dialog, NavigationEntry.ForDetail(currentDetail.Page, currentDetail.PosY));
                return;
            }

            string currentSearch = GetCurrentSearchText(dialog);
            if (dialog.currentCatgoryCode == null
                && string.Equals(currentSearch, text ?? string.Empty, StringComparison.Ordinal))
            {
                return;
            }

            PushNavigationEntry(dialog, CaptureCurrentOverviewSnapshot(dialog));
        }

        internal static void FinalizeSearchNavigation(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return;
            }

            // Keep vanilla's browseHistory clear of search-only entries when our unified stack
            // owns Back navigation, so ReloadPage() never sees a Page == null entry.
            if (HasNavigationHistory(dialog))
            {
                ClearBrowseHistory(dialog);
                EnsureActiveTabMatchesCategory(dialog, null);
                UpdateBackButtonState(dialog);
            }
        }

        internal static void HandleOverviewButton(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return;
            }

            navigationHistory.Remove(dialog);
            ClearBrowseHistory(dialog);

            if (IsGroupHiddenCategory(dialog.currentCatgoryCode))
            {
                TryGetGroupReturnCategory(dialog, dialog.currentCatgoryCode, out string returnCategory);
                dialog.currentCatgoryCode = returnCategory;
                EnsureActiveTabMatchesCategory(dialog, returnCategory);
                if (HasLiveGui(dialog))
                {
                    dialog.FilterItems();
                    RestoreOverviewScroll(dialog, 0f);
                }
            }

            if (OverviewGuiField?.GetValue(dialog) is GuiComposer overviewGui)
            {
                dialog.SingleComposer = overviewGui;
            }

            UpdateBackButtonState(dialog);
        }

        internal static bool TryHandleGroupBackNavigation(GuiDialogHandbook dialog)
        {
            return TryHandleBackNavigation(dialog);
        }

        internal static bool TryHandleBackNavigation(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return false;
            }

            if (navigationHistory.TryGetValue(dialog, out Stack<NavigationEntry> stack)
                && stack != null
                && stack.Count > 0)
            {
                NavigationEntry target = stack.Pop();
                if (stack.Count == 0)
                {
                    navigationHistory.Remove(dialog);
                }

                RestoreNavigationEntry(dialog, target);
                return true;
            }

            // Safety net: if the dialog is currently viewing a hidden group with no recorded
            // history (e.g. reopened into a group via fast reopen), still return to its tab.
            if (!HasBrowseHistory(dialog) && IsGroupHiddenCategory(dialog.currentCatgoryCode))
            {
                TryGetGroupReturnCategory(dialog, dialog.currentCatgoryCode, out string returnCategory);
                RestoreOverviewState(
                    dialog,
                    NavigationEntry.ForOverview(returnCategory, returnCategory, string.Empty, 0f));
                return true;
            }

            return false;
        }

        private static void RestoreNavigationEntry(GuiDialogHandbook dialog, NavigationEntry target)
        {
            if (dialog == null || target == null)
            {
                return;
            }

            if (target.IsDetail && target.DetailPage != null)
            {
                RestoreDetailState(dialog, target);
                return;
            }

            RestoreOverviewState(dialog, target);
        }

        private static void RestoreDetailState(GuiDialogHandbook dialog, NavigationEntry target)
        {
            if (BrowseHistoryField?.GetValue(dialog) is Stack<BrowseHistoryElement> history)
            {
                history.Clear();
                history.Push(new BrowseHistoryElement
                {
                    Page = target.DetailPage,
                    PosY = target.ScrollPosition
                });
            }

            if (HasLiveGui(dialog))
            {
                InitDetailGuiMethod?.Invoke(dialog, null);
            }

            if (DetailViewGuiField?.GetValue(dialog) is GuiComposer detailGui)
            {
                dialog.SingleComposer = detailGui;
            }
        }

        private static void RestoreOverviewState(GuiDialogHandbook dialog, NavigationEntry target)
        {
            ClearBrowseHistory(dialog);

            string targetCategory = target.CategoryCode;
            if (IsGroupHiddenCategory(targetCategory) && !groupByHiddenCategoryCode.ContainsKey(targetCategory))
            {
                targetCategory = target.ActiveTabCategoryCode;
            }

            dialog.currentCatgoryCode = targetCategory;

            RestoreDialogSearchText(dialog, target.SearchText);

            string tabToSelect = target.ActiveTabCategoryCode;
            if (IsGroupHiddenCategory(tabToSelect)
                && TryGetGroupReturnCategory(dialog, tabToSelect, out string resolvedTab))
            {
                tabToSelect = resolvedTab;
            }

            EnsureActiveTabMatchesCategory(dialog, tabToSelect);

            if (HasLiveGui(dialog))
            {
                dialog.FilterItems();
                RestoreOverviewScroll(dialog, target.ScrollPosition);
            }

            if (OverviewGuiField?.GetValue(dialog) is GuiComposer overviewGui)
            {
                dialog.SingleComposer = overviewGui;
            }

            UpdateBackButtonState(dialog);
        }

        private static NavigationEntry CaptureCurrentOverviewSnapshot(
            GuiDialogHandbook dialog,
            string enteredGroupHiddenCode = null)
        {
            string currentCategory = dialog.currentCatgoryCode;
            string activeTab = ResolveCurrentActiveTabCategoryCode(dialog);
            string searchText = GetCurrentSearchText(dialog);
            float scrollPosition = GetOverviewScrollPosition(dialog);

            return NavigationEntry.ForOverview(
                categoryCode: currentCategory,
                activeTabCategoryCode: activeTab,
                searchText: searchText,
                scrollPosition: scrollPosition,
                enteredGroupHiddenCode: enteredGroupHiddenCode);
        }

        private static string ResolveCurrentActiveTabCategoryCode(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return null;
            }

            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            if (overviewGui?.GetVerticalTab("verticalTabs") is GuiElementVerticalTabs tabsElement
                && VerticalTabsField?.GetValue(tabsElement) is GuiTab[] tabs
                && tabsElement.ActiveElement >= 0
                && tabsElement.ActiveElement < tabs.Length
                && tabs[tabsElement.ActiveElement] is HandbookTab activeTab)
            {
                return activeTab.CategoryCode;
            }

            if (IsGroupHiddenCategory(dialog.currentCatgoryCode)
                && TryGetGroupReturnCategory(dialog, dialog.currentCatgoryCode, out string returnCategory))
            {
                return returnCategory;
            }

            return dialog.currentCatgoryCode;
        }

        private static string GetCurrentSearchText(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return string.Empty;
            }

            return CurrentSearchTextField?.GetValue(dialog) as string ?? string.Empty;
        }

        private static float GetOverviewScrollPosition(GuiDialogHandbook dialog)
        {
            GuiComposer overviewGui = OverviewGuiField?.GetValue(dialog) as GuiComposer;
            GuiElementScrollbar scrollbar = overviewGui?.GetScrollbar("scrollbar");
            return scrollbar?.CurrentYPosition ?? 0f;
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

            string normalized = searchText ?? string.Empty;
            CurrentSearchTextField?.SetValue(dialog, normalized);

            try
            {
                if (OverviewGuiField?.GetValue(dialog) is GuiComposer overview)
                {
                    overview.GetTextInput("searchField")?.SetValue(normalized, setCaretPosToEnd: false);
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
            if (dialog == null)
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
