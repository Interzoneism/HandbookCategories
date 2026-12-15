using System;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Public entry point for other client mods that have their own bookmark or favorite button and
    /// want it to show up in Enhanced Handbook's Bookmarks tab.
    ///
    /// Call from the client main thread. Without a compile-time reference, use reflection, e.g.
    /// <c>AccessTools.TypeByName("Enhanced_Handbook.EnhancedHandbookBookmarks")</c>, after checking
    /// <c>api.ModLoader.IsModEnabled("enhancedhandbook")</c>.
    /// Page codes are handbook page codes (GuiHandbookPage.PageCode). Every method returns false
    /// when the player has no Bookmarks tab (renamed or deleted it).
    /// </summary>
    public static class EnhancedHandbookBookmarks
    {
        /// <summary>True when the Bookmarks tab exists in the player's config.</summary>
        public static bool HasBookmarksTab()
        {
            return Guard(() => HandbookCategoryManager.BookmarksCategoryExists());
        }

        public static bool IsBookmarked(string pageCode)
        {
            return Guard(() => HandbookCategoryManager.IsPageCodeBookmarked(pageCode));
        }

        /// <summary>Adds the page to the Bookmarks tab. Returns true when it was added.</summary>
        public static bool AddBookmark(string pageCode)
        {
            return Guard(() => HandbookCategoryManager.TryAddBookmarks(new[] { pageCode }));
        }

        /// <summary>Removes the page from the Bookmarks tab. Returns true when it was removed.</summary>
        public static bool RemoveBookmark(string pageCode)
        {
            return Guard(() => HandbookCategoryManager.TryRemoveBookmarks(new[] { pageCode }));
        }

        /// <summary>Adds the handbook page of an item or block stack.</summary>
        public static bool AddBookmark(ItemStack stack)
        {
            return stack?.Collectible != null && AddBookmark(GuiHandbookItemStackPage.PageCodeForStack(stack));
        }

        /// <summary>Removes the handbook page of an item or block stack.</summary>
        public static bool RemoveBookmark(ItemStack stack)
        {
            return stack?.Collectible != null && RemoveBookmark(GuiHandbookItemStackPage.PageCodeForStack(stack));
        }

        private static bool Guard(Func<bool> action)
        {
            if (HandbookCategoryManager.ClientApi == null)
            {
                return false;
            }

            try
            {
                return action();
            }
            catch (Exception ex)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Warning("[Enhanced Handbook] Bookmark API call failed: {0}", ex);
                return false;
            }
        }
    }
}
