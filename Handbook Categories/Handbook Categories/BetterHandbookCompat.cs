using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Compatibility layer for the BetterHandbook mod (modid "betterhandbook").
    ///
    /// BetterHandbook replaces the handbook overview filtering with its own cached/lazy
    /// filter (HandbookCache.HandbookFilterCachePatch.ApplyFilter). It reaches that filter
    /// from several entry points (FilterItems, FilterItemsBySearchText, OnTabClicked,
    /// OnGuiOpened fast reopen, its Mods list) and most of them skip vanilla FilterItems
    /// entirely, so Enhanced Handbook's own FilterItems prefix never runs and custom
    /// category tabs show empty lists.
    ///
    /// Instead of fighting over every vanilla entry point, we hook BetterHandbook's single
    /// choke point:
    /// - ApplyFilter: Enhanced Handbook filters first. If it owns the current category
    ///   (custom categories, groups, Everything with enhanced search) BetterHandbook's filter is skipped.
    ///   If Enhanced Handbook declines (BetterHandbook's own Mods/Bookmarks tabs, or
    ///   vanilla tabs while "original search" is on) BetterHandbook keeps its caching,
    ///   lazy loading and variant grouping.
    /// - LoadMoreIfNeeded / AppendMoreResults: BetterHandbook's lazy "load more on scroll"
    ///   would otherwise append its stale cached rows into an Enhanced Handbook list.
    ///
    /// Its bookmark button is mirrored into Enhanced Handbook's Bookmarks tab (BetterHandbookBookmarkSync).
    /// Everything else BetterHandbook does (Uses/Auto Fill/Bookmark/Lock buttons, recipe
    /// overlays, slideshow scrolling, Mods and Bookmarks tabs) coexists without changes.
    /// If BetterHandbook's internals change and the hooks cannot be found, we log a
    /// warning explaining which BetterHandbook config options to turn off instead.
    /// </summary>
    internal static class BetterHandbookCompat
    {
        internal const string BetterHandbookModId = "betterhandbook";

        /// <summary>
        /// Every category code BetterHandbook owns starts with this prefix
        /// ("betterhandbook:mods", "betterhandbook:mod:&lt;domain&gt;", "betterhandbook:bookmarks").
        /// </summary>
        internal const string BetterHandbookCategoryPrefix = "betterhandbook:";

        private const string FilterCacheTypeName = "HandbookCache.HandbookFilterCachePatch";
        private const string ModCategoryListItemTypeName = "HandbookCache.ModCategoryListItem";

        private static readonly FieldInfo ShownPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "shownHandbookPages");

        // Tracks, per handbook dialog, whether Enhanced Handbook produced the list that is currently shown.
        private static readonly ConditionalWeakTable<GuiDialogHandbook, StrongBox<bool>> OwnedByEnhancedHandbook =
            new ConditionalWeakTable<GuiDialogHandbook, StrongBox<bool>>();

        internal static bool IsActive { get; private set; }

        internal static bool IsBetterHandbookInstalled(ICoreAPI api)
        {
            try
            {
                return api?.ModLoader?.IsModEnabled(BetterHandbookModId) == true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool IsBetterHandbookCategory(string categoryCode)
        {
            return categoryCode != null
                && categoryCode.StartsWith(BetterHandbookCategoryPrefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static void Apply(ICoreClientAPI api, Harmony harmony)
        {
            IsActive = false;

            if (api == null || harmony == null || !IsBetterHandbookInstalled(api))
            {
                return;
            }

            // Independent of the filter hooks below, so bookmarks still sync if those can't be found.
            BetterHandbookBookmarkSync.Apply(api, harmony, typeName => FindBetterHandbookType(api, typeName));

            try
            {
                Type filterCacheType = FindBetterHandbookType(api, FilterCacheTypeName);
                MethodInfo applyFilter = filterCacheType == null ? null : AccessTools.Method(filterCacheType, "ApplyFilter", new[] { typeof(GuiDialogHandbook) });

                if (applyFilter == null)
                {
                    api.Logger.Warning(
                        "[Enhanced Handbook] BetterHandbook detected, but its handbook filter could not be found (BetterHandbook version changed?). "
                        + "Custom category tabs may show empty lists. As a workaround set \"EnableHandbookPerformanceOptimizations\" and "
                        + "\"EnableVariantGrouping\" to false in ModConfig/betterhandbook.json.");
                    return;
                }

                harmony.Patch(applyFilter,
                    prefix: new HarmonyMethod(typeof(BetterHandbookCompat), nameof(ApplyFilterPrefix)) { priority = Priority.First });

                MethodInfo loadMore = AccessTools.Method(filterCacheType, "LoadMoreIfNeeded", new[] { typeof(GuiDialogHandbook), typeof(float) });
                if (loadMore != null)
                {
                    harmony.Patch(loadMore,
                        prefix: new HarmonyMethod(typeof(BetterHandbookCompat), nameof(LazyLoadPrefix)) { priority = Priority.First });
                }

                MethodInfo appendMore = AccessTools.Method(filterCacheType, "AppendMoreResults", new[] { typeof(GuiDialogHandbook) });
                if (appendMore != null)
                {
                    harmony.Patch(appendMore,
                        prefix: new HarmonyMethod(typeof(BetterHandbookCompat), nameof(LazyLoadPrefix)) { priority = Priority.First });
                }

                IsActive = true;
                api.Logger.Notification(
                    "[Enhanced Handbook] BetterHandbook detected: compatibility mode enabled. Enhanced Handbook filters its own category tabs; "
                    + "BetterHandbook keeps its Mods/Bookmarks tabs, detail page buttons, recipe overlays and caching for vanilla tabs.");
            }
            catch (Exception ex)
            {
                api.Logger.Error("[Enhanced Handbook] Failed to apply BetterHandbook compatibility patches: {0}", ex);
            }
        }

        internal static void Reset()
        {
            IsActive = false;
            BetterHandbookBookmarkSync.Reset();
        }

        /// <summary>
        /// Runs before BetterHandbook's ApplyFilter. Returning false skips BetterHandbook's filter
        /// because Enhanced Handbook already filled the list.
        /// </summary>
        public static bool ApplyFilterPrefix(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return true;
            }

            try
            {
                if (IsBetterHandbookCategory(dialog.currentCatgoryCode))
                {
                    SetOwner(dialog, false);
                    return true;
                }

                List<IFlatListItem> shownPages = ShownPagesField?.GetValue(dialog) as List<IFlatListItem>;
                List<IFlatListItem> previousRows = shownPages != null ? new List<IFlatListItem>(shownPages) : null;

                bool enhancedHandbookDeclined = HandbookCategoryPatches.FilterItemsPrefix(dialog);
                if (enhancedHandbookDeclined)
                {
                    SetOwner(dialog, false);
                    return true;
                }

                SetOwner(dialog, true);
                DisposeBetterHandbookRows(previousRows, shownPages);
                return false;
            }
            catch (Exception ex)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Warning(
                    "[Enhanced Handbook] BetterHandbook compatibility filter failed; falling back to BetterHandbook's filter: {0}", ex);
                SetOwner(dialog, false);
                return true;
            }
        }

        /// <summary>
        /// Stops BetterHandbook from appending its cached rows when the shown list belongs to Enhanced Handbook.
        /// </summary>
        public static bool LazyLoadPrefix(GuiDialogHandbook dialog)
        {
            return !IsOwnedByEnhancedHandbook(dialog);
        }

        internal static bool IsOwnedByEnhancedHandbook(GuiDialogHandbook dialog)
        {
            return dialog != null
                && OwnedByEnhancedHandbook.TryGetValue(dialog, out StrongBox<bool> owned)
                && owned.Value;
        }

        private static void SetOwner(GuiDialogHandbook dialog, bool enhancedHandbookOwnsList)
        {
            OwnedByEnhancedHandbook.GetOrCreateValue(dialog).Value = enhancedHandbookOwnsList;
        }

        /// <summary>
        /// BetterHandbook's Mods list rows own a text texture that BetterHandbook disposes itself
        /// when it rebuilds the list. When Enhanced Handbook replaces that list instead, dispose them here.
        /// </summary>
        private static void DisposeBetterHandbookRows(List<IFlatListItem> previousRows, List<IFlatListItem> currentRows)
        {
            if (previousRows == null || previousRows.Count == 0)
            {
                return;
            }

            foreach (IFlatListItem row in previousRows)
            {
                if (row == null || row.GetType().FullName != ModCategoryListItemTypeName)
                {
                    continue;
                }

                if (currentRows != null && currentRows.Contains(row))
                {
                    continue;
                }

                try
                {
                    row.Dispose();
                }
                catch
                {
                    // Disposing a texture twice must never break filtering.
                }
            }
        }

        private static Type FindBetterHandbookType(ICoreAPI api, string fullName)
        {
            Mod mod = api.ModLoader.GetMod(BetterHandbookModId);
            if (mod?.Systems != null)
            {
                foreach (ModSystem system in mod.Systems)
                {
                    Type type = system?.GetType().Assembly.GetType(fullName, false);
                    if (type != null)
                    {
                        return type;
                    }
                }
            }

            return AccessTools.TypeByName(fullName);
        }
    }
}
