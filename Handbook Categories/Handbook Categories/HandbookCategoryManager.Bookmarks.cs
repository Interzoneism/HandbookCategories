using System;
using System.Collections.Generic;
using System.Linq;

namespace Enhanced_Handbook
{
    internal static partial class HandbookCategoryManager
    {
        /// <summary>Name of the default Bookmarks tab that other mods' bookmark buttons sync into.</summary>
        internal const string BookmarksCategoryName = "Bookmarks";

        internal static string BookmarksCategoryCode => GetCategoryCodeFromDisplayName(BookmarksCategoryName);

        internal static bool BookmarksCategoryExists()
        {
            return TryGetCategoryConfig(BookmarksCategoryCode, out _, out _);
        }

        internal static bool IsPageCodeBookmarked(string pageCode)
        {
            string normalized = NormalizePageCode(pageCode);
            if (string.IsNullOrEmpty(normalized)
                || !TryGetCategoryConfig(BookmarksCategoryCode, out _, out HandbookCategoryConfigEntry category))
            {
                return false;
            }

            string word = "=" + normalized;
            return category.MatchWords?.Any(existing => AreCategoryWordsEquivalent(existing, word)) == true;
        }

        /// <summary>Page codes to add to and remove from the Bookmarks tab, planned against the loaded config.</summary>
        internal sealed class BookmarkChanges
        {
            internal IEnumerable<string> Add { get; set; }

            internal IEnumerable<string> Remove { get; set; }

            /// <summary>True when the plan also changed other fields of the config, so it must be saved.</summary>
            internal bool ConfigChanged { get; set; }
        }

        internal static bool TryAddBookmarks(IEnumerable<string> pageCodes)
        {
            return TryUpdateBookmarks(_ => new BookmarkChanges { Add = pageCodes });
        }

        internal static bool TryRemoveBookmarks(IEnumerable<string> pageCodes)
        {
            return TryUpdateBookmarks(_ => new BookmarkChanges { Remove = pageCodes });
        }

        /// <summary>
        /// Adds and removes exact page codes in the Bookmarks tab with one config load, save and reload.
        /// <paramref name="plan"/> sees the loaded config, may change other fields of it, and says what to
        /// add and remove. Returns false when nothing changed or there is no Bookmarks tab.
        /// </summary>
        internal static bool TryUpdateBookmarks(Func<HandbookCategoriesConfig, BookmarkChanges> plan)
        {
            if (plan == null
                || !TryGetCategoryConfig(BookmarksCategoryCode, out HandbookCategoriesConfig config, out HandbookCategoryConfigEntry category))
            {
                return false;
            }

            BookmarkChanges changes = plan(config);
            if (changes == null)
            {
                return false;
            }

            IEnumerable<string> pageCodesToAdd = changes.Add;
            IEnumerable<string> pageCodesToRemove = changes.Remove;

            category.MatchWords ??= new List<string>();
            category.ForbiddenWords ??= new List<string>();

            bool changed = changes.ConfigChanged;

            if (pageCodesToAdd != null)
            {
                foreach (string pageCode in pageCodesToAdd)
                {
                    string normalized = NormalizePageCode(pageCode);
                    if (string.IsNullOrEmpty(normalized))
                    {
                        continue;
                    }

                    if (RemoveExactCodeWordEntries(category.ForbiddenWords, normalized))
                    {
                        changed = true;
                    }

                    string word = "=" + normalized;
                    if (!category.MatchWords.Any(existing => AreCategoryWordsEquivalent(existing, word)))
                    {
                        category.MatchWords.Add(word);
                        changed = true;
                    }
                }
            }

            if (pageCodesToRemove != null)
            {
                foreach (string pageCode in pageCodesToRemove)
                {
                    string normalized = NormalizePageCode(pageCode);
                    if (!string.IsNullOrEmpty(normalized) && RemoveExactCodeWordEntries(category.MatchWords, normalized))
                    {
                        changed = true;
                    }
                }
            }

            if (!changed)
            {
                return false;
            }

            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            ReloadConfiguration();
            return true;
        }
    }
}
