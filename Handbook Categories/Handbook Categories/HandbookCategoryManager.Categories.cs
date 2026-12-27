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
        internal static bool IsManagedCategory(string categoryCode)
        {
            return !string.IsNullOrEmpty(categoryCode) && pagesByCategory.ContainsKey(categoryCode);
        }

        internal static bool TryGetCategoryPages(string categoryCode, out List<GuiHandbookPage> pages)
        {
            if (!string.IsNullOrEmpty(categoryCode) && pagesByCategory.TryGetValue(categoryCode, out List<GuiHandbookPage> managedPages))
            {
                pages = managedPages;
                return true;
            }

            pages = null;
            return false;
        }

        internal static bool TryAddPageCodeMatchToCategory(string categoryCode, string pageCode)
        {
            return TryUpdatePageCodeEntry(categoryCode, pageCode, addToForbidden: false, requireExactCodeMatch: true);
        }

        internal static bool TryAddForbiddenPageCodeToCategory(string categoryCode, string pageCode)
        {
            return TryUpdatePageCodeEntry(categoryCode, pageCode, addToForbidden: true, requireExactCodeMatch: true);
        }

        internal static bool TryAddPagesToCategory(string categoryCode, IEnumerable<string> pageCodes)
        {
            if (string.IsNullOrWhiteSpace(categoryCode) || pageCodes == null)
            {
                return false;
            }

            bool addedAny = false;
            HashSet<string> seenCodes = new(StringComparer.OrdinalIgnoreCase);

            foreach (string code in pageCodes)
            {
                if (string.IsNullOrWhiteSpace(code))
                {
                    continue;
                }

                string normalized = NormalizePageCode(code);
                if (string.IsNullOrEmpty(normalized) || !seenCodes.Add(normalized))
                {
                    continue;
                }

                if (TryAddPageCodeMatchToCategory(categoryCode, code))
                {
                    addedAny = true;
                }
            }

            return addedAny;
        }

        internal static List<string> CaptureCurrentPageCodes(GuiDialogHandbook dialog)
        {
            List<string> codes = new();

            if (dialog == null)
            {
                return codes;
            }

            if (ShownPagesField?.GetValue(dialog) is not List<IFlatListItem> shownPages || shownPages.Count == 0)
            {
                return codes;
            }

            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            foreach (IFlatListItem item in shownPages)
            {
                if (item is not GuiHandbookPage page)
                {
                    continue;
                }

                string pageCode = page.PageCode;
                if (string.IsNullOrWhiteSpace(pageCode))
                {
                    continue;
                }

                string normalized = NormalizePageCode(pageCode);
                if (string.IsNullOrEmpty(normalized) || !seen.Add(normalized))
                {
                    continue;
                }

                codes.Add(pageCode);
            }

            return codes;
        }

        private static bool RemoveWordCaseInsensitive(List<string> list, string word)
        {
            if (list == null || string.IsNullOrWhiteSpace(word))
            {
                return false;
            }

            bool isExactWord = IsExactCodeWord(word);

            bool removed = false;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                string existing = list[i];
                if (existing == null)
                {
                    continue;
                }

                if (!isExactWord && IsExactCodeWord(existing))
                {
                    continue;
                }

                if (AreCategoryWordsEquivalent(existing, word))
                {
                    list.RemoveAt(i);
                    removed = true;
                }
            }

            return removed;
        }

        internal static bool AreCategoryWordsEquivalent(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }

            bool leftExact = IsExactCodeWord(left);
            bool rightExact = IsExactCodeWord(right);

            if (leftExact && rightExact)
            {
                string leftCode = NormalizeExactCodeWord(left);
                string rightCode = NormalizeExactCodeWord(right);
                if (string.IsNullOrEmpty(leftCode) || string.IsNullOrEmpty(rightCode))
                {
                    return false;
                }

                return string.Equals(leftCode, rightCode, StringComparison.OrdinalIgnoreCase);
            }

            if (leftExact != rightExact)
            {
                return false;
            }

            return left.Equals(right, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsExactCodeWord(string word)
        {
            return IsModernExactCodeWord(word) || IsLegacyExactCodeWord(word);
        }

        private static bool IsModernExactCodeWord(string word)
        {
            return !string.IsNullOrEmpty(word) && word.Length > 1 && word[0] == '=';
        }

        private static bool IsLegacyExactCodeWord(string word)
        {
            return !string.IsNullOrEmpty(word) && word.Length > 2 && word[0] == '%' && word[1] == '%';
        }

        private static string NormalizeExactCodeWord(string word)
        {
            if (string.IsNullOrEmpty(word))
            {
                return string.Empty;
            }

            if (word[0] == '=')
            {
                return word.Substring(1);
            }

            if (IsLegacyExactCodeWord(word))
            {
                return word.Substring(2);
            }

            return word;
        }

        private static bool RemoveExactCodeWordEntries(List<string> list, string code)
        {
            if (list == null || string.IsNullOrEmpty(code))
            {
                return false;
            }

            bool removed = false;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                string existing = list[i];
                if (IsExactCodeWord(existing)
                    && string.Equals(NormalizeExactCodeWord(existing), code, StringComparison.OrdinalIgnoreCase))
                {
                    list.RemoveAt(i);
                    removed = true;
                }
            }

            return removed;
        }

        private static bool TryGetCategoryConfig(string categoryCode, out HandbookCategoriesConfig config, out HandbookCategoryConfigEntry category)
        {
            config = null;
            category = null;

            if (capi == null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(categoryCode) || !categoryCode.StartsWith(CategoryCodePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            string sanitizedCode = categoryCode.Substring(CategoryCodePrefix.Length);
            if (string.IsNullOrEmpty(sanitizedCode))
            {
                return false;
            }

            config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? LoadDefaultConfiguration()
                ?? HandbookCategoriesConfig.CreateDefault();

            if (config?.Categories == null)
            {
                return false;
            }

            foreach (HandbookCategoryConfigEntry entry in config.Categories)
            {
                if (entry?.Name == null)
                {
                    continue;
                }

                string sanitizedName = Sanitize(entry.Name);
                if (string.Equals(sanitizedName, sanitizedCode, StringComparison.Ordinal))
                {
                    category = entry;
                    break;
                }
            }

            return category != null;
        }

        private static bool TryUpdatePageCodeEntry(string categoryCode, string pageCode, bool addToForbidden, bool requireExactCodeMatch = false)
        {
            if (!TryGetCategoryConfig(categoryCode, out HandbookCategoriesConfig config, out HandbookCategoryConfigEntry category))
            {
                return false;
            }

            string normalizedCode = NormalizePageCode(pageCode);
            if (string.IsNullOrEmpty(normalizedCode))
            {
                return false;
            }

            category.MatchWords ??= new List<string>();
            category.ForbiddenWords ??= new List<string>();

            List<string> targetList = addToForbidden ? category.ForbiddenWords : category.MatchWords;
            List<string> opposingList = addToForbidden ? category.MatchWords : category.ForbiddenWords;

            bool changed = false;

            List<(string value, string code)> valuesToAdd = new();

            List<string> exactCodesToRemove = null;

            if (requireExactCodeMatch)
            {
                AddValue("=", normalizedCode);

                string codename = ExtractCodenameFromPageCode(normalizedCode);
                if (!string.IsNullOrEmpty(codename)
                    && !string.Equals(codename, normalizedCode, StringComparison.Ordinal))
                {
                    exactCodesToRemove = new List<string> { codename };
                }
            }
            else
            {
                AddValue("%", normalizedCode);
            }

            if (exactCodesToRemove != null)
            {
                foreach (string codeToRemove in exactCodesToRemove)
                {
                    if (RemoveExactCodeWordEntries(targetList, codeToRemove))
                    {
                        changed = true;
                    }

                    if (RemoveExactCodeWordEntries(opposingList, codeToRemove))
                    {
                        changed = true;
                    }
                }
            }

            foreach ((string value, string code) in valuesToAdd)
            {
                if (RemoveWordCaseInsensitive(opposingList, value))
                {
                    changed = true;
                }

                if (requireExactCodeMatch && !string.IsNullOrEmpty(code)
                    && RemoveExactCodeWordEntries(targetList, code))
                {
                    changed = true;
                }

                if (!targetList.Any(existing => AreCategoryWordsEquivalent(existing, value)))
                {
                    targetList.Add(value);
                    changed = true;
                }
            }

            if (!changed)
            {
                return false;
            }

            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            ReloadConfiguration();
            return true;

            void AddValue(string prefix, string code)
            {
                if (string.IsNullOrEmpty(prefix) || string.IsNullOrEmpty(code))
                {
                    return;
                }

                string value = prefix + code;
                for (int i = 0; i < valuesToAdd.Count; i++)
                {
                    if (AreCategoryWordsEquivalent(valuesToAdd[i].value, value))
                    {
                        return;
                    }
                }

                valuesToAdd.Add((value, code));
            }
        }

        private static string NormalizePageCode(string pageCode)
        {
            if (string.IsNullOrWhiteSpace(pageCode))
            {
                return string.Empty;
            }

            return pageCode.Trim().ToLowerInvariant();
        }

        private static string ExtractCodenameFromPageCode(string normalizedCode)
        {
            if (string.IsNullOrEmpty(normalizedCode))
            {
                return string.Empty;
            }

            int firstDashIndex = normalizedCode.IndexOf('-');
            if (firstDashIndex < 0 || firstDashIndex == normalizedCode.Length - 1)
            {
                return normalizedCode;
            }

            int attributesIndex = normalizedCode.IndexOf("-{", firstDashIndex + 1, StringComparison.Ordinal);
            if (attributesIndex >= 0)
            {
                return normalizedCode.Substring(firstDashIndex + 1, attributesIndex - (firstDashIndex + 1));
            }

            return normalizedCode.Substring(firstDashIndex + 1);
        }

        internal static string GetTabDisplayName(string categoryCode)
        {
            if (categoryCode == null)
            {
                return string.Empty;
            }

            if (!displayNameByCategory.TryGetValue(categoryCode, out string fallback))
            {
                return categoryCode;
            }

            if (!translationKeyByCategory.TryGetValue(categoryCode, out string translationKey))
            {
                return fallback;
            }

            if (string.IsNullOrEmpty(translationKey))
            {
                return fallback;
            }

            string translated = Lang.GetMatchingIfExists(translationKey);
            return string.IsNullOrEmpty(translated) ? fallback : translated;
        }

        internal static double[] GetTabBackgroundColor(string categoryCode)
        {
            if (!string.IsNullOrEmpty(categoryCode) && tabBackgroundByCategory.TryGetValue(categoryCode, out double[] color) && color != null)
            {
                return (double[])color.Clone();
            }

            return HandbookCategoryColors.GetDefaultBackgroundColor();
        }

        internal static void RebuildCategories(List<GuiHandbookPage> allPages)
        {
            if (!categoriesDirty && categoriesInitialized)
            {
                return;
            }

            overviewLayoutVersion++;

            capi?.Logger?.Debug("[Handbook Categories] DIAG: RebuildCategories - allPages={0}, createEverythingGrouped={1}, dirty={2}, initialized={3}",
                allPages?.Count ?? -1, createEverythingGrouped, categoriesDirty, categoriesInitialized);

            if (capi?.World == null || allPages == null || allPages.Count == 0)
            {
                capi?.Logger?.Warning("[Handbook Categories] DIAG: RebuildCategories early-exit: World={0}, pages={1}",
                    capi?.World != null, allPages?.Count ?? -1);
                Clear();
                return;
            }

            if (onlyGridPages && capi.World.GridRecipes == null)
            {
                Clear();
                return;
            }

            // Titles and search text only change when the handbook reloads its pages (a new page
            // list) or the language/config changes (ReloadConfiguration clears the caches). Most
            // rebuilds come from drag and drop or a toggle, so keep the caches when nothing changed:
            // rebuilding them meant re-reading every page title, in English as well for non-English players.
            bool useEnglishFallback = ShouldUseEnglishFallbackForDefaultCategories();
            bool pageCachesValid = ReferenceEquals(pageCacheSource, allPages)
                && pageCacheSourceCount == allPages.Count
                && pageCacheUsedEnglishFallback == useEnglishFallback;

            if (!pageCachesValid)
            {
                if (useEnglishFallback)
                {
                    PopulateEnglishTitleCache(allPages);
                }
                else
                {
                    englishNormalizedTitleByPage.Clear();
                    pageSearchDataCache.Clear();
                }

                pageCacheSource = allPages;
                pageCacheSourceCount = allPages.Count;
                pageCacheUsedEnglishFallback = useEnglishFallback;
            }

            var itemPagesByCode = allPages
                .OfType<GuiHandbookItemStackPage>()
                .Where(page => page?.Stack?.Collectible != null)
                .GroupBy(page => page.PageCode)
                .ToDictionary(group => group.Key, group => group.First());

            Dictionary<string, List<GuiHandbookPage>> categorizedPages = new();
            Dictionary<string, HashSet<string>> seenPageCodes = new();
            Dictionary<string, string> displayNames = new();
            Dictionary<string, string> translationKeys = new();

            gridRecipePageCodes.Clear();
            vanillaSearchExtrasByPageCode.Clear();

            var craftableRecipes = new List<(GridRecipe recipe, string pageCode)>();

            if (capi.World.GridRecipes != null)
            {
                foreach (GridRecipe recipe in capi.World.GridRecipes)
                {
                    if (recipe == null || recipe.Output?.ResolvedItemStack == null || !recipe.ShowInCreatedBy)
                    {
                        continue;
                    }

                    GuiHandbookItemStackPage page = FindPageForRecipe(recipe, itemPagesByCode);
                    if (page == null)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(page.PageCode))
                    {
                        gridRecipePageCodes.Add(page.PageCode);
                        craftableRecipes.Add((recipe, page.PageCode));
                        if (!string.IsNullOrEmpty(recipe.RequiresTrait))
                        {
                            AddTraitSearchExtras(page.PageCode, recipe.RequiresTrait);
                        }
                    }
                }
            }

            if (HandbookCraftable.FeatureEnabled)
            {
                HandbookCraftable.SetRecipes(craftableRecipes);
            }

            if (createVariantCategories && !createEverythingGrouped)
            {
                UpdateWoodVariantPageVisibility(allPages);
            }

            void EnsureCategoryMetadata(WordCategoryDefinition definition)
            {
                if (definition == null || string.IsNullOrWhiteSpace(definition.CategoryCode))
                {
                    return;
                }

                string categoryCode = definition.CategoryCode;

                if (!categorizedPages.ContainsKey(categoryCode))
                {
                    categorizedPages[categoryCode] = new List<GuiHandbookPage>();
                }

                if (!seenPageCodes.ContainsKey(categoryCode))
                {
                    seenPageCodes[categoryCode] = new HashSet<string>();
                }

                if (!displayNames.ContainsKey(categoryCode))
                {
                    displayNames[categoryCode] = definition.CategoryName;
                }

                if (!translationKeys.ContainsKey(categoryCode))
                {
                    translationKeys[categoryCode] = definition.TranslationKey;
                }
            }

            void AddPageToCategory(WordCategoryDefinition definition, GuiHandbookPage page)
            {
                if (page == null || definition == null || string.IsNullOrWhiteSpace(definition.CategoryCode))
                {
                    return;
                }

                string categoryCode = definition.CategoryCode;

                EnsureCategoryMetadata(definition);

                List<GuiHandbookPage> list = categorizedPages[categoryCode];

                if (seenPageCodes[categoryCode].Add(page.PageCode))
                {
                    list.Add(page);
                }
            }

            if (wordCategories != null)
            {
                foreach (WordCategoryDefinition definition in wordCategories)
                {
                    EnsureCategoryMetadata(definition);
                }
            }

            ApplyWordBasedCategories(allPages, onlyGridPages ? gridRecipePageCodes : null, AddPageToCategory);


            pagesByCategory.Clear();
            displayNameByCategory.Clear();
            translationKeyByCategory.Clear();
            orderedCategories.Clear();
            tabBackgroundByCategory.Clear();

            foreach (WordCategoryDefinition definition in wordCategories)
            {
                if (definition == null)
                {
                    continue;
                }

                string categoryCode = definition.CategoryCode;
                if (string.IsNullOrEmpty(categoryCode))
                {
                    continue;
                }

                if (!categorizedPages.TryGetValue(categoryCode, out List<GuiHandbookPage> list) || list == null)
                {
                    list = new List<GuiHandbookPage>();
                }

                if (list.Count > 1)
                {
                    list.Sort((a, b) => a.PageNumber.CompareTo(b.PageNumber));
                }

                pagesByCategory[categoryCode] = list;
                displayNameByCategory[categoryCode] = displayNames.TryGetValue(categoryCode, out string displayName)
                    ? displayName
                    : definition.CategoryName;
                translationKeyByCategory[categoryCode] = translationKeys.TryGetValue(categoryCode, out string translationKey)
                    ? translationKey
                    : definition.TranslationKey;
                orderedCategories.Add(categoryCode);
                tabBackgroundByCategory[categoryCode] = definition.BackgroundColor;
            }

            LoadGroupPagesFromConfig(allPages);
            RestoreGroupCategories();
            RemoveEverythingGroupCategory();

            if (createEverythingGrouped)
            {
                RemoveWoodGroupCategory();
                RemoveStoneGroupCategory();
                RemoveCeramicGroupCategory();
                CreateEverythingGroupsCategory(allPages);
            }
            else if (createVariantCategories)
            {
                CreateWoodVariantGroups();
                CreateStoneVariantGroups();
                CreateCeramicVariantGroups();
            }
            else
            {
                RemoveWoodGroupCategory();
                RemoveStoneGroupCategory();
                RemoveCeramicGroupCategory();
            }

            PruneGroupNavigationHistory();

            categoriesInitialized = true;
            categoriesDirty = false;
        }

        private static GuiHandbookItemStackPage FindPageForRecipe(GridRecipe recipe, Dictionary<string, GuiHandbookItemStackPage> itemPagesByCode)
        {
            ItemStack output = recipe.Output?.ResolvedItemStack;
            if (output == null)
            {
                return null;
            }

            GuiHandbookItemStackPage page;
            string providerPageCode = AttributeRenderingLibraryCompat.GetProviderPageCode(output);
            if (providerPageCode != null && itemPagesByCode.TryGetValue(providerPageCode, out page))
            {
                return page;
            }

            string pageCode = GuiHandbookItemStackPage.PageCodeForStack(output);
            if (itemPagesByCode.TryGetValue(pageCode, out page))
            {
                return page;
            }

            if (output.Collectible != null)
            {
                pageCode = GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(output.Collectible));
                if (itemPagesByCode.TryGetValue(pageCode, out page))
                {
                    return page;
                }
            }

            return null;
        }

        private static bool IsModCategoryCode(string categoryCode)
        {
            return !string.IsNullOrEmpty(categoryCode)
                && categoryCode.StartsWith(CategoryCodePrefix, StringComparison.Ordinal);
        }

        private static string Sanitize(string categoryName)
        {
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return string.Empty;
            }

            StringBuilder builder = new(categoryName.Length);
            foreach (char ch in categoryName.ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(ch);
                }
                else if (char.IsWhiteSpace(ch) || ch == '-' || ch == '_')
                {
                    if (builder.Length == 0 || builder[^1] == '-')
                    {
                        continue;
                    }

                    builder.Append('-');
                }
            }

            if (builder.Length == 0)
            {
                return categoryName.ToLowerInvariant();
            }

            if (builder[^1] == '-')
            {
                builder.Length--;
            }

            return builder.ToString();
        }

        private static WordCategoryDefinition[] BuildWordCategories(HandbookCategoriesConfig config)
        {
            if (config?.Categories == null)
            {
                return Array.Empty<WordCategoryDefinition>();
            }

            List<WordCategoryDefinition> definitions = new();

            foreach (HandbookCategoryConfigEntry entry in config.Categories)
            {
                if (entry == null)
                {
                    continue;
                }

                string name = entry.Name?.Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string originalName = name;
                name = TrimCategoryNameToMaximum(name, out bool wasTrimmedForLength);
                if (wasTrimmedForLength)
                {
                    capi?.Logger?.Warning("[HandbookCategories] Category name \"{0}\" exceeds {1} characters and was truncated to \"{2}\".", originalName, MaxCategoryNameLength, name);
                    entry.Name = name;
                }

                string sanitized = Sanitize(name);
                if (string.IsNullOrEmpty(sanitized))
                {
                    continue;
                }

                string[] matchWords = NormalizeWords(entry.MatchWords);
                string[] matchTitleWords = NormalizeWords(entry.MatchTitleWords);
                string[] forbiddenWords = NormalizeWords(entry.ForbiddenWords);
                string[] forbiddenTitleWords = NormalizeWords(entry.ForbiddenTitleWords);

                List<string> matchSinglesList = new(matchWords.Length);
                List<string> matchPhrasesList = new();
                for (int i = 0; i < matchWords.Length; i++)
                {
                    string word = matchWords[i];
                    if (word.IndexOf(' ', StringComparison.Ordinal) >= 0)
                    {
                        matchPhrasesList.Add(word);
                    }
                    else
                    {
                        matchSinglesList.Add(word);
                    }
                }

                List<string> forbiddenSinglesList = new(forbiddenWords.Length);
                List<string> forbiddenPhrasesList = new();
                for (int i = 0; i < forbiddenWords.Length; i++)
                {
                    string word = forbiddenWords[i];
                    if (word.IndexOf(' ', StringComparison.Ordinal) >= 0)
                    {
                        forbiddenPhrasesList.Add(word);
                    }
                    else
                    {
                        forbiddenSinglesList.Add(word);
                    }
                }

                string[] matchSingles = matchSinglesList.ToArray();
                string[] matchPhrases = matchPhrasesList.ToArray();
                string[] forbiddenSingles = forbiddenSinglesList.ToArray();
                string[] forbiddenPhrases = forbiddenPhrasesList.ToArray();

                double[] backgroundColor = HandbookCategoryColors.ResolveBackgroundColor(entry.TabBackgroundColor, out bool usedFallback);
                if (usedFallback && !string.IsNullOrWhiteSpace(entry.TabBackgroundColor))
                {
                    capi?.Logger?.Warning("[HandbookCategories] Unknown tab background color \"{0}\" for category \"{1}\". Using default color.", entry.TabBackgroundColor, name);
                }

                WordCategoryDefinition definition = new(
                    name,
                    sanitized,
                    matchSingles,
                    matchPhrases,
                    matchTitleWords,
                    forbiddenSingles,
                    forbiddenPhrases,
                    forbiddenTitleWords,
                    backgroundColor);
                definitions.Add(definition);

            }

            return definitions.ToArray();
        }

        private static HandbookCategoriesConfig LoadDefaultConfiguration()
        {
            try
            {
                var asset = capi.Assets.TryGet(new AssetLocation("handbookcategories", "config/categories.json"));
                return asset?.ToObject<HandbookCategoriesConfig>();
            }
            catch (Exception e)
            {
                capi.Logger?.Warning("Failed to load handbook categories config from assets: {0}", e.Message);
                return null;
            }
        }

        private static string[] NormalizeWords(IEnumerable<string> rawWords)
        {
            if (rawWords == null)
            {
                return Array.Empty<string>();
            }

            return rawWords
                .Select(NormalizePhrase)
                .Where(word => !string.IsNullOrEmpty(word))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        private static string NormalizePhrase(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            StringBuilder builder = new(text.Length);
            bool previousWasWhitespace = false;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];

                if (char.IsWhiteSpace(ch))
                {
                    if (!previousWasWhitespace && builder.Length > 0)
                    {
                        builder.Append(' ');
                        previousWasWhitespace = true;
                    }

                    continue;
                }

                builder.Append(char.ToLowerInvariant(ch));
                previousWasWhitespace = false;
            }

            if (builder.Length > 0 && builder[^1] == ' ')
            {
                builder.Length--;
            }

            string normalized = builder.ToString();

            if (normalized.Length > 2 && normalized[0] == '%' && normalized[1] == '%')
            {
                return "=" + normalized.Substring(2);
            }

            return normalized;
        }
    }
}
