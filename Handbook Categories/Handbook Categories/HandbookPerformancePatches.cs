using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Speed and quality-of-life patches for the handbook:
    ///  - fast reopen: reuse the already composed overview instead of rebuilding it on every open;
    ///  - mouse wheel on recipe/ingredient slideshows;
    ///  - a grid recipe index so "Created by" sections don't scan every grid recipe per page.
    ///
    /// Adapted from BetterHandbook by garward
    /// (https://github.com/Garward/VintageStoryModding/tree/main/BetterHandbook), MIT License,
    /// Copyright (c) 2026 garward. See VanillaHandbookFixes.cs for the full notice.
    ///
    /// BetterHandbook ships its own versions of all three, so none of these are applied when it
    /// is installed. Each can be turned off in EnhancedHandbook.json.
    /// </summary>
    internal static class HandbookPerformancePatches
    {
        private static ICoreClientAPI capi;

        internal static void Apply(Harmony harmony, ICoreClientAPI api)
        {
            if (harmony == null || api == null)
            {
                return;
            }

            capi = api;

            if (api.ModLoader?.IsModEnabled(VanillaHandbookFixes.BetterHandbookModId) == true)
            {
                api.Logger?.Notification("[Enhanced Handbook] BetterHandbook is installed; using its fast reopen, slideshow scrolling and recipe index instead of ours.");
                return;
            }

            TryPatch(harmony, AccessTools.Method(typeof(GuiDialogHandbook), nameof(GuiDialogHandbook.OnGuiOpened)),
                prefix: new HarmonyMethod(typeof(FastReopen), nameof(FastReopen.Prefix)),
                postfix: new HarmonyMethod(typeof(FastReopen), nameof(FastReopen.Postfix)));

            TryPatch(harmony, AccessTools.Method(typeof(GuiDialogHandbook), "loadEntries"),
                prefix: new HarmonyMethod(typeof(HandbookPerformancePatches), nameof(LoadEntriesPrefix)));

            TryPatch(harmony, AccessTools.Method(typeof(GuiDialogHandbook), "LoadPages_Async"),
                postfix: new HarmonyMethod(typeof(HandbookPerformancePatches), nameof(LoadPagesPostfix)));

            TryPatch(harmony, AccessTools.Method(typeof(GuiElement), nameof(GuiElement.OnMouseWheel)),
                prefix: new HarmonyMethod(typeof(SlideshowScroll), nameof(SlideshowScroll.Prefix)));

            if (CreatedByRecipeIndex.CanPatch)
            {
                TryPatch(harmony, AccessTools.Method(typeof(CollectibleBehaviorHandbookTextAndExtraInfo), nameof(CollectibleBehaviorHandbookTextAndExtraInfo.GetHandbookInfo)),
                    prefix: new HarmonyMethod(typeof(CreatedByRecipeIndex), nameof(CreatedByRecipeIndex.GetHandbookInfoPrefix)),
                    finalizer: new HarmonyMethod(typeof(CreatedByRecipeIndex), nameof(CreatedByRecipeIndex.GetHandbookInfoFinalizer)));

                TryPatch(harmony, AccessTools.Method(typeof(CollectibleBehaviorHandbookTextAndExtraInfo), "addCreatedByInfo"),
                    transpiler: new HarmonyMethod(typeof(CreatedByRecipeIndex), nameof(CreatedByRecipeIndex.AddCreatedByInfoTranspiler)));
            }
        }

        internal static void ClearCaches()
        {
            CreatedByRecipeIndex.Clear();
        }

        internal static void Reset()
        {
            CreatedByRecipeIndex.Clear();
            capi = null;
        }

        private static void TryPatch(Harmony harmony, MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            string patchName = (prefix ?? postfix ?? transpiler ?? finalizer)?.method?.Name ?? "<unknown patch>";
            if (original == null)
            {
                capi?.Logger?.Warning("[Enhanced Handbook] Skipping {0}: game method not found.", patchName);
                return;
            }

            try
            {
                harmony.Patch(original, prefix: prefix, postfix: postfix, transpiler: transpiler, finalizer: finalizer);
            }
            catch (Exception ex)
            {
                capi?.Logger?.Error("[Enhanced Handbook] Failed to apply {0} to {1}.{2}: {3}", patchName, original.DeclaringType?.Name, original.Name, ex);
            }
        }

        public static void LoadEntriesPrefix(GuiDialogHandbook __instance)
        {
            FastReopen.Invalidate(__instance);
            CreatedByRecipeIndex.Clear();
        }

        public static void LoadPagesPostfix(GuiDialogHandbook __instance)
        {
            FastReopen.Invalidate(__instance);
        }

        /// <summary>
        /// Vanilla rebuilds the entire overview composer (tabs, list, buttons, and all of our own
        /// additions) every time the handbook opens. After the first successful open we keep that
        /// composer and only refresh the list. Anything that could change the tabs (category
        /// rebuild, config reload, page reload, or a new composer) sends us back to the vanilla path.
        /// </summary>
        internal static class FastReopen
        {
            private static readonly ConditionalWeakTable<GuiDialogHandbook, WarmState> WarmByDialog = new();

            private static readonly AccessTools.FieldRef<GuiDialogHandbook, GuiComposer> OverviewGui =
                SafeFieldRef<GuiDialogHandbook, GuiComposer>("overviewGui");

            private static readonly AccessTools.FieldRef<GuiDialogHandbook, bool> LoadingPagesAsync =
                SafeFieldRef<GuiDialogHandbook, bool>("loadingPagesAsync");

            private static readonly AccessTools.FieldRef<GuiDialogHandbook, Stack<BrowseHistoryElement>> BrowseHistory =
                SafeFieldRef<GuiDialogHandbook, Stack<BrowseHistoryElement>>("browseHistory");

            private static bool failureLogged;

            internal static void Invalidate(GuiDialogHandbook dialog)
            {
                if (dialog != null)
                {
                    WarmByDialog.Remove(dialog);
                }
            }

            public static bool Prefix(GuiDialogHandbook __instance)
            {
                try
                {
                    if (!CanReuse(__instance, out GuiComposer overviewGui))
                    {
                        return true;
                    }

                    if (BrowseHistory(__instance) is not { Count: > 0 })
                    {
                        __instance.SingleComposer = overviewGui;
                    }

                    ResetOverviewScroll(overviewGui);
                    __instance.FilterItems();

                    if (HandbookCategoryManager.DragAndDropEnabled)
                    {
                        // Same call our initOverviewGui postfix makes; restores any pending drag scroll.
                        HandbookPageDragManager.RegisterOverview(__instance, overviewGui);
                    }

                    GuiElementTextInput searchField = overviewGui.GetTextInput("searchField");
                    if (searchField != null)
                    {
                        overviewGui.FocusElement(searchField.TabIndex);
                    }

                    if (capi.IsSinglePlayer && !capi.OpenedToLan && !capi.Settings.Bool["noHandbookPause"])
                    {
                        capi.PauseGame(true);
                    }

                    return false;
                }
                catch (Exception ex)
                {
                    Invalidate(__instance);
                    if (!failureLogged)
                    {
                        failureLogged = true;
                        capi?.Logger?.Error("[Enhanced Handbook] Fast reopen failed; opening the handbook normally instead: {0}", ex);
                    }

                    return true;
                }
            }

            public static void Postfix(GuiDialogHandbook __instance)
            {
                try
                {
                    if (__instance == null || OverviewGui == null || LoadingPagesAsync == null)
                    {
                        return;
                    }

                    GuiComposer overviewGui = OverviewGui(__instance);
                    if (overviewGui == null || LoadingPagesAsync(__instance) || HandbookCategoryManager.CategoriesNeedRebuild)
                    {
                        Invalidate(__instance);
                        return;
                    }

                    WarmState state = WarmByDialog.GetOrCreateValue(__instance);
                    state.Composer = overviewGui;
                    state.LayoutVersion = HandbookCategoryManager.OverviewLayoutVersion;
                }
                catch (Exception)
                {
                    Invalidate(__instance);
                }
            }

            private static bool CanReuse(GuiDialogHandbook dialog, out GuiComposer overviewGui)
            {
                overviewGui = null;

                if (dialog == null || capi == null || !HandbookCategoryManager.FastReopenEnabled)
                {
                    return false;
                }

                if (OverviewGui == null || LoadingPagesAsync == null || BrowseHistory == null)
                {
                    return false;
                }

                if (LoadingPagesAsync(dialog) || HandbookCategoryManager.CategoriesNeedRebuild)
                {
                    return false;
                }

                if (!WarmByDialog.TryGetValue(dialog, out WarmState state))
                {
                    return false;
                }

                overviewGui = OverviewGui(dialog);
                if (overviewGui == null
                    || !ReferenceEquals(overviewGui, state.Composer)
                    || state.LayoutVersion != HandbookCategoryManager.OverviewLayoutVersion)
                {
                    overviewGui = null;
                    return false;
                }

                return true;
            }

            private static void ResetOverviewScroll(GuiComposer overviewGui)
            {
                GuiElementScrollbar scrollbar = overviewGui.GetScrollbar("scrollbar");
                if (scrollbar != null)
                {
                    scrollbar.CurrentYPosition = 0;
                }

                GuiElementFlatList stacklist = overviewGui.GetFlatList("stacklist");
                if (stacklist?.insideBounds != null)
                {
                    stacklist.insideBounds.fixedY = 3;
                    stacklist.insideBounds.CalcWorldBounds();
                }
            }

            private sealed class WarmState
            {
                public GuiComposer Composer;
                public int LayoutVersion;
            }
        }

        /// <summary>
        /// Mouse wheel over a handbook slideshow (an item cycling through variants, or a grid
        /// recipe) steps through it instead of waiting for the timer. Over a crafting grid cell
        /// with several ingredient variants it cycles that cell; elsewhere on the grid it switches
        /// between recipes.
        /// </summary>
        internal static class SlideshowScroll
        {
            private static readonly FieldInfo ItemIndexField = AccessTools.Field(typeof(SlideshowItemstackTextComponent), "curItemIndex");
            private static readonly FieldInfo ItemSecondsVisibleField = AccessTools.Field(typeof(SlideshowItemstackTextComponent), "secondsVisible");
            private static readonly FieldInfo GridIndexField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "currentItemIndex");
            private static readonly FieldInfo GridSecondCounterField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "secondCounter");
            private static readonly FieldInfo GridSecondsVisibleField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "secondsVisible");
            private static readonly FieldInfo GridSizeField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "size");
            private static readonly FieldInfo GridVariantSequenceField = AccessTools.Field(typeof(SlideshowGridRecipeTextComponent), "variantDisplaySequence");

            private static bool failureLogged;

            public static void Prefix(GuiElement __instance, ICoreClientAPI api, MouseWheelEventArgs args)
            {
                if (__instance is not GuiElementRichtext richtext || args == null || args.IsHandled || api == null)
                {
                    return;
                }

                if (!HandbookCategoryManager.SlideshowScrollEnabled)
                {
                    return;
                }

                try
                {
                    if (!richtext.IsPositionInside(api.Input.MouseX, api.Input.MouseY))
                    {
                        return;
                    }

                    int direction = Math.Sign(args.deltaPrecise);
                    if (direction == 0)
                    {
                        direction = Math.Sign(args.delta);
                    }

                    if (direction == 0)
                    {
                        return;
                    }

                    int relX = (int)(api.Input.MouseX - richtext.Bounds.absX);
                    int relY = (int)(api.Input.MouseY - richtext.Bounds.absY);

                    RichTextComponentBase[] components = richtext.Components;
                    if (components == null)
                    {
                        return;
                    }

                    for (int i = 0; i < components.Length; i++)
                    {
                        RichTextComponentBase component = components[i];
                        if (!PointInsideComponent(component, relX, relY))
                        {
                            continue;
                        }

                        if (TryScrollComponent(component, relX, relY, direction))
                        {
                            args.SetHandled();
                            return;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!failureLogged)
                    {
                        failureLogged = true;
                        api.Logger?.Warning("[Enhanced Handbook] Slideshow scrolling failed and will be skipped: {0}", ex);
                    }
                }
            }

            private static bool TryScrollComponent(RichTextComponentBase component, int relX, int relY, int direction)
            {
                return component switch
                {
                    SlideshowItemstackTextComponent itemstackComponent => ScrollItemstackComponent(itemstackComponent, direction),
                    SlideshowGridRecipeTextComponent gridComponent => ScrollGridRecipeComponent(gridComponent, relX, relY, direction),
                    _ => false
                };
            }

            private static bool ScrollItemstackComponent(SlideshowItemstackTextComponent component, int direction)
            {
                if (component.Itemstacks == null || component.Itemstacks.Length <= 1 || ItemIndexField == null)
                {
                    return false;
                }

                int currentIndex = (int)ItemIndexField.GetValue(component);
                ItemIndexField.SetValue(component, Mod(currentIndex + direction, component.Itemstacks.Length));
                ItemSecondsVisibleField?.SetValue(component, 1f);
                return true;
            }

            private static bool ScrollGridRecipeComponent(SlideshowGridRecipeTextComponent component, int relX, int relY, int direction)
            {
                GridRecipeAndUnnamedIngredients[] recipes = component.GridRecipesAndUnnamedIngredients;
                if (recipes == null || recipes.Length == 0 || GridIndexField == null)
                {
                    return false;
                }

                int currentIndex = Mod((int)GridIndexField.GetValue(component), recipes.Length);

                if (TryScrollHoveredIngredientVariant(component, recipes[currentIndex], relX, relY, direction))
                {
                    GridSecondsVisibleField?.SetValue(component, 1f);
                    return true;
                }

                if (recipes.Length <= 1)
                {
                    return false;
                }

                GridIndexField.SetValue(component, Mod(currentIndex + direction, recipes.Length));
                GridSecondsVisibleField?.SetValue(component, 1f);
                return true;
            }

            private static bool TryScrollHoveredIngredientVariant(
                SlideshowGridRecipeTextComponent component,
                GridRecipeAndUnnamedIngredients recipeAndIngredients,
                int relX,
                int relY,
                int direction)
            {
                if (recipeAndIngredients?.Recipe == null || recipeAndIngredients.UnnamedIngredients == null)
                {
                    return false;
                }

                if (GridSizeField == null || GridSecondCounterField == null || GridVariantSequenceField == null)
                {
                    return false;
                }

                if (component.BoundsPerLine == null || component.BoundsPerLine.Length == 0)
                {
                    return false;
                }

                LineRectangled bounds = component.BoundsPerLine[0];
                double size = (double)GridSizeField.GetValue(component);
                double cellPitch = size + GuiElement.scaled(3.0);
                if (cellPitch <= 0)
                {
                    return false;
                }

                int cellX = (int)((relX - bounds.X) / cellPitch);
                int cellY = (int)((relY - bounds.Y) / cellPitch);
                if (cellX < 0 || cellX >= 3 || cellY < 0 || cellY >= 3)
                {
                    return false;
                }

                double localX = relX - bounds.X - cellX * cellPitch;
                double localY = relY - bounds.Y - cellY * cellPitch;
                if (localX < 0 || localX >= size || localY < 0 || localY >= size)
                {
                    return false;
                }

                GridRecipe recipe = recipeAndIngredients.Recipe;
                if (recipe.ResolvedIngredients == null)
                {
                    return false;
                }

                int ingredientIndex = recipe.GetGridIndex(cellY, cellX, recipe.ResolvedIngredients, recipe.Width);
                if (!recipeAndIngredients.UnnamedIngredients.TryGetValue(ingredientIndex, out ItemStack[] variants) || variants == null || variants.Length <= 1)
                {
                    return false;
                }

                int secondCounter = (int)GridSecondCounterField.GetValue(component);
                if (GridVariantSequenceField.GetValue(null) is not int[][,] variantDisplaySequence || variantDisplaySequence.Length == 0)
                {
                    return false;
                }

                int[,] displayFrame = variantDisplaySequence[Mod(secondCounter, variantDisplaySequence.Length)];
                if (displayFrame == null || cellX >= displayFrame.GetLength(0) || cellY >= displayFrame.GetLength(1))
                {
                    return false;
                }

                int currentVariant = Mod(displayFrame[cellX, cellY], variants.Length);
                displayFrame[cellX, cellY] = Mod(currentVariant + direction, variants.Length);
                return true;
            }

            private static bool PointInsideComponent(RichTextComponentBase component, int relX, int relY)
            {
                if (component?.BoundsPerLine == null)
                {
                    return false;
                }

                for (int i = 0; i < component.BoundsPerLine.Length; i++)
                {
                    if (component.BoundsPerLine[i].PointInside(relX, relY))
                    {
                        return true;
                    }
                }

                return false;
            }

            private static int Mod(int value, int divisor)
            {
                int result = value % divisor;
                return result < 0 ? result + divisor : result;
            }
        }

        /// <summary>
        /// Vanilla builds a page's "Created by" section by walking every grid recipe in the game.
        /// We index grid recipes once by output (and by returned stack) and, while a page is being
        /// built, hand addCreatedByInfo only the recipes that can possibly match.
        /// </summary>
        internal static class CreatedByRecipeIndex
        {
            private static readonly MethodInfo GridRecipesGetter = AccessTools.PropertyGetter(typeof(IWorldAccessor), nameof(IWorldAccessor.GridRecipes));
            private static readonly MethodInfo FilteredGridRecipesMethod = AccessTools.Method(typeof(CreatedByRecipeIndex), nameof(GetFilteredGridRecipes));
            private static readonly List<GridRecipe> EmptyRecipes = new(0);
            private static readonly object BuildLock = new();

            [ThreadStatic]
            private static List<GridRecipe> activeRecipes;

            private static volatile bool built;
            private static Dictionary<int, List<GridRecipe>> recipesByOutputId = new();
            private static Dictionary<int, List<GridRecipe>> recipesByReturnedStackId = new();

            internal static bool CanPatch => GridRecipesGetter != null && FilteredGridRecipesMethod != null;

            internal static void Clear()
            {
                lock (BuildLock)
                {
                    built = false;
                    recipesByOutputId = new Dictionary<int, List<GridRecipe>>();
                    recipesByReturnedStackId = new Dictionary<int, List<GridRecipe>>();
                }

                activeRecipes = null;
            }

            public static void GetHandbookInfoPrefix(ItemSlot inSlot, ICoreClientAPI capi)
            {
                activeRecipes = null;

                if (!HandbookCategoryManager.CreatedByRecipeIndexEnabled)
                {
                    return;
                }

                try
                {
                    if (inSlot?.Itemstack?.Collectible == null || capi?.World?.GridRecipes == null)
                    {
                        return;
                    }

                    EnsureBuilt(capi);

                    int collectibleId = inSlot.Itemstack.Collectible.Id;
                    recipesByOutputId.TryGetValue(collectibleId, out List<GridRecipe> outputRecipes);
                    recipesByReturnedStackId.TryGetValue(collectibleId, out List<GridRecipe> returnedRecipes);

                    if (outputRecipes == null && returnedRecipes == null)
                    {
                        activeRecipes = EmptyRecipes;
                    }
                    else if (outputRecipes == null)
                    {
                        activeRecipes = returnedRecipes;
                    }
                    else if (returnedRecipes == null)
                    {
                        activeRecipes = outputRecipes;
                    }
                    else
                    {
                        List<GridRecipe> combined = new(outputRecipes.Count + returnedRecipes.Count);
                        HashSet<GridRecipe> seen = new();
                        foreach (GridRecipe recipe in outputRecipes)
                        {
                            if (seen.Add(recipe)) combined.Add(recipe);
                        }

                        foreach (GridRecipe recipe in returnedRecipes)
                        {
                            if (seen.Add(recipe)) combined.Add(recipe);
                        }

                        activeRecipes = combined;
                    }
                }
                catch (Exception ex)
                {
                    // Fall back to the full recipe list for this page.
                    activeRecipes = null;
                    capi?.Logger?.Warning("[Enhanced Handbook] Created-by recipe index failed; using the full recipe list: {0}", ex.Message);
                }
            }

            public static Exception GetHandbookInfoFinalizer(Exception __exception)
            {
                activeRecipes = null;
                return __exception;
            }

            /// <summary>Replaces <c>world.GridRecipes</c> inside addCreatedByInfo.</summary>
            public static List<GridRecipe> GetFilteredGridRecipes(IWorldAccessor world)
            {
                return activeRecipes ?? world?.GridRecipes ?? EmptyRecipes;
            }

            public static IEnumerable<CodeInstruction> AddCreatedByInfoTranspiler(IEnumerable<CodeInstruction> instructions)
            {
                bool patched = false;
                foreach (CodeInstruction instruction in instructions)
                {
                    if (!patched && instruction.Calls(GridRecipesGetter))
                    {
                        patched = true;
                        // The world instance is already on the stack; the static replacement consumes it.
                        var replacement = new CodeInstruction(OpCodes.Call, FilteredGridRecipesMethod);
                        replacement.labels.AddRange(instruction.labels);
                        replacement.blocks.AddRange(instruction.blocks);
                        yield return replacement;
                        continue;
                    }

                    yield return instruction;
                }
            }

            private static void EnsureBuilt(ICoreClientAPI capi)
            {
                if (built)
                {
                    return;
                }

                lock (BuildLock)
                {
                    if (built)
                    {
                        return;
                    }

                    Dictionary<int, List<GridRecipe>> outputIndex = new();
                    Dictionary<int, List<GridRecipe>> returnedIndex = new();

                    foreach (GridRecipe recipe in capi.World.GridRecipes)
                    {
                        if (recipe == null || !recipe.ShowInCreatedBy)
                        {
                            continue;
                        }

                        ItemStack outputStack = recipe.Output?.ResolvedItemStack;
                        if (outputStack?.Collectible != null)
                        {
                            Add(outputIndex, outputStack.Collectible.Id, recipe);
                        }

                        CraftingRecipeIngredient[] ingredients = recipe.ResolvedIngredients;
                        if (ingredients == null)
                        {
                            continue;
                        }

                        for (int i = 0; i < ingredients.Length; i++)
                        {
                            ItemStack returnedStack = ingredients[i]?.ReturnedStack?.ResolvedItemStack;
                            if (returnedStack?.Collectible != null)
                            {
                                Add(returnedIndex, returnedStack.Collectible.Id, recipe);
                            }
                        }
                    }

                    recipesByOutputId = outputIndex;
                    recipesByReturnedStackId = returnedIndex;
                    built = true;
                }
            }

            private static void Add(Dictionary<int, List<GridRecipe>> index, int collectibleId, GridRecipe recipe)
            {
                if (!index.TryGetValue(collectibleId, out List<GridRecipe> recipes))
                {
                    recipes = new List<GridRecipe>(4);
                    index[collectibleId] = recipes;
                }

                if (recipes.Count == 0 || recipes[recipes.Count - 1] != recipe)
                {
                    recipes.Add(recipe);
                }
            }
        }

        private static AccessTools.FieldRef<TObject, TField> SafeFieldRef<TObject, TField>(string fieldName) where TObject : class
        {
            try
            {
                return AccessTools.FieldRefAccess<TObject, TField>(fieldName);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
