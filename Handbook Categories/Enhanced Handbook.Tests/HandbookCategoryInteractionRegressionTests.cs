using System;
using System.Collections.Generic;
using System.Reflection;
using Enhanced_Handbook;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;

#nullable enable

namespace Enhanced_Handbook.Tests;

public sealed class HandbookCategoryInteractionRegressionTests
{
    private static readonly Assembly ModAssembly = typeof(Handbook_CategoriesModSystem).Assembly;
    private static readonly Type ManagerType = ModAssembly.GetType("Enhanced_Handbook.HandbookCategoryManager", throwOnError: true)!;
    private static readonly Type DragManagerType = ModAssembly.GetType("Enhanced_Handbook.HandbookPageDragManager", throwOnError: true)!;

    [Fact]
    public void CategoryWordMatchesBodyTextWhenTitleDoesNotContainWord()
    {
        Type searchTermType = ManagerType.GetNestedType("SearchTerm", BindingFlags.NonPublic)!;
        object term = Activator.CreateInstance(
            searchTermType,
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { "resin", true, false, false, false, false, false },
            culture: null)!;

        MethodInfo matchesTerm = ManagerType.GetMethod("MatchesTerm", BindingFlags.NonPublic | BindingFlags.Static)!;
        var page = new TestHandbookPage("item-sealed-crock", "Sealed Crock", "Preserve food with resin and fat.");
        object[] args =
        {
            page,
            "sealed crock",
            term,
            "sealed crock preserve food with resin and fat",
            new HashSet<string> { "sealed", "crock", "preserve", "food", "with", "resin", "and", "fat" },
            0f
        };

        bool matched = (bool)matchesTerm.Invoke(null, args)!;

        Assert.True(matched);
        Assert.Equal(1f, (float)args[5]);
    }

    [Fact]
    public void DialogModifierChecksUseRawKeyboardState()
    {
        bool[] handledState = new bool[(int)GlKeys.LastKey + 1];
        bool[] rawState = new bool[(int)GlKeys.LastKey + 1];
        rawState[(int)GlKeys.ControlLeft] = true;

        IInputAPI input = CreateProxy<IInputAPI>((method, _) => method.Name switch
        {
            "get_KeyboardKeyState" => handledState,
            "get_KeyboardKeyStateRaw" => rawState,
            _ => DefaultValue(method.ReturnType)
        });
        ICoreClientAPI api = CreateProxy<ICoreClientAPI>((method, _) =>
            method.Name == "get_Input" ? input : DefaultValue(method.ReturnType));

        AssertUsesRawState(ManagerType, "IsControlKeyHeld", api);
        AssertUsesRawState(DragManagerType, "IsCtrlKeyHeld", api);
    }

    private static void AssertUsesRawState(Type type, string methodName, ICoreClientAPI api)
    {
        FieldInfo apiField = type.GetField("capi", BindingFlags.NonPublic | BindingFlags.Static)!;
        MethodInfo method = type.GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)!;
        object? previous = apiField.GetValue(null);

        try
        {
            apiField.SetValue(null, api);
            Assert.True((bool)method.Invoke(null, null)!);
        }
        finally
        {
            apiField.SetValue(null, previous);
        }
    }

    private static T CreateProxy<T>(System.Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        T proxy = DispatchProxy.Create<T, InterfaceProxy>();
        ((InterfaceProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    private static object? DefaultValue(Type type)
    {
        return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
    }

    private class InterfaceProxy : DispatchProxy
    {
        internal System.Func<MethodInfo, object?[]?, object?>? Handler { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            return targetMethod == null ? null : Handler?.Invoke(targetMethod, args);
        }
    }

    private sealed class TestHandbookPage : GuiHandbookPage
    {
        private readonly string pageCode;
        private readonly string title;
        private readonly string text;

        internal TestHandbookPage(string pageCode, string title, string text)
        {
            this.pageCode = pageCode;
            this.title = title;
            this.text = text;
        }

        public override string PageCode => pageCode;
        public override string CategoryCode => "stack";
        public override bool IsDuplicate => false;
        public override float SearchWeightOffset => 0f;
        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWdith, double cellHeight) { }
        public override void Dispose() { }
        public override PageText GetPageText() => new() { Title = title, Text = text };
        public override void ComposePage(GuiComposer detailViewGui, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openDetailPageFor) { }
    }
}
