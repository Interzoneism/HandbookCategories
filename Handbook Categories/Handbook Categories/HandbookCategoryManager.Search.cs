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
        private static void AddWordFromBuilder(StringBuilder builder, HashSet<string> words)
        {
            if (builder == null || words == null || builder.Length == 0)
            {
                return;
            }

            words.Add(builder.ToString());
            builder.Clear();
        }


        private static void ApplyWordBasedCategories(IEnumerable<GuiHandbookPage> pages, ISet<string> gridRecipeCodes, Action<WordCategoryDefinition, GuiHandbookPage> addPageAction)
        {
            if (pages == null || addPageAction == null)
            {
                return;
            }

            if (wordCategories == null || wordCategories.Length == 0)
            {
                return;
            }

            bool requireGridPages = gridRecipeCodes != null;

            foreach (GuiHandbookPage page in pages)
            {
                if (page == null || page.IsDuplicate)
                {
                    continue;
                }

                if (page is GuiHandbookItemStackPage stackPage && stackPage.Stack?.Collectible == null)
                {
                    continue;
                }

                string pageCode = page.PageCode;
                if (string.IsNullOrEmpty(pageCode))
                {
                    continue;
                }

                if (requireGridPages)
                {
                    if (gridRecipeCodes == null || !gridRecipeCodes.Contains(pageCode))
                    {
                        continue;
                    }
                }

                PageSearchData searchData = GetPageSearchData(page);
                string normalizedTitle = searchData.NormalizedTitle;
                string searchableContent = searchData.SearchableContent;
                HashSet<string> searchableWords = searchData.Words;

                for (int i = 0; i < wordCategories.Length; i++)
                {
                    WordCategoryDefinition definition = wordCategories[i];
                    if (definition == null || !definition.HasSearchTerms)
                    {
                        continue;
                    }

                    if (definition.MatchesPage(page, normalizedTitle, searchableContent, searchableWords))
                    {
                        addPageAction(definition, page);
                    }
                }
            }
        }

        private static bool ShouldRestrictToGridRecipes(string categoryCode)
        {
            if (!onlyGridPages)
            {
                return false;
            }

            if (string.IsNullOrEmpty(categoryCode))
            {
                return true;
            }

            return !recipesOnlyExemptCategories.Contains(categoryCode);
        }

        internal static bool IsGridRecipePage(GuiHandbookPage page)
        {
            if (page is GroupHandbookPage groupPage)
            {
                return groupPage.Members != null && groupPage.Members.Any(m => IsGridRecipePage(m));
            }

            if (page is GuiHandbookItemStackPage itemPage)
            {
                string pageCode = itemPage.PageCode;
                if (!string.IsNullOrEmpty(pageCode))
                {
                    return gridRecipePageCodes.Contains(pageCode);
                }
            }

            return false;
        }

        internal static void ApplyCategoryFilter(string categoryCode, IEnumerable<GuiHandbookPage> candidatePages, List<IFlatListItem> shownPages, GuiComposer overviewGui, string currentSearchText, bool loadingPages, double listHeight, bool lookupActive = false)
        {
            SearchQuery searchQuery = PrepareSearchTerms(currentSearchText);

            if (shownPages == null)
            {
                return;
            }

            shownPages.Clear();

            if (loadingPages)
            {
                UpdateScrollArea(overviewGui, listHeight);
                return;
            }

            IEnumerable<GuiHandbookPage> pagesToFilter = candidatePages;

            if (pagesToFilter == null)
            {
                if (!TryGetCategoryPages(categoryCode, out List<GuiHandbookPage> managedPages))
                {
                    UpdateScrollArea(overviewGui, listHeight);
                    return;
                }

                pagesToFilter = managedPages;
            }

            bool restrictToRecipes = ShouldRestrictToGridRecipes(categoryCode);
            bool restrictToCraftable = HandbookCraftable.Active;

            List<WeightedHandbookPage> weightedPages = new();
            foreach (GuiHandbookPage page in pagesToFilter)
            {
                if (page == null || page.IsDuplicate)
                {
                    continue;
                }

                if (restrictToRecipes && !IsGridRecipePage(page))
                {
                    continue;
                }

                if (restrictToCraftable && !HandbookCraftable.IsPageCraftable(page))
                {
                    continue;
                }

                // A lookup (@mod, uses:item) lists the matching items themselves, not the groups they sit in.
                if (!lookupActive && ShouldHidePageForCategory(page, categoryCode))
                {
                    continue;
                }

                if (MatchesSearchQuery(page, searchQuery, out float weight))
                {
                    weightedPages.Add(new WeightedHandbookPage
                    {
                        Page = page,
                        Weight = weight,
                        SortHint = page?.PageNumber ?? int.MaxValue
                    });
                }
            }

            if (!lookupActive)
            {
                AppendGroupPages(categoryCode, searchQuery, weightedPages, restrictToRecipes, restrictToCraftable);
            }

            foreach (WeightedHandbookPage weighted in weightedPages
                .OrderByDescending(w => w.Weight)
                .ThenBy(w => w.SortHint))
            {
                shownPages.Add(weighted.Page);
            }

            UpdateScrollArea(overviewGui, listHeight);
        }

        private static bool ShouldHidePageForCategory(GuiHandbookPage page, string categoryCode)
        {
            if (page == null)
            {
                return false;
            }

            if (!groupsByMemberPage.TryGetValue(page, out List<GroupHandbookPage> groups) || groups == null || groups.Count == 0)
            {
                return false;
            }

            // A page that sits in a group shown in this view is hidden, so it appears only inside
            // that group. This is checked first so that a subgroup shown inside an open group
            // (Grouped Recipes: broad group > subgroup) hides its members there too.
            string targetKey = GetGroupDisplayKey(categoryCode);

            foreach (GroupHandbookPage group in groups)
            {
                if (!ShouldDisplayGroupInCategory(group, categoryCode))
                {
                    continue;
                }

                string displayKey = GetGroupDisplayKey(group.DisplayCategoryCode);
                if (string.Equals(displayKey, targetKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AppendGroupPages(string categoryCode, SearchQuery searchQuery, List<WeightedHandbookPage> weightedPages, bool restrictToRecipes, bool restrictToCraftable)
        {
            if (weightedPages == null)
            {
                return;
            }

            if (!TryGetGroupPagesForCategory(categoryCode, out List<GroupHandbookPage> groups) || groups.Count == 0)
            {
                return;
            }

            var existingPages = new HashSet<GuiHandbookPage>(weightedPages
                .Where(weighted => weighted.Page != null)
                .Select(weighted => weighted.Page));

            foreach (GroupHandbookPage group in groups)
            {
                if (group == null)
                {
                    continue;
                }

                if (restrictToRecipes && !IsGridRecipePage(group))
                {
                    continue;
                }

                if (restrictToCraftable && !HandbookCraftable.IsPageCraftable(group))
                {
                    continue;
                }

                if (!MatchesSearchQuery(group, searchQuery, out float weight))
                {
                    continue;
                }

                if (!existingPages.Add(group))
                {
                    continue;
                }

                weightedPages.Add(new WeightedHandbookPage
                {
                    Page = group,
                    Weight = weight,
                    SortHint = group?.SortOrderHint ?? int.MaxValue
                });
            }
        }

        private static bool MatchesSearchQuery(GuiHandbookPage page, SearchQuery searchQuery, out float weight)
        {
            weight = 1f;

            if (!searchQuery.HasFilters)
            {
                return true;
            }

            PageSearchData searchData = GetPageSearchData(page);
            string normalizedTitle = searchData.NormalizedTitle;
            string searchableContent = searchData.SearchableContent;
            HashSet<string> searchableWords = searchData.Words;

            float bestWeight = 0f;

            if (searchQuery.IncludeTerms.Length > 0)
            {
                bool requiresAll = searchQuery.RequiresAllMatches;
                bool hasOptionalMatch = false;
                bool hasOptionalTerms = searchQuery.HasOptionalTerms;

                for (int i = 0; i < searchQuery.IncludeTerms.Length; i++)
                {
                    SearchTerm term = searchQuery.IncludeTerms[i];
                    bool matches = MatchesTerm(page, normalizedTitle, term, searchableContent, searchableWords, out float termWeight);

                    if (term.IsRequired)
                    {
                        if (!matches)
                        {
                            return false;
                        }

                        if (termWeight > bestWeight)
                        {
                            bestWeight = termWeight;
                        }

                        continue;
                    }

                    if (matches)
                    {
                        hasOptionalMatch = true;
                        if (termWeight > bestWeight)
                        {
                            bestWeight = termWeight;
                        }
                    }
                    else if (requiresAll)
                    {
                        return false;
                    }
                }

                // Every required (+) term has matched by now. Optional terms only filter when
                // there are some: a query made only of +terms used to match nothing at all.
                if (hasOptionalTerms && !hasOptionalMatch)
                {
                    return false;
                }
            }

            for (int i = 0; i < searchQuery.ExcludeTerms.Length; i++)
            {
                if (MatchesTerm(page, normalizedTitle, searchQuery.ExcludeTerms[i], searchableContent, searchableWords, out _))
                {
                    return false;
                }
            }

            weight = bestWeight > 0f ? bestWeight : 1f;
            return true;
        }

        private static bool MatchesTerm(GuiHandbookPage page, string normalizedTitle, SearchTerm term, string searchableContent, HashSet<string> searchableWords, out float weight)
        {
            weight = 0f;

            if (page == null || string.IsNullOrEmpty(term.Term))
            {
                return false;
            }

            if (term.RequiresTitleMatch)
            {
                if (!string.Equals(normalizedTitle, term.Term, StringComparison.Ordinal))
                {
                    return false;
                }

                weight = float.MaxValue;
                return true;
            }

            if (term.RequiresPageCodeMatch)
            {
                string normalizedPageCode = GetNormalizedPageCode(page);
                if (string.IsNullOrEmpty(normalizedPageCode))
                {
                    return false;
                }

                if (term.IsExactMatch)
                {
                    if (!string.Equals(normalizedPageCode, term.Term, StringComparison.Ordinal))
                    {
                        string normalizedCodename = ExtractCodenameFromPageCode(normalizedPageCode);
                        if (!string.Equals(normalizedCodename, term.Term, StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }

                    weight = float.MaxValue;
                    return true;
                }

                float codeWeight = GetPageCodeMatchWeight(normalizedPageCode, term.Term);
                if (codeWeight <= 0f)
                {
                    return false;
                }

                weight = codeWeight;
                return true;
            }

            if (term.UsesVanillaSearch)
            {
                float vanillaWeight = GetVanillaMatchWeight(page, term.Term, term.RequiresWholeWordVanillaMatch);
                if (vanillaWeight <= 0f)
                {
                    return false;
                }

                weight = vanillaWeight;
                return true;
            }

            bool contentMatches = term.IsExactMatch
                ? MatchesExactTerm(searchableContent, searchableWords, term.Term)
                : !string.IsNullOrEmpty(searchableContent)
                    && searchableContent.IndexOf(term.Term, StringComparison.Ordinal) >= 0;

            if (!contentMatches)
            {
                return false;
            }

            float titleWeight = GetTitleMatchWeight(normalizedTitle, term.Term);
            weight = titleWeight > 0f ? titleWeight : 1f;
            return true;
        }

        private static bool MatchesExactTerm(string searchableContent, HashSet<string> searchableWords, string term)
        {
            if (string.IsNullOrEmpty(searchableContent) || string.IsNullOrEmpty(term))
            {
                return false;
            }

            if (term.IndexOf(' ', StringComparison.Ordinal) >= 0)
            {
                return searchableContent.IndexOf(term, StringComparison.Ordinal) >= 0;
            }

            return searchableWords != null && searchableWords.Contains(term);
        }

        private static float GetTitleMatchWeight(string normalizedTitle, string term)
        {
            if (string.IsNullOrWhiteSpace(normalizedTitle) || string.IsNullOrWhiteSpace(term))
            {
                return 0f;
            }

            if (string.Equals(normalizedTitle, term, StringComparison.Ordinal))
            {
                return 4f;
            }

            if (normalizedTitle.StartsWith(term + " ", StringComparison.Ordinal))
            {
                return 3.75f;
            }

            if (normalizedTitle.StartsWith(term, StringComparison.Ordinal))
            {
                return 3.5f;
            }

            if (normalizedTitle.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                return 3f;
            }

            return 0f;
        }

        private static float GetPageCodeMatchWeight(string normalizedPageCode, string term)
        {
            if (string.IsNullOrWhiteSpace(normalizedPageCode) || string.IsNullOrWhiteSpace(term))
            {
                return 0f;
            }

            if (string.Equals(normalizedPageCode, term, StringComparison.Ordinal))
            {
                return 4f;
            }

            if (normalizedPageCode.StartsWith(term + "-", StringComparison.Ordinal))
            {
                return 3.75f;
            }

            if (normalizedPageCode.StartsWith(term, StringComparison.Ordinal))
            {
                return 3.5f;
            }

            if (normalizedPageCode.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                return 3f;
            }

            return 0f;
        }

        private static float GetVanillaMatchWeight(GuiHandbookPage page, string term, bool requireWholeWordMatch)
        {
            if (page == null || string.IsNullOrEmpty(term))
            {
                return 0f;
            }

            float baseWeight = GetPageTextMatchWeight(page, term);
            bool baseHasWholeWord = !requireWholeWordMatch || MatchesWholeWordInPageText(page, term);

            float extrasWeight = GetVanillaSearchExtrasWeight(page, term, requireWholeWordMatch, out bool extrasHaveWholeWord);

            if (requireWholeWordMatch && !baseHasWholeWord && !extrasHaveWholeWord)
            {
                return 0f;
            }

            return extrasWeight > baseWeight ? extrasWeight : baseWeight;
        }

        private static float GetPageTextMatchWeight(GuiHandbookPage page, string term)
        {
            if (page == null || string.IsNullOrEmpty(term))
            {
                return 0f;
            }

            PageText pageText = page.GetPageText();
            string title = NormalizeWholeWordCandidate(pageText.Title);
            string text = NormalizeWholeWordCandidate(pageText.Text);

            float titleWeight = GetTitleMatchWeight(title, term);
            if (titleWeight > 0f)
            {
                return titleWeight + page.SearchWeightOffset;
            }

            if (!string.IsNullOrEmpty(text) && text.IndexOf(term, StringComparison.Ordinal) >= 0)
            {
                return 1f + page.SearchWeightOffset;
            }

            return 0f;
        }

        private static float GetVanillaSearchExtrasWeight(GuiHandbookPage page, string term, bool requireWholeWordMatch, out bool hasWholeWordMatch)
        {
            hasWholeWordMatch = false;

            if (page == null || string.IsNullOrEmpty(term))
            {
                return 0f;
            }

            string pageCode = page.PageCode;
            if (string.IsNullOrEmpty(pageCode))
            {
                return 0f;
            }

            if (!vanillaSearchExtrasByPageCode.TryGetValue(pageCode, out HashSet<string> extras) || extras == null || extras.Count == 0)
            {
                return 0f;
            }

            foreach (string extra in extras)
            {
                if (string.IsNullOrEmpty(extra))
                {
                    continue;
                }

                if (extra.IndexOf(term, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                if (requireWholeWordMatch && !ContainsWholeWord(extra, term))
                {
                    continue;
                }

                hasWholeWordMatch = true;

                float weight = 1f;

                if (page is GuiHandbookItemStackPage itemPage)
                {
                    weight += itemPage.searchWeightOffset;
                }

                return weight;
            }

            return 0f;
        }

        private static bool MatchesWholeWordInPageText(GuiHandbookPage page, string term)
        {
            if (page == null || string.IsNullOrEmpty(term))
            {
                return false;
            }

            foreach (string candidate in EnumerateVanillaSearchTexts(page))
            {
                string normalized = NormalizeWholeWordCandidate(candidate);
                if (normalized.Length == 0)
                {
                    continue;
                }

                if (ContainsWholeWord(normalized, term))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<string> EnumerateVanillaSearchTexts(GuiHandbookPage page)
        {
            if (page == null)
            {
                yield break;
            }

            switch (page)
            {
                case GuiHandbookItemStackPage itemPage:
                    yield return itemPage.TextCacheAll;
                    yield return itemPage.TextCacheTitle;
                    break;
                case GuiHandbookCommandPage commandPage:
                    yield return commandPage.TextCacheAll;
                    yield return commandPage.TextCacheTitle;
                    break;
                case GuiHandbookTextPage textPage:
                    yield return textPage.Text;
                    if (!string.IsNullOrWhiteSpace(textPage.Title))
                    {
                        yield return Lang.Get(textPage.Title);
                    }
                    break;
                case GuiHandbookMealRecipePage mealPage:
                    yield return GetMealRecipeTitle(mealPage);
                    yield return GetMealRecipeSearchKeywords(mealPage);
                    break;
            }
        }

        private static string GetMealRecipeTitle(GuiHandbookMealRecipePage page)
        {
            string title = page?.Title;
            return string.IsNullOrWhiteSpace(title) ? string.Empty : Lang.Get(title);
        }

        private static string GetMealRecipeSearchKeywords(GuiHandbookMealRecipePage page)
        {
            if (page == null)
            {
                return string.Empty;
            }

            string pageCode = page.PageCode ?? string.Empty;
            bool isPie = pageCode.EndsWith("-pie", StringComparison.Ordinal);
            string key = string.Concat("handbook-mealrecipe-", isPie ? "pie" : "meal", "searchkeywords");
            return Lang.Get(key);
        }

        private static string NormalizeWholeWordCandidate(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? string.Empty : text.ToSearchFriendly().Trim();
        }

        private static bool ContainsWholeWord(string source, string term)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(term))
            {
                return false;
            }

            int index = 0;
            while (index <= source.Length - term.Length)
            {
                index = source.IndexOf(term, index, StringComparison.Ordinal);
                if (index < 0)
                {
                    break;
                }

                bool atStart = index == 0 || source[index - 1] == ' ';
                int afterIndex = index + term.Length;
                bool atEnd = afterIndex >= source.Length || source[afterIndex] == ' ';

                if (atStart && atEnd)
                {
                    return true;
                }

                index = afterIndex;
            }

            return false;
        }

        private static void AddTraitSearchExtras(string pageCode, string traitCode)
        {
            if (string.IsNullOrWhiteSpace(pageCode) || string.IsNullOrWhiteSpace(traitCode))
            {
                return;
            }

            string traitTranslationKey = string.Concat("traitname-", traitCode);
            string traitName = Lang.GetMatchingIfExists(traitTranslationKey);

            if (string.IsNullOrWhiteSpace(traitName))
            {
                traitName = Lang.Get(traitTranslationKey);
            }

            AddVanillaSearchText(pageCode, traitName);
            AddVanillaSearchText(pageCode, traitCode);

            string requiresTraitText = null;

            if (!string.IsNullOrWhiteSpace(traitName))
            {
                requiresTraitText = Lang.GetMatchingIfExists("gridrecipe-requirestrait", traitName);
            }

            if (string.IsNullOrWhiteSpace(requiresTraitText))
            {
                requiresTraitText = Lang.Get("gridrecipe-requirestrait", !string.IsNullOrWhiteSpace(traitName) ? traitName : traitCode);
            }

            AddVanillaSearchText(pageCode, requiresTraitText);
        }

        private static void AddVanillaSearchText(string pageCode, string text)
        {
            if (string.IsNullOrWhiteSpace(pageCode) || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            string normalized = text.ToSearchFriendly().Trim();
            if (normalized.Length == 0)
            {
                return;
            }

            if (!vanillaSearchExtrasByPageCode.TryGetValue(pageCode, out HashSet<string> extras))
            {
                extras = new HashSet<string>(StringComparer.Ordinal);
                vanillaSearchExtrasByPageCode[pageCode] = extras;
            }

            extras.Add(normalized);
        }

        private static string GetSearchableContent(GuiHandbookPage page, PageTitleData titleData)
        {
            string content = titleData.SearchableContent;

            if (page is GroupHandbookPage groupPage)
            {
                string groupSearch = groupPage.SearchableText;
                if (!string.IsNullOrWhiteSpace(groupSearch))
                {
                    return string.Concat(content, " ", groupSearch).Trim();
                }
            }

            return content;
        }

        private static PageSearchData GetPageSearchData(GuiHandbookPage page)
        {
            if (page == null)
            {
                return BuildPageSearchData(null);
            }

            // Group pages can be renamed or gain/lose members at any time. Their cached data is
            // tagged with the group's SearchVersion and rebuilt only once that changes, instead of
            // being rebuilt for every group on every keystroke.
            if (page is GroupHandbookPage groupPage)
            {
                int version = groupPage.SearchVersion;
                if (pageSearchDataCache.TryGetValue(page, out PageSearchData cached) && cached.SourceVersion == version)
                {
                    return cached;
                }

                PageSearchData built = BuildPageSearchData(page, version);
                pageSearchDataCache[page] = built;
                return built;
            }

            return pageSearchDataCache.GetOrAdd(page, BuildPageSearchDataForCache);
        }

        private static PageSearchData BuildPageSearchDataForCache(GuiHandbookPage page)
        {
            return BuildPageSearchData(page, 0);
        }

        private static PageSearchData BuildPageSearchData(GuiHandbookPage page, int sourceVersion = 0)
        {
            if (page == null)
            {
                return new PageSearchData(string.Empty, string.Empty, new HashSet<string>(StringComparer.OrdinalIgnoreCase), sourceVersion);
            }

            PageTitleData titleData = GetPageTitleData(page);
            string searchableContent = GetSearchableContent(page, titleData) ?? string.Empty;
            return new PageSearchData(titleData.NormalizedPrimaryTitle, searchableContent, ExtractWords(searchableContent), sourceVersion);
        }

        private sealed class PageSearchData
        {
            internal PageSearchData(string normalizedTitle, string searchableContent, HashSet<string> words, int sourceVersion)
            {
                NormalizedTitle = normalizedTitle ?? string.Empty;
                SearchableContent = searchableContent ?? string.Empty;
                Words = words;
                SourceVersion = sourceVersion;
            }

            /// <summary>For group pages: the SearchVersion this data was built from.</summary>
            internal int SourceVersion { get; }

            internal string NormalizedTitle { get; }

            internal string SearchableContent { get; }

            // Shared between searches: callers must treat it as read-only.
            internal HashSet<string> Words { get; }
        }

        private static PageTitleData GetPageTitleData(GuiHandbookPage page)
        {
            string localizedTitle = GetNormalizedTitle(page);
            if (englishNormalizedTitleByPage.Count == 0)
            {
                return new PageTitleData(localizedTitle, localizedTitle);
            }

            if (!englishNormalizedTitleByPage.TryGetValue(page, out string englishTitle) || string.IsNullOrEmpty(englishTitle))
            {
                englishTitle = localizedTitle;
            }

            return new PageTitleData(englishTitle, localizedTitle);
        }

        internal static string GetLocalizedPageTitle(GuiHandbookPage page)
        {
            if (page == null)
            {
                return string.Empty;
            }

            string title = GetRawTitle(page, allowCachedItemStackTitle: true);
            return string.IsNullOrWhiteSpace(title) ? string.Empty : title.Trim();
        }

        private static string GetNormalizedTitle(GuiHandbookPage page)
        {
            return GetNormalizedTitle(page, null);
        }

        private static string GetNormalizedTitle(GuiHandbookPage page, string localeOverride)
        {
            if (page == null)
            {
                return string.Empty;
            }

            bool allowCachedItemStackTitle = string.IsNullOrEmpty(localeOverride);
            string rawTitle = allowCachedItemStackTitle
                ? GetRawTitle(page, allowCachedItemStackTitle)
                : RunWithLocale(localeOverride, () => GetRawTitle(page, allowCachedItemStackTitle: false)) ?? string.Empty;

            return NormalizeTitle(rawTitle);
        }

        private static string GetRawTitle(GuiHandbookPage page, bool allowCachedItemStackTitle)
        {
            return page switch
            {
                GuiHandbookGroupedItemstackPage groupedPage when !string.IsNullOrWhiteSpace(groupedPage.Name) => groupedPage.Name,
                GroupHandbookPage groupPage when !string.IsNullOrWhiteSpace(groupPage.DisplayName) => groupPage.DisplayName,
                GuiHandbookItemStackPage itemPage when allowCachedItemStackTitle && !string.IsNullOrWhiteSpace(itemPage.TextCacheTitle) => itemPage.TextCacheTitle,
                GuiHandbookItemStackPage itemPage when itemPage.Stack != null => itemPage.Stack.GetName(),
                GuiHandbookCommandPage commandPage => commandPage.TextCacheTitle,
                GuiHandbookMealRecipePage mealPage when !string.IsNullOrWhiteSpace(mealPage.Title) => Lang.Get(mealPage.Title),
                GuiHandbookTextPage textPage when !string.IsNullOrWhiteSpace(textPage.Title) => Lang.Get(textPage.Title),
                _ => page.PageCode
            } ?? string.Empty;
        }

        private static string NormalizeTitle(string rawTitle)
        {
            if (string.IsNullOrWhiteSpace(rawTitle))
            {
                return string.Empty;
            }

            return rawTitle.ToSearchFriendly().ToLowerInvariant().Trim();
        }

        private static string GetNormalizedPageCode(GuiHandbookPage page)
        {
            string pageCode = page?.PageCode;
            if (string.IsNullOrWhiteSpace(pageCode))
            {
                return string.Empty;
            }

            return pageCode.ToLowerInvariant();
        }

        private static string lastParsedSearchText;
        private static SearchQuery lastParsedSearchQuery;
        private static bool hasLastParsedSearchQuery;

        /// <summary>
        /// Parses the search box text. Each filter pass asks for the same text several times
        /// (search UI update, then the filter itself), so the last result is reused.
        /// </summary>
        private static SearchQuery PrepareSearchTerms(string currentSearchText)
        {
            if (hasLastParsedSearchQuery && string.Equals(lastParsedSearchText, currentSearchText, StringComparison.Ordinal))
            {
                return lastParsedSearchQuery;
            }

            SearchQuery query = ParseSearchTerms(currentSearchText);
            lastParsedSearchText = currentSearchText;
            lastParsedSearchQuery = query;
            hasLastParsedSearchQuery = true;
            return query;
        }

        private static SearchQuery ParseSearchTerms(string currentSearchText)
        {
            if (string.IsNullOrWhiteSpace(currentSearchText))
            {
                return new SearchQuery(Array.Empty<SearchTerm>(), Array.Empty<SearchTerm>(), false, null);
            }

            bool hashFound = TryExtractCategorySegments(currentSearchText, out string rawCategoryName, out string beforeHash, out string afterCategory);
            string categoryName = NormalizeCategoryName(rawCategoryName);
            string searchPortion = CombineCategorySegments(beforeHash, afterCategory);

            if (string.IsNullOrWhiteSpace(searchPortion))
            {
                return new SearchQuery(Array.Empty<SearchTerm>(), Array.Empty<SearchTerm>(), false, categoryName);
            }

            string text = searchPortion.ToLowerInvariant();

            int startIndex = 0;
            while (startIndex < text.Length && char.IsWhiteSpace(text[startIndex]))
            {
                startIndex++;
            }

            if (startIndex > 0)
            {
                text = text.Substring(startIndex);
            }

            List<SearchTerm> includeTerms = new();
            List<SearchTerm> excludeTerms = new();
            StringBuilder builder = new();
            bool inQuotes = false;
            bool excludeNext = false;
            bool buildingExactMatch = false;
            bool currentTokenRequiresTitleMatch = false;

            void CommitCurrentToken(bool exactMatch, bool requiresTitleMatch)
            {
                if (builder.Length == 0)
                {
                    excludeNext = false;
                    buildingExactMatch = false;
                    currentTokenRequiresTitleMatch = false;
                    return;
                }

                string raw = builder.ToString();
                builder.Clear();

                bool requiresCodeMatch = false;
                bool isRequired = false;
                bool usesVanillaSearch = false;

                while (!string.IsNullOrEmpty(raw))
                {
                    char prefix = raw[0];
                    if (prefix == '+')
                    {
                        if (raw.Length == 1)
                        {
                            excludeNext = false;
                            buildingExactMatch = false;
                            currentTokenRequiresTitleMatch = false;
                            return;
                        }

                        raw = raw.Substring(1);
                        isRequired = true;
                        continue;
                    }

                    if (prefix == '=')
                    {
                        if (raw.Length == 1)
                        {
                            excludeNext = false;
                            buildingExactMatch = false;
                            currentTokenRequiresTitleMatch = false;
                            return;
                        }

                        raw = raw.Substring(1);
                        requiresCodeMatch = true;
                        exactMatch = true;
                        requiresTitleMatch = false;
                        usesVanillaSearch = false;
                        continue;
                    }

                    if (prefix == '%')
                    {
                        if (raw.Length == 1)
                        {
                            excludeNext = false;
                            buildingExactMatch = false;
                            currentTokenRequiresTitleMatch = false;
                            return;
                        }

                        raw = raw.Substring(1);
                        requiresCodeMatch = true;
                        requiresTitleMatch = false;
                        usesVanillaSearch = false;

                        if (!string.IsNullOrEmpty(raw) && raw[0] == '%')
                        {
                            raw = raw.Substring(1);
                            exactMatch = true;
                        }
                        continue;
                    }

                    if (prefix == '?')
                    {
                        if (raw.Length == 1)
                        {
                            excludeNext = false;
                            buildingExactMatch = false;
                            currentTokenRequiresTitleMatch = false;
                            return;
                        }

                        raw = raw.Substring(1);
                        usesVanillaSearch = true;
                        continue;
                    }

                    break;
                }

                if (requiresCodeMatch)
                {
                    usesVanillaSearch = false;
                }

                if (usesVanillaSearch)
                {
                    requiresTitleMatch = false;
                }

                string term = requiresCodeMatch
                    ? NormalizePageCode(raw)
                    : raw.ToSearchFriendly().Trim();
                if (term.Length == 0)
                {
                    excludeNext = false;
                    buildingExactMatch = false;
                    currentTokenRequiresTitleMatch = false;
                    return;
                }

                if (excludeNext)
                {
                    excludeTerms.Add(new SearchTerm(term, exactMatch, requiresTitleMatch, requiresCodeMatch, usesVanillaSearch: usesVanillaSearch));
                }
                else
                {
                    includeTerms.Add(new SearchTerm(term, exactMatch, requiresTitleMatch, requiresCodeMatch, isRequired, usesVanillaSearch));
                }

                excludeNext = false;
                buildingExactMatch = false;
                currentTokenRequiresTitleMatch = false;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];

                if (ch == '"')
                {
                    if (inQuotes)
                    {
                        if (currentTokenRequiresTitleMatch && i + 1 < text.Length && text[i + 1] == '"')
                        {
                            CommitCurrentToken(true, true);
                            inQuotes = false;
                            i++;
                        }
                        else
                        {
                            CommitCurrentToken(true, currentTokenRequiresTitleMatch);
                            inQuotes = false;
                        }
                        currentTokenRequiresTitleMatch = false;
                    }
                    else
                    {
                        if (builder.Length > 0)
                        {
                            CommitCurrentToken(false, currentTokenRequiresTitleMatch);
                        }

                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            inQuotes = true;
                            buildingExactMatch = true;
                            currentTokenRequiresTitleMatch = true;
                            i++;
                        }
                        else
                        {
                            inQuotes = true;
                            buildingExactMatch = true;
                            currentTokenRequiresTitleMatch = false;
                        }
                    }
                }
                else if (!inQuotes && char.IsWhiteSpace(ch))
                {
                    if (builder.Length > 0)
                    {
                        CommitCurrentToken(false, currentTokenRequiresTitleMatch);
                    }
                }
                else if (!inQuotes && ch == '!')
                {
                    if (builder.Length == 0)
                    {
                        excludeNext = true;
                    }
                    else
                    {
                        builder.Append(ch);
                    }
                }
                else
                {
                    builder.Append(ch);
                }
            }

            if (builder.Length > 0)
            {
                CommitCurrentToken(buildingExactMatch, currentTokenRequiresTitleMatch);
            }

            bool containsOr = false;
            bool containsAnd = false;
            for (int i = includeTerms.Count - 1; i >= 0; i--)
            {
                SearchTerm term = includeTerms[i];
                if (!term.IsExactMatch && term.Term == "or")
                {
                    includeTerms.RemoveAt(i);
                    containsOr = true;
                }
                else if (!term.IsExactMatch && term.Term == "and")
                {
                    includeTerms.RemoveAt(i);
                    containsAnd = true;
                }
            }

            SearchTerm[] includes = includeTerms.ToArray();
            SearchTerm[] excludes = excludeTerms.ToArray();

            int optionalCount = 0;
            for (int i = 0; i < includes.Length; i++)
            {
                if (!includes[i].IsRequired)
                {
                    optionalCount++;
                }
            }

            bool categoryBuilderMode = hashFound && string.IsNullOrWhiteSpace(beforeHash);
            if (categoryBuilderMode)
            {
                includes = ForceExactTerms(includes);
                excludes = ForceExactTerms(excludes);
            }

            bool requireAllMatches = false;
            if (!hashFound && !containsOr)
            {
                if (optionalCount > 1 || (containsAnd && optionalCount > 0))
                {
                    requireAllMatches = true;
                }
            }

            return new SearchQuery(includes, excludes, requireAllMatches, categoryName);

            static SearchTerm[] ForceExactTerms(SearchTerm[] terms)
            {
                if (terms == null || terms.Length == 0)
                {
                    return terms ?? Array.Empty<SearchTerm>();
                }

                SearchTerm[] copy = new SearchTerm[terms.Length];
                for (int i = 0; i < terms.Length; i++)
                {
                    SearchTerm term = terms[i];
                    bool isExactMatch = term.RequiresPageCodeMatch ? term.IsExactMatch : true;
                    bool useVanillaSearch = term.UsesVanillaSearch;
                    bool requireWholeWord = term.RequiresWholeWordVanillaMatch || useVanillaSearch;
                    copy[i] = new SearchTerm(term.Term, isExactMatch, term.RequiresTitleMatch, term.RequiresPageCodeMatch, term.IsRequired, useVanillaSearch, requireWholeWord);
                }

                return copy;
            }
        }

        private static HashSet<string> ExtractWords(string text)
        {
            HashSet<string> words = new(StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrEmpty(text))
            {
                return words;
            }

            StringBuilder builder = new();

            foreach (char ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(ch);
                }
                else
                {
                    AddWordFromBuilder(builder, words);
                }
            }

            AddWordFromBuilder(builder, words);

            return words;
        }

        private static List<string> ExtractOrderedWordsPreservingCase(string text)
        {
            List<string> words = new();

            if (string.IsNullOrWhiteSpace(text))
            {
                return words;
            }

            StringBuilder builder = new();

            foreach (char ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(ch);
                }
                else if (builder.Length > 0)
                {
                    words.Add(builder.ToString());
                    builder.Clear();
                }
            }

            if (builder.Length > 0)
            {
                words.Add(builder.ToString());
            }

            return words;
        }

        private static List<string> ExtractOrderedPageCodeWords(string pageCode)
        {
            List<string> words = new();

            if (string.IsNullOrWhiteSpace(pageCode))
            {
                return words;
            }

            string[] segments = pageCode.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string segment in segments)
            {
                string trimmed = segment.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    words.Add(trimmed);
                }
            }

            return words;
        }

        private static bool TitlesMatchAllowingOneWordDifference(IList<string> selectedWords, IList<string> candidateWords, out int differingIndex)
        {
            differingIndex = -1;

            if (selectedWords == null || candidateWords == null || selectedWords.Count != candidateWords.Count)
            {
                return false;
            }

            for (int i = 0; i < selectedWords.Count; i++)
            {
                string left = selectedWords[i];
                string right = candidateWords[i];

                if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (differingIndex >= 0)
                {
                    differingIndex = -1;
                    return false;
                }

                differingIndex = i;
            }

            return true;
        }
    }
}
