using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    internal static partial class HandbookCategoryManager
    {
        private static void PopulateEnglishTitleCache(IEnumerable<GuiHandbookPage> pages)
        {
            englishNormalizedTitleByPage.Clear();
            pageSearchDataCache.Clear();

            if (pages == null)
            {
                return;
            }

            string originalLocale = Lang.CurrentLocale;
            bool restoreLocale = !string.IsNullOrEmpty(originalLocale);
            bool alreadyEnglish = IsEnglishLocale(originalLocale);

            if (!alreadyEnglish)
            {
                Lang.ChangeLanguage(EnglishLocaleCode);
            }

            try
            {
                foreach (GuiHandbookPage page in pages)
                {
                    if (page == null)
                    {
                        continue;
                    }

                    string normalized = NormalizeTitle(GetRawTitle(page, allowCachedItemStackTitle: false));
                    if (!string.IsNullOrEmpty(normalized))
                    {
                        englishNormalizedTitleByPage[page] = normalized;
                    }
                }
            }
            finally
            {
                if (!alreadyEnglish)
                {
                    if (restoreLocale)
                    {
                        Lang.ChangeLanguage(originalLocale);
                    }
                    else
                    {
                        Lang.ChangeLanguage(EnglishLocaleCode);
                    }
                }

                // Titles may have been read in English while the locale was switched.
                pageSearchDataCache.Clear();
            }
        }

        private static T RunWithLocale<T>(string localeCode, Func<T> action)
        {
            if (string.IsNullOrEmpty(localeCode) || action == null)
            {
                return action != null ? action() : default;
            }

            string originalLocale = Lang.CurrentLocale;
            if (string.Equals(originalLocale, localeCode, StringComparison.OrdinalIgnoreCase))
            {
                return action();
            }

            Lang.ChangeLanguage(localeCode);

            try
            {
                return action();
            }
            finally
            {
                if (string.IsNullOrEmpty(originalLocale))
                {
                    Lang.ChangeLanguage(EnglishLocaleCode);
                }
                else
                {
                    Lang.ChangeLanguage(originalLocale);
                }
            }
        }

        private static bool ShouldUseEnglishFallbackForDefaultCategories()
        {
            return usingDefaultEnglishWordCategories && !IsEnglishLocale(Lang.CurrentLocale);
        }

        private static bool IsEnglishLocale(string locale)
        {
            if (string.IsNullOrEmpty(locale))
            {
                return true;
            }

            return string.Equals(locale, EnglishLocaleCode, StringComparison.OrdinalIgnoreCase);
        }

        private static Dictionary<string, string> GetLanguageEntries(string localeCode)
        {
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                return null;
            }

            if (!Lang.AvailableLanguages.TryGetValue(localeCode, out ITranslationService service))
            {
                return null;
            }

            return service
                .GetAllEntries()
                ?.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, string> BuildEnglishValueToKeyMap(Dictionary<string, string> englishEntries)
        {
            Dictionary<string, string> englishValueToKey = new(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, string> entry in englishEntries)
            {
                string value = entry.Value;

                if (string.IsNullOrWhiteSpace(value) || englishValueToKey.ContainsKey(value))
                {
                    continue;
                }

                englishValueToKey[value] = entry.Key;
            }

            return englishValueToKey;
        }

        private static HandbookCategoryConfigEntry ConvertCategoryToUserLanguage(
            HandbookCategoryConfigEntry category,
            Dictionary<string, string> englishValueToKey,
            Dictionary<string, string> userLanguageEntries)
        {
            if (category == null)
            {
                return category;
            }

            return new HandbookCategoryConfigEntry
            {
                Name = ConvertEnglishTextToUserLanguage(category.Name, englishValueToKey, userLanguageEntries),
                MatchWords = ConvertEnglishListToUserLanguage(category.MatchWords, englishValueToKey, userLanguageEntries),
                MatchTitleWords = ConvertEnglishListToUserLanguage(category.MatchTitleWords, englishValueToKey, userLanguageEntries),
                ForbiddenWords = ConvertEnglishListToUserLanguage(category.ForbiddenWords, englishValueToKey, userLanguageEntries),
                ForbiddenTitleWords = ConvertEnglishListToUserLanguage(category.ForbiddenTitleWords, englishValueToKey, userLanguageEntries),
                TabBackgroundColor = category.TabBackgroundColor
            };
        }

        private static List<string> ConvertEnglishListToUserLanguage(
            IEnumerable<string> englishList,
            Dictionary<string, string> englishValueToKey,
            Dictionary<string, string> userLanguageEntries)
        {
            if (englishList == null)
            {
                return new List<string>();
            }

            return englishList
                .Select(word => ConvertEnglishTextToUserLanguage(word, englishValueToKey, userLanguageEntries))
                .ToList();
        }

        private static string ConvertEnglishTextToUserLanguage(
            string englishText,
            Dictionary<string, string> englishValueToKey,
            Dictionary<string, string> userLanguageEntries)
        {
            if (string.IsNullOrWhiteSpace(englishText) || englishValueToKey == null || userLanguageEntries == null)
            {
                return englishText;
            }

            string trimmed = englishText.Trim();

            if (!englishValueToKey.TryGetValue(trimmed, out string translationKey))
            {
                return englishText;
            }

            if (userLanguageEntries.TryGetValue(translationKey, out string localized) && !string.IsNullOrWhiteSpace(localized))
            {
                return localized;
            }

            return englishText;
        }

        private readonly struct PageTitleData
        {
            internal PageTitleData(string normalizedPrimaryTitle, string localizedTitle)
            {
                NormalizedPrimaryTitle = normalizedPrimaryTitle ?? string.Empty;
                LocalizedTitle = localizedTitle ?? string.Empty;
            }

            internal string NormalizedPrimaryTitle { get; }

            internal string LocalizedTitle { get; }

            internal string SearchableContent
            {
                get
                {
                    if (string.IsNullOrEmpty(LocalizedTitle) || string.Equals(LocalizedTitle, NormalizedPrimaryTitle, StringComparison.Ordinal))
                    {
                        return NormalizedPrimaryTitle;
                    }

                    if (string.IsNullOrEmpty(NormalizedPrimaryTitle))
                    {
                        return LocalizedTitle;
                    }

                    return string.Concat(NormalizedPrimaryTitle, " ", LocalizedTitle);
                }
            }
        }

        internal static bool HasDefaultCategories(HandbookCategoriesConfig config)
        {
            if (config?.Categories == null)
            {
                return false;
            }

            return CategoriesMatchDefaults(config.Categories);
        }

        internal static List<HandbookCategoryConfigEntry> CreateDefaultCategoriesForUserLanguage()
        {
            List<HandbookCategoryConfigEntry> defaultCategories = HandbookCategoriesConfig.CreateDefaultCategories();

            if (IsEnglishLocale(Lang.CurrentLocale))
            {
                return defaultCategories;
            }

            Dictionary<string, string> englishEntries = GetLanguageEntries(EnglishLocaleCode);
            Dictionary<string, string> userEntries = GetLanguageEntries(Lang.CurrentLocale);

            if (englishEntries == null || englishEntries.Count == 0 || userEntries == null || userEntries.Count == 0)
            {
                return defaultCategories;
            }

            Dictionary<string, string> englishValueToKey = BuildEnglishValueToKeyMap(englishEntries);

            return defaultCategories
                .Select(entry => ConvertCategoryToUserLanguage(entry, englishValueToKey, userEntries))
                .ToList();
        }

        private static bool CategoriesMatchDefaults(IList<HandbookCategoryConfigEntry> categories)
        {
            List<HandbookCategoryConfigEntry> defaultCategories = HandbookCategoriesConfig.CreateDefaultCategories();

            return CategoriesMatch(categories, defaultCategories);
        }

        internal static bool CategoriesMatch(
            IList<HandbookCategoryConfigEntry> categories,
            IList<HandbookCategoryConfigEntry> expected)
        {
            if (categories == null || expected == null || categories.Count != expected.Count)
            {
                return false;
            }

            for (int i = 0; i < categories.Count; i++)
            {
                if (!CategoryEntryEquals(categories[i], expected[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool CategoryEntryEquals(HandbookCategoryConfigEntry left, HandbookCategoryConfigEntry right)
        {
            if (left == null || right == null)
            {
                return left == null && right == null;
            }

            if (!string.Equals(left.Name, right.Name, StringComparison.Ordinal))
            {
                return false;
            }

            if (!ListsEquivalent(left.MatchWords, right.MatchWords)
                || !ListsEquivalent(left.MatchTitleWords, right.MatchTitleWords)
                || !ListsEquivalent(left.ForbiddenWords, right.ForbiddenWords)
                || !ListsEquivalent(left.ForbiddenTitleWords, right.ForbiddenTitleWords))
            {
                return false;
            }

            string leftColor = left.TabBackgroundColor ?? string.Empty;
            string rightColor = right.TabBackgroundColor ?? string.Empty;
            return string.Equals(leftColor, rightColor, StringComparison.Ordinal);
        }

        private static bool ListsEquivalent(IList<string> left, IList<string> right)
        {
            int leftCount = left?.Count ?? 0;
            int rightCount = right?.Count ?? 0;

            if (leftCount != rightCount)
            {
                return false;
            }

            for (int i = 0; i < leftCount; i++)
            {
                string leftValue = left[i] ?? string.Empty;
                string rightValue = right[i] ?? string.Empty;
                if (!string.Equals(leftValue, rightValue, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
