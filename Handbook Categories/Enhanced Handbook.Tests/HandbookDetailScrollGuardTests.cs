using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Enhanced_Handbook;
using Vintagestory.API.Client;
using Vintagestory.GameContent;
using Xunit;

#nullable enable

namespace Enhanced_Handbook.Tests;

public sealed class HandbookDetailScrollGuardTests
{
    private static readonly Type PatchesType = typeof(Handbook_CategoriesModSystem).Assembly
        .GetType("Enhanced_Handbook.HandbookCategoryPatches", throwOnError: true)!;

    private static readonly MethodInfo PrefixMethod = PatchesType.GetMethod(
        "OnNewScrollbarvalueDetailPagePrefix",
        BindingFlags.Public | BindingFlags.Static)!;

    private static readonly FieldInfo BrowseHistoryField = typeof(GuiDialogHandbook).GetField(
        "browseHistory",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static GuiDialogHandbook CreateDialogWithHistory(Stack<BrowseHistoryElement> history)
    {
        var dialog = (GuiDialogHandbook)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogSurvivalHandbook));
        BrowseHistoryField.SetValue(dialog, history);
        return dialog;
    }

    private static bool InvokePrefix(GuiDialogHandbook? dialog)
    {
        return (bool)PrefixMethod.Invoke(null, new object?[] { dialog })!;
    }

    [Fact]
    public void PrefixSkipsVanillaForNullInstance()
    {
        Assert.False(InvokePrefix(null));
    }

    [Fact]
    public void PrefixSkipsVanillaWhenBrowseHistoryIsEmpty()
    {
        // Regression: Stack.Peek() crash in OnNewScrollbarvalueDetailPage when a stale
        // detail composer receives a mouse wheel event after the history was cleared.
        var history = new Stack<BrowseHistoryElement>();
        GuiDialogHandbook dialog = CreateDialogWithHistory(history);

        Assert.False(InvokePrefix(dialog));
        Assert.Empty(history);
    }

    [Fact]
    public void PrefixAllowsVanillaWhenTopEntryHasPage()
    {
        var history = new Stack<BrowseHistoryElement>();
        history.Push(new BrowseHistoryElement
        {
            Page = new GuiHandbookTextPage { pageCode = "test-page" }
        });
        GuiDialogHandbook dialog = CreateDialogWithHistory(history);

        Assert.True(InvokePrefix(dialog));
        Assert.Single(history);
    }

    [Fact]
    public void PrefixSkipsVanillaForSearchOnlyEntryWithoutMutatingHistory()
    {
        // A search history entry has Page == null. The guard must not try to "recover"
        // (e.g. by calling ReloadPage, which would compose a null page) and must leave
        // the history untouched.
        var history = new Stack<BrowseHistoryElement>();
        var searchEntry = new BrowseHistoryElement { Page = null, SearchText = "sticks" };
        history.Push(searchEntry);
        GuiDialogHandbook dialog = CreateDialogWithHistory(history);

        Assert.False(InvokePrefix(dialog));
        Assert.Single(history);
        Assert.Same(searchEntry, history.Peek());
    }

    [Fact]
    public void PrefixAllowsVanillaWhenBrowseHistoryFieldIsMissing()
    {
        // If the field is null (not a Stack), the patch should behave as unpatched
        // rather than permanently suppressing detail page scrolling.
        var dialog = (GuiDialogHandbook)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogSurvivalHandbook));
        BrowseHistoryField.SetValue(dialog, null);

        Assert.True(InvokePrefix(dialog));
    }
}

public sealed class HandbookOverviewParentBoundsTests
{
    private static readonly Type PatchesType = typeof(Handbook_CategoriesModSystem).Assembly
        .GetType("Enhanced_Handbook.HandbookCategoryPatches", throwOnError: true)!;

    private static readonly MethodInfo EnsureMethod = PatchesType.GetMethod(
        "EnsureOverviewParentBounds",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo ResolveMethod = PatchesType.GetMethod(
        "ResolveOverviewParentBounds",
        BindingFlags.NonPublic | BindingFlags.Static)!;

    [Fact]
    public void EnsureAssignsParentFromPreferredSibling()
    {
        var parent = new ElementBounds();
        var sibling = new ElementBounds();
        parent.WithChild(sibling);

        var orphan = new ElementBounds();

        EnsureMethod.Invoke(null, new object?[] { null, orphan, new[] { sibling } });

        Assert.Same(parent, orphan.ParentBounds);
    }

    [Fact]
    public void EnsureDoesNotOverwriteExistingParent()
    {
        var originalParent = new ElementBounds();
        var bounds = new ElementBounds();
        originalParent.WithChild(bounds);

        var otherParent = new ElementBounds();
        var sibling = new ElementBounds();
        otherParent.WithChild(sibling);

        EnsureMethod.Invoke(null, new object?[] { null, bounds, new[] { sibling } });

        Assert.Same(originalParent, bounds.ParentBounds);
    }

    [Fact]
    public void EnsureToleratesNullBounds()
    {
        Exception? ex = Record.Exception(() =>
            EnsureMethod.Invoke(null, new object?[] { null, null, new ElementBounds[0] }));

        Assert.Null(ex);
    }

    [Fact]
    public void ResolveSkipsPreferredBoundsWithoutParents()
    {
        var parentless = new ElementBounds();
        var parent = new ElementBounds();
        var parented = new ElementBounds();
        parent.WithChild(parented);

        object? result = ResolveMethod.Invoke(null, new object?[] { null, new[] { parentless, parented } });

        Assert.Same(parent, result);
    }
}
