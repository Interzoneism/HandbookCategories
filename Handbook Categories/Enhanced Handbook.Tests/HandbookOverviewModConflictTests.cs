#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Enhanced_Handbook;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;
using Xunit;

namespace Enhanced_Handbook.Tests;

[CollectionDefinition("Handbook overview", DisableParallelization = true)]
public sealed class HandbookOverviewCollection
{
}

/// <summary>
/// Builds the game's real handbook overview against a fake client, changes it the way another mod
/// might, and then runs Enhanced Handbook's additions on top.
/// </summary>
[Collection("Handbook overview")]
public sealed class HandbookOverviewModConflictTests : IDisposable
{
    private static readonly Assembly ModAssembly = typeof(Handbook_CategoriesModSystem).Assembly;
    private static readonly Type Manager = ModAssembly.GetType("Enhanced_Handbook.HandbookCategoryManager", true)!;
    private static readonly Type Patches = ModAssembly.GetType("Enhanced_Handbook.HandbookCategoryPatches", true)!;
    private static readonly Type Craftable = ModAssembly.GetType("Enhanced_Handbook.HandbookCraftable", true)!;

    private readonly ICoreClientAPI api = FakeApi.Create<ICoreClientAPI>();
    private readonly Harmony harmony = new("enhancedhandbook.tests.overview");
    private readonly List<(FieldInfo Field, object? Value)> restore = new();

    static HandbookOverviewModConflictTests()
    {
        string lib = Path.Combine(Environment.GetEnvironmentVariable("VINTAGE_STORY")!, "Lib");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = Path.Combine(lib, name.Name + ".dll");
            if (!File.Exists(path))
            {
                return null;
            }

            Assembly assembly = context.LoadFromAssemblyPath(path);
            if (name.Name == "SkiaSharp")
            {
                NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => NativeLibrary.Load(Path.Combine(lib, "libSkiaSharp.dll")));
            }

            return assembly;
        };
        NativeLibrary.SetDllImportResolver(typeof(Cairo.Context).Assembly, (name, _, _) =>
            name.Contains("cairo") && NativeLibrary.TryLoad(Path.Combine(lib, "libcairo-2.dll"), out IntPtr handle) ? handle : IntPtr.Zero);
    }

    public HandbookOverviewModConflictTests()
    {
        FakeApi.Errors.Clear();
        if (!Lang.AvailableLanguages.ContainsKey("en"))
        {
            Lang.AvailableLanguages["en"] = FakeApi.Create<ITranslationService>();
        }

        SetStatic(typeof(Lang), "<CurrentLocale>k__BackingField", "en");
        SetStatic(typeof(RuntimeEnv), "GUIScale", 1.25f);
        SetStatic(Manager, "capi", api);
        SetStatic(Manager, "customCategoriesEnabled", true);
        SetStatic(Manager, "showRecipesOnlyButton", true);
        SetStatic(Craftable, "featureEnabled", true);
        harmony.Patch(AccessTools.Method(typeof(GuiDialogHandbook), "initOverviewGui"),
            transpiler: new HarmonyMethod(Patches, "ShortCloseLabelTranspiler"));
        harmony.Patch(AccessTools.PropertyGetter(typeof(GuiDialogSurvivalHandbook), "DialogTitle"),
            postfix: new HarmonyMethod(Patches, "DialogTitlePostfix"));
    }

    public void Dispose()
    {
        harmony.UnpatchAll(harmony.Id);
        foreach ((FieldInfo field, object? value) in restore)
        {
            field.SetValue(null, value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ButtonsLineUpWithoutOverlapping(bool showOriginalSearch)
    {
        SetStatic(Manager, "showOriginalSearchToggle", showOriginalSearch);
        GuiComposer gui = Run(_ => { });

        Assert.Empty(FakeApi.Errors);
        ElementBounds[] top = Row(gui, (showOriginalSearch
            ? new[] { ToggleKey(Craftable), ToggleKey(Manager, "OriginalSearchToggleKey"), ToggleKey(Manager, "RecipesOnlyToggleKey"), "pausegame" }
            : new[] { ToggleKey(Craftable), ToggleKey(Manager, "RecipesOnlyToggleKey"), "pausegame" }));
        AssertNoOverlap(top);
        double titleWidth = CairoFont.WhiteSmallText().GetTextExtents("Handbook").Width;
        Assert.True(top[0].absX - gui.Bounds.absX >= GuiStyle.ElementToDialogPadding * RuntimeEnv.GUIScale + titleWidth, "Craftable covers the title");
        ElementBounds[] bottom = Row(gui, "backButton", "enhancedhandbook-customize-button", ToggleKey(Manager, "CreateCategoryButtonKey"))
            .Append(CloseButton(gui).Bounds).ToArray();
        AssertNoOverlap(bottom);
        Assert.Equal("Close", CloseButton(gui).Text);
        Assert.Equal(10.0 * RuntimeEnv.GUIScale, bottom[3].absX - bottom[2].absX - bottom[2].OuterWidth, 1);
    }

    [Theory]
    [InlineData("pausegame")]
    [InlineData("backButton")]
    [InlineData("searchField")]
    [InlineData("close")]
    public void RemovedElementDoesNotThrow(string key)
    {
        GuiComposer gui = Run(composer => Remove(composer, KeyOf(composer, key)));
        Assert.True(gui.Composed);
        Assert.Empty(FakeApi.Errors);
    }

    [Theory]
    [InlineData("pausegame")]
    [InlineData("backButton")]
    [InlineData("searchField")]
    [InlineData("close")]
    public void ElementReplacedByAnotherTypeDoesNotThrow(string key)
    {
        GuiComposer gui = Run(composer =>
        {
            string actualKey = KeyOf(composer, key);
            ElementBounds bounds = composer.GetElement(actualKey).Bounds;
            Remove(composer, actualKey);
            composer.AddInteractiveElement(new GuiElementHoverText(api, "other mod", CairoFont.WhiteSmallText(), 100, bounds.FlatCopy()), actualKey);
        });
        Assert.True(gui.Composed);
        Assert.Empty(FakeApi.Errors);
    }

    [Fact]
    public void RenamedCloseButtonStillGetsCategoryBesideIt()
    {
        GuiComposer gui = Run(composer => CloseButton(composer).Text = "Something else");
        Assert.Empty(FakeApi.Errors);
        AssertNoOverlap(new[] { gui.GetElement(ToggleKey(Manager, "CreateCategoryButtonKey")).Bounds, CloseButton(gui).Bounds });
    }

    [Fact]
    public void RightAlignedPauseButtonKeepsTheRowInOrder()
    {
        GuiComposer gui = Run(composer =>
        {
            ElementBounds bounds = composer.GetElement("pausegame").Bounds;
            bounds.Alignment = EnumDialogArea.RightFixed;
            bounds.fixedX = -60;
            composer.ReCompose();
        });
        Assert.Empty(FakeApi.Errors);
        AssertNoOverlap(Row(gui, ToggleKey(Craftable), ToggleKey(Manager, "RecipesOnlyToggleKey"), "pausegame"));
    }

    [Fact]
    public void FailingStepIsLoggedOnceAndSkipped()
    {
        ((HashSet<string>)AccessTools.Field(Patches, "failedOverviewSteps").GetValue(null)!).Clear();
        void Break(GuiComposer composer) => ((GuiElementToggleButton)composer.GetElement("pausegame")).Font = null;

        Run(Break);
        int logged = FakeApi.Errors.Count;
        Assert.NotEqual(0, logged);

        Run(Break);
        Assert.Equal(logged, FakeApi.Errors.Count);
    }

    private GuiComposer Run(Action<GuiComposer> otherMod)
    {
        var dialog = (GuiDialogSurvivalHandbook)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogSurvivalHandbook));
        Set(dialog, "capi", api);
        Set(dialog, "listHeight", 500.0);
        Set(dialog, "shownHandbookPages", new List<IFlatListItem>());
        Set(dialog, "allHandbookPages", new List<GuiHandbookPage>());
        Set(dialog, "browseHistory", new Stack<BrowseHistoryElement>());
        Set(dialog, "categoryCodes", new List<string> { "stack" });
        dialog.initOverviewGui();
        var gui = (GuiComposer)AccessTools.Field(typeof(GuiDialogHandbook), "overviewGui").GetValue(dialog)!;
        otherMod(gui);
        Patches.GetMethod("InitOverviewGuiPostfix")!.Invoke(null, new object[] { dialog });
        return gui;
    }

    private void SetStatic(Type type, string name, object value)
    {
        FieldInfo field = AccessTools.Field(type, name);
        restore.Add((field, field.GetValue(null)));
        field.SetValue(null, value);
    }

    private static void Set(object target, string name, object value) => AccessTools.Field(target.GetType(), name).SetValue(target, value);

    private static string ToggleKey(Type type, string name = "ToggleKey") => (string)AccessTools.Field(type, name).GetValue(null)!;

    private static ElementBounds[] Row(GuiComposer gui, params string[] keys) => keys.Select(key => gui.GetElement(key).Bounds).ToArray();

    private static Dictionary<string, GuiElement> Elements(GuiComposer gui, string field) =>
        (Dictionary<string, GuiElement>)AccessTools.Field(typeof(GuiComposer), field).GetValue(gui)!;

    private static GuiElementTextButton CloseButton(GuiComposer gui) =>
        Elements(gui, "interactiveElements").Values.OfType<GuiElementTextButton>()
            .First(button => button.Bounds.Alignment == EnumDialogArea.RightFixed && button != gui.GetElement(ToggleKey(Manager, "CreateCategoryButtonKey")));

    private static string KeyOf(GuiComposer gui, string key) => key == "close"
        ? Elements(gui, "interactiveElements").First(pair => pair.Value == CloseButton(gui)).Key
        : key;

    private static void Remove(GuiComposer gui, string key)
    {
        Elements(gui, "interactiveElements").Remove(key);
        Elements(gui, "staticElements").Remove(key);
    }

    private static void AssertNoOverlap(ElementBounds[] row)
    {
        for (int i = 1; i < row.Length; i++)
        {
            Assert.True(row[i - 1].absX + row[i - 1].OuterWidth <= row[i].absX, $"Button {i - 1} runs into button {i}");
        }
    }
}

/// <summary>A game API stand-in: every member does nothing and returns a default or another stand-in.</summary>
public class FakeApi : DispatchProxy
{
    internal static readonly List<string> Errors = new();

    private static readonly ElementBounds Window = new WindowBounds();

    private sealed class WindowBounds : ElementBounds
    {
        public WindowBounds()
        {
            absInnerWidth = 1920;
            absInnerHeight = 1080;
            Initialized = true;
        }

        public override double relX => 0;
        public override double relY => 0;
        public override double absX => 0;
        public override double absY => 0;
        public override double renderX => 0;
        public override double renderY => 0;
        public override double drawX => 0;
        public override double drawY => 0;

        public override void CalcWorldBounds()
        {
        }
    }

    internal static T Create<T>() where T : class => DispatchProxy.Create<T, FakeApi>();

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.DeclaringType == typeof(ILogger) && method.Name is "Error" or "Fatal")
        {
            Errors.Add(string.Join(" | ", args!.Select(arg => arg is object[] many ? string.Join(" | ", many) : arg?.ToString())));
        }

        if (method.Name == "CreateCompo")
        {
            ((ElementBounds)args![1]!).ParentBounds = Window;
            return Activator.CreateInstance(typeof(GuiComposer), BindingFlags.NonPublic | BindingFlags.Instance, null,
                new object?[] { Create<ICoreClientAPI>(), args[1], args[0] }, null);
        }

        if (method.Name == "get_IsSinglePlayer")
        {
            // The pause button only exists in singleplayer.
            return true;
        }

        if (method.Name == "get_WindowBounds")
        {
            return Window;
        }

        if (method.Name == "get_Icons")
        {
            return new IconUtil(Create<ICoreClientAPI>());
        }

        if (method.Name == "BitmapCreateFromPng")
        {
            // A single blank pixel for every texture. Created by reflection so the tests need no SkiaSharp reference.
            return Activator.CreateInstance(method.ReturnType, 1, 1);
        }

        // Untranslated keys read as themselves, minus the mod's domain, which is about as long as the real text.
        if (method.DeclaringType == typeof(ITranslationService) && method.ReturnType == typeof(string) && args!.Length > 0)
        {
            return ((string)args[0]!).Split(':')[^1] switch
            {
                "general-back" => "Back",
                "general-close" => "Close",
                "button-category" => "Category",
                "button-customize" => "Customize",
                "toggle-recipes-only" => "Recipes Only",
                "toggle-original-search" => "Orig. Search",
                "toggle-craftable" => "Craftable",
                "handbook-title" => "Handbook",
                string key => key
            };
        }

        if (method.DeclaringType == typeof(ITranslationService) && method.ReturnType == typeof(bool))
        {
            return true;
        }

        Type type = method.ReturnType;
        if (type == typeof(void))
        {
            return null;
        }

        if (type.IsInterface && !type.IsGenericType || type.IsInterface && type.Name.StartsWith("ISettingsClass", StringComparison.Ordinal))
        {
            return typeof(DispatchProxy).GetMethods().First(m => m.Name == "Create" && m.GetGenericArguments().Length == 2)
                .MakeGenericMethod(type, typeof(FakeApi)).Invoke(null, null);
        }

        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}
