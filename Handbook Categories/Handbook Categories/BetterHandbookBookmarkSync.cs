using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Mirrors BetterHandbook's bookmarks (its star button on detail pages) into Enhanced Handbook's
    /// Bookmarks tab. One way: BetterHandbook drives, Enhanced Handbook follows.
    ///
    /// - At startup, reads ModConfig/betterhandbook-bookmarks.json and compares it with the codes we
    ///   mirrored last time (config "syncedBetterHandbookBookmarks"): new ones are added to our tab,
    ///   ones that were unstarred in BetterHandbook are removed. Pages the player removed from our tab
    ///   by hand stay removed, because they are still in the synced list.
    /// - While playing, a postfix on HandbookCache.HandbookBookmarks.Toggle adds or removes the page.
    ///
    /// BetterHandbook (Garward/VintageStoryModding) is MIT licensed, (c) garward.
    /// </summary>
    internal static class BetterHandbookBookmarkSync
    {
        private const string BookmarksTypeName = "HandbookCache.HandbookBookmarks";
        private const string BookmarksFileName = "betterhandbook-bookmarks.json";

        private static MethodInfo isBookmarkedMethod;
        private static MethodInfo ensureLoadedMethod;

        internal static void Apply(ICoreClientAPI api, Harmony harmony, Func<string, Type> findType)
        {
            if (api == null || harmony == null)
            {
                return;
            }

            try
            {
                SyncFromFile(api);
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[Enhanced Handbook] Could not import BetterHandbook bookmarks: {0}", ex);
            }

            try
            {
                Type bookmarksType = findType?.Invoke(BookmarksTypeName);
                MethodInfo toggle = bookmarksType == null
                    ? null
                    : AccessTools.Method(bookmarksType, "Toggle", new[] { typeof(GuiHandbookPage), typeof(ICoreClientAPI) });
                isBookmarkedMethod = bookmarksType == null
                    ? null
                    : AccessTools.Method(bookmarksType, "IsBookmarked", new[] { typeof(GuiHandbookPage) });
                ensureLoadedMethod = bookmarksType == null
                    ? null
                    : AccessTools.Method(bookmarksType, "EnsureLoaded", new[] { typeof(ICoreClientAPI) });

                if (toggle == null || toggle.ReturnType != typeof(bool) || isBookmarkedMethod == null)
                {
                    api.Logger.Warning(
                        "[Enhanced Handbook] BetterHandbook's bookmark button could not be found (BetterHandbook version changed?). "
                        + "Its bookmarks are imported at startup, but new ones only show up in the Bookmarks tab after a restart.");
                    return;
                }

                harmony.Patch(toggle,
                    prefix: new HarmonyMethod(typeof(BetterHandbookBookmarkSync), nameof(TogglePrefix)),
                    postfix: new HarmonyMethod(typeof(BetterHandbookBookmarkSync), nameof(TogglePostfix)));
            }
            catch (Exception ex)
            {
                api.Logger.Error("[Enhanced Handbook] Failed to hook BetterHandbook's bookmark button: {0}", ex);
            }
        }

        internal static void Reset()
        {
            isBookmarkedMethod = null;
            ensureLoadedMethod = null;
        }

        private static void SyncFromFile(ICoreClientAPI api)
        {
            BetterHandbookBookmarkStore store = api.LoadModConfig<BetterHandbookBookmarkStore>(BookmarksFileName);
            if (store == null)
            {
                // No file yet (or unreadable): leave our tab alone rather than treat it as "everything unstarred".
                return;
            }

            HashSet<string> current = Normalize(store.PageCodes);
            int addedCount = 0;
            int removedCount = 0;

            bool updated = HandbookCategoryManager.TryUpdateBookmarks(config =>
            {
                HashSet<string> synced = Normalize(config.SyncedBetterHandbookBookmarks);
                List<string> added = current.Where(code => !synced.Contains(code)).ToList();
                List<string> removed = synced.Where(code => !current.Contains(code)).ToList();
                if (added.Count == 0 && removed.Count == 0)
                {
                    return null;
                }

                addedCount = added.Count;
                removedCount = removed.Count;
                config.SyncedBetterHandbookBookmarks = current.OrderBy(code => code, StringComparer.Ordinal).ToList();
                return new HandbookCategoryManager.BookmarkChanges { Add = added, Remove = removed, ConfigChanged = true };
            });

            if (updated)
            {
                api.Logger.Notification(
                    "[Enhanced Handbook] Synced BetterHandbook bookmarks into the Bookmarks tab ({0} added, {1} removed).",
                    addedCount, removedCount);
            }
        }

        public static void TogglePrefix(GuiHandbookPage page, ICoreClientAPI api, out bool __state)
        {
            __state = false;
            try
            {
                ensureLoadedMethod?.Invoke(null, new object[] { api });
                __state = isBookmarkedMethod?.Invoke(null, new object[] { page }) is bool bookmarked && bookmarked;
            }
            catch
            {
                // Never break BetterHandbook's own button.
            }
        }

        public static void TogglePostfix(GuiHandbookPage page, bool __result, bool __state)
        {
            // Same state before and after: BetterHandbook's bookmarks are off, or the click did nothing.
            if (__result == __state || string.IsNullOrWhiteSpace(page?.PageCode))
            {
                return;
            }

            try
            {
                string code = page.PageCode.Trim().ToLowerInvariant();
                string[] codes = { code };

                HandbookCategoryManager.TryUpdateBookmarks(config =>
                {
                    config.SyncedBetterHandbookBookmarks ??= new List<string>();
                    int removedFromSynced = config.SyncedBetterHandbookBookmarks
                        .RemoveAll(existing => string.Equals(existing, code, StringComparison.OrdinalIgnoreCase));
                    if (__result)
                    {
                        config.SyncedBetterHandbookBookmarks.Add(code);
                    }

                    return new HandbookCategoryManager.BookmarkChanges
                    {
                        Add = __result ? codes : null,
                        Remove = __result ? null : codes,
                        ConfigChanged = __result ? removedFromSynced != 1 : removedFromSynced > 0
                    };
                });
            }
            catch (Exception ex)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Warning(
                    "[Enhanced Handbook] Could not mirror a BetterHandbook bookmark into the Bookmarks tab: {0}", ex);
            }
        }

        private static HashSet<string> Normalize(IEnumerable<string> codes)
        {
            HashSet<string> result = new(StringComparer.Ordinal);
            if (codes == null)
            {
                return result;
            }

            foreach (string code in codes)
            {
                if (!string.IsNullOrWhiteSpace(code))
                {
                    result.Add(code.Trim().ToLowerInvariant());
                }
            }

            return result;
        }

        /// <summary>Shape of BetterHandbook's ModConfig/betterhandbook-bookmarks.json (read only).</summary>
        private sealed class BetterHandbookBookmarkStore
        {
            public List<string> PageCodes { get; set; } = new();
        }
    }
}
