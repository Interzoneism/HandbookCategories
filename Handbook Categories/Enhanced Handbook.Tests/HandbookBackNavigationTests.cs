using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Enhanced_Handbook;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.GameContent;
using Xunit;

#nullable enable

namespace Enhanced_Handbook.Tests;

public sealed class HandbookBackNavigationTests
{
    private static readonly Type PatchesType = typeof(Handbook_CategoriesModSystem).Assembly
        .GetType("Enhanced_Handbook.HandbookCategoryPatches", throwOnError: true)!;

    private static readonly Type ManagerType = typeof(Handbook_CategoriesModSystem).Assembly
        .GetType("Enhanced_Handbook.HandbookCategoryManager", throwOnError: true)!;

    private static readonly MethodInfo OnRenderGuiTranspilerMethod = PatchesType.GetMethod(
        "OnRenderGuiTranspiler",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo OnTabClickedPrefixMethod = PatchesType.GetMethod(
        "OnTabClickedPrefix",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo OnButtonBackPrefixMethod = PatchesType.GetMethod(
        "OnButtonBackPrefix",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo OnButtonOverviewPrefixMethod = PatchesType.GetMethod(
        "OnButtonOverviewPrefix",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo OnGuiClosedPostfixMethod = PatchesType.GetMethod(
        "OnGuiClosedPostfix",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly MethodInfo ShouldEnableBackButtonMethod = ManagerType.GetMethod(
        "ShouldEnableBackButton",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo RecordBeforeListItemOpenMethod = ManagerType.GetMethod(
        "RecordBeforeListItemOpen",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo RecordBeforeOpenDetailPageMethod = ManagerType.GetMethod(
        "RecordBeforeOpenDetailPage",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo RecordBeforeSearchMethod = ManagerType.GetMethod(
        "RecordBeforeSearch",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo FinalizeSearchNavigationMethod = ManagerType.GetMethod(
        "FinalizeSearchNavigation",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo TryHandleGroupPageClickMethod = ManagerType.GetMethod(
        "TryHandleGroupPageClick",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo HasNavigationHistoryMethod = ManagerType.GetMethod(
        "HasNavigationHistory",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ClearNavigationHistoryMethod = ManagerType.GetMethod(
        "ClearNavigationHistory",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly FieldInfo BrowseHistoryField = typeof(GuiDialogHandbook).GetField(
        "browseHistory",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo ShownPagesField = typeof(GuiDialogHandbook).GetField(
        "shownHandbookPages",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo AllPagesField = typeof(GuiDialogHandbook).GetField(
        "allHandbookPages",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo PageNumberByCodeField = typeof(GuiDialogHandbook).GetField(
        "pageNumberByPageCode",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo CurrentSearchTextField = typeof(GuiDialogHandbook).GetField(
        "currentSearchText",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo GroupByHiddenCategoryField = ManagerType.GetField(
        "groupByHiddenCategoryCode",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static GuiDialogHandbook CreateDialog(string? initialCategory = null)
    {
        var dialog = (GuiDialogHandbook)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogSurvivalHandbook));
        BrowseHistoryField.SetValue(dialog, new Stack<BrowseHistoryElement>());
        ShownPagesField.SetValue(dialog, new List<IFlatListItem>());
        AllPagesField.SetValue(dialog, new List<GuiHandbookPage>());
        PageNumberByCodeField.SetValue(dialog, new Dictionary<string, int>());
        CurrentSearchTextField.SetValue(dialog, string.Empty);
        dialog.currentCatgoryCode = initialCategory;
        return dialog;
    }

    private static readonly Type GroupPageType = typeof(Handbook_CategoriesModSystem).Assembly
        .GetType("Enhanced_Handbook.GroupHandbookPage", throwOnError: true)!;

    private static GuiHandbookPage CreateRegisteredGroup(string hiddenCode, string? displayCategoryCode)
    {
        var group = (GuiHandbookPage)RuntimeHelpers.GetUninitializedObject(GroupPageType);
        GroupPageType.GetField("hiddenCategoryCode", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(group, hiddenCode);
        GroupPageType.GetField("displayCategoryCode", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(group, displayCategoryCode);

        var dict = (IDictionary)GroupByHiddenCategoryField.GetValue(null)!;
        dict[hiddenCode] = group;
        return group;
    }

    private static void UnregisterGroup(string hiddenCode)
    {
        var dict = (IDictionary)GroupByHiddenCategoryField.GetValue(null)!;
        dict.Remove(hiddenCode);
    }

    private static bool ShouldEnableBack(GuiDialogHandbook dialog, bool baseEnabled) =>
        (bool)ShouldEnableBackButtonMethod.Invoke(null, new object?[] { dialog, baseEnabled })!;

    private static bool InvokeBackPrefix(GuiDialogHandbook dialog)
    {
        object?[] args = { dialog, false };
        bool runVanilla = (bool)OnButtonBackPrefixMethod.Invoke(null, args)!;
        return !runVanilla;
    }

    [Fact]
    public void OnRenderGuiTranspilerPatchesSetEnabledInGuiDialogHandbook()
    {
        MethodInfo onRenderGui = typeof(GuiDialogHandbook).GetMethod(
            nameof(GuiDialogHandbook.OnRenderGUI),
            new[] { typeof(float) })!;

        var dynamicMethod = new DynamicMethod("test_transpiler", typeof(void), new[] { typeof(GuiDialogHandbook), typeof(float) });
        ILGenerator generator = dynamicMethod.GetILGenerator();

        List<CodeInstruction> original = PatchProcessor.GetOriginalInstructions(onRenderGui, generator);
        List<CodeInstruction> patched = ((IEnumerable<CodeInstruction>)OnRenderGuiTranspilerMethod.Invoke(
            null,
            new object[] { original, generator })!).ToList();

        MethodInfo setEnabled = AccessTools.PropertySetter(typeof(GuiElementControl), nameof(GuiElementControl.Enabled))!;

        int callIndex = patched.FindIndex(instr => instr.Calls(ShouldEnableBackButtonMethod));
        Assert.True(callIndex > 0, "Expected OnRenderGuiTranspiler to inject a call to ShouldEnableBackButton.");
        Assert.True(callIndex + 1 < patched.Count);
        Assert.True(
            patched[callIndex + 1].Calls(setEnabled),
            "Expected ShouldEnableBackButton to be injected immediately before GuiElementControl.set_Enabled.");
    }

    [Fact]
    public void MultiLevelGroupDetailAndSearchNavigationUnwindsInExactOrder()
    {
        const string groupACode = "handbookcategories-groupcat-test-a";
        const string groupBCode = "handbookcategories-groupcat-test-b";

        GuiDialogHandbook dialog = CreateDialog("handbookcategories-tools");
        GuiHandbookPage groupA = CreateRegisteredGroup(groupACode, "handbookcategories-tools");
        GuiHandbookPage groupB = CreateRegisteredGroup(groupBCode, groupACode);

        var page1 = new GuiHandbookTextPage { pageCode = "test-item-1" };
        var page2 = new GuiHandbookTextPage { pageCode = "test-item-2" };
        var page3 = new GuiHandbookTextPage { pageCode = "test-item-3" };

        var allPages = (List<GuiHandbookPage>)AllPagesField.GetValue(dialog)!;
        allPages.AddRange(new GuiHandbookPage[] { page1, page2, page3 });
        var indexByCode = (Dictionary<string, int>)PageNumberByCodeField.GetValue(dialog)!;
        indexByCode[page1.pageCode] = 0;
        indexByCode[page2.pageCode] = 1;
        indexByCode[page3.pageCode] = 2;

        var shownPages = (List<IFlatListItem>)ShownPagesField.GetValue(dialog)!;
        var browseHistory = (Stack<BrowseHistoryElement>)BrowseHistoryField.GetValue(dialog)!;

        try
        {
            Assert.False(ShouldEnableBack(dialog, baseEnabled: false));

            // 1. Custom category "handbookcategories-tools" -> Group A
            shownPages.Clear();
            shownPages.Add(groupA);
            Assert.True((bool)TryHandleGroupPageClickMethod.Invoke(null, new object[] { dialog, 0 })!);
            Assert.Equal(groupACode, dialog.currentCatgoryCode);
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // 2. Group A -> Subgroup B
            shownPages.Clear();
            shownPages.Add(groupB);
            Assert.True((bool)TryHandleGroupPageClickMethod.Invoke(null, new object[] { dialog, 0 })!);
            Assert.Equal(groupBCode, dialog.currentCatgoryCode);
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // 3. Subgroup B -> Item 1 (list click)
            shownPages.Clear();
            shownPages.Add(page1);
            RecordBeforeListItemOpenMethod.Invoke(null, new object[] { dialog, 0 });
            browseHistory.Push(new BrowseHistoryElement { Page = page1, PosY = 42f });

            // 4. Item 1 -> Item 2 (link click)
            RecordBeforeOpenDetailPageMethod.Invoke(null, new object[] { dialog, page2.pageCode });
            browseHistory.Push(new BrowseHistoryElement { Page = page2, PosY = 99f });

            // Duplicate link to already-open Item 2 must not push a duplicate entry.
            RecordBeforeOpenDetailPageMethod.Invoke(null, new object[] { dialog, page2.pageCode });
            // Unknown pageCode must not push an entry.
            RecordBeforeOpenDetailPageMethod.Invoke(null, new object[] { dialog, "does-not-exist" });

            // 5. Item 2 -> handbooksearch://stone
            RecordBeforeSearchMethod.Invoke(null, new object[] { dialog, "stone" });
            dialog.currentCatgoryCode = null;
            CurrentSearchTextField.SetValue(dialog, "stone");
            browseHistory.Push(new BrowseHistoryElement { Page = null, SearchText = "stone" });
            FinalizeSearchNavigationMethod.Invoke(null, new object[] { dialog });
            Assert.Empty(browseHistory);
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // 6. Search("stone") -> Item 3
            shownPages.Clear();
            shownPages.Add(page3);
            RecordBeforeListItemOpenMethod.Invoke(null, new object[] { dialog, 0 });
            browseHistory.Push(new BrowseHistoryElement { Page = page3, PosY = 0f });

            // Unwind #1: Item 3 -> Search("stone")
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Empty(browseHistory);
            Assert.Null(dialog.currentCatgoryCode);
            Assert.Equal("stone", CurrentSearchTextField.GetValue(dialog));
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // Unwind #2: Search("stone") -> Item 2 (with preserved PosY = 99f)
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Single(browseHistory);
            Assert.Same(page2, browseHistory.Peek().Page);
            Assert.Equal(99f, browseHistory.Peek().PosY);

            // Unwind #3: Item 2 -> Item 1 (with preserved PosY = 42f)
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Single(browseHistory);
            Assert.Same(page1, browseHistory.Peek().Page);
            Assert.Equal(42f, browseHistory.Peek().PosY);

            // Unwind #4: Item 1 -> Subgroup B
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Empty(browseHistory);
            Assert.Equal(groupBCode, dialog.currentCatgoryCode);
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // Unwind #5: Subgroup B -> Group A
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Empty(browseHistory);
            Assert.Equal(groupACode, dialog.currentCatgoryCode);
            Assert.True(ShouldEnableBack(dialog, baseEnabled: false));

            // Unwind #6: Group A -> "handbookcategories-tools" (starting tab)
            Assert.True(InvokeBackPrefix(dialog));
            Assert.Empty(browseHistory);
            Assert.Equal("handbookcategories-tools", dialog.currentCatgoryCode);
            Assert.False(ShouldEnableBack(dialog, baseEnabled: false));
            Assert.False((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);
        }
        finally
        {
            ClearNavigationHistoryMethod.Invoke(null, new object[] { dialog });
            UnregisterGroup(groupACode);
            UnregisterGroup(groupBCode);
        }
    }

    [Fact]
    public void ClickingCategoryTabClearsBackHistory()
    {
        const string groupCode = "handbookcategories-groupcat-test-tabclear";
        GuiDialogHandbook dialog = CreateDialog("handbookcategories-tools");
        GuiHandbookPage group = CreateRegisteredGroup(groupCode, "handbookcategories-tools");
        var shownPages = (List<IFlatListItem>)ShownPagesField.GetValue(dialog)!;
        shownPages.Add(group);

        try
        {
            Assert.True((bool)TryHandleGroupPageClickMethod.Invoke(null, new object[] { dialog, 0 })!);
            Assert.True((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);

            // Simulate switching to another category tab.
            OnTabClickedPrefixMethod.Invoke(null, new object[] { dialog });
            dialog.currentCatgoryCode = "handbookcategories-building";

            Assert.False((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);
            Assert.False(ShouldEnableBack(dialog, baseEnabled: false));
        }
        finally
        {
            ClearNavigationHistoryMethod.Invoke(null, new object[] { dialog });
            UnregisterGroup(groupCode);
        }
    }

    [Fact]
    public void OverviewButtonAndGuiCloseClearBackHistory()
    {
        const string groupCode = "handbookcategories-groupcat-test-overview";
        GuiDialogHandbook dialog = CreateDialog("handbookcategories-tools");
        GuiHandbookPage group = CreateRegisteredGroup(groupCode, "handbookcategories-tools");
        var shownPages = (List<IFlatListItem>)ShownPagesField.GetValue(dialog)!;
        shownPages.Add(group);

        try
        {
            Assert.True((bool)TryHandleGroupPageClickMethod.Invoke(null, new object[] { dialog, 0 })!);
            Assert.True((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);

            object?[] overviewArgs = { dialog, false };
            bool runVanilla = (bool)OnButtonOverviewPrefixMethod.Invoke(null, overviewArgs)!;
            Assert.False(runVanilla);
            Assert.Equal("handbookcategories-tools", dialog.currentCatgoryCode);
            Assert.False((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);
            Assert.False(ShouldEnableBack(dialog, baseEnabled: false));

            // Re-enter group and verify closing clears history.
            shownPages.Clear();
            shownPages.Add(group);
            Assert.True((bool)TryHandleGroupPageClickMethod.Invoke(null, new object[] { dialog, 0 })!);
            Assert.True((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);

            OnGuiClosedPostfixMethod.Invoke(null, new object[] { dialog });
            Assert.False((bool)HasNavigationHistoryMethod.Invoke(null, new object[] { dialog })!);
        }
        finally
        {
            ClearNavigationHistoryMethod.Invoke(null, new object[] { dialog });
            UnregisterGroup(groupCode);
        }
    }
}
