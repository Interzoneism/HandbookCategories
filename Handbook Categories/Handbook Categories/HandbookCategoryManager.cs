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
        private const string CategoryCodePrefix = "handbookcategories-";
        private const string TranslationPrefix = "handbookcategories:tab-";

        internal const string RecipesOnlyToggleTranslationKey = "enhancedhandbook:toggle-recipes-only";
        internal const string OriginalSearchToggleTranslationKey = "enhancedhandbook:toggle-original-search";
        private const string CreateCategoryButtonTranslationKey = "enhancedhandbook:button-create-category";
        private const string UpdateCategoryButtonTranslationKey = "enhancedhandbook:button-update-category";
        private const string DeleteCategoryButtonTranslationKey = "enhancedhandbook:button-delete-category";
        private const string CreateCategoryPromptTitleTranslationKey = "enhancedhandbook:dialog-create-category-title";
        private const string CreateCategoryPromptMessageTranslationKey = "enhancedhandbook:dialog-create-category-message";
        private const string CreateCategoryPromptPlaceholderTranslationKey = "enhancedhandbook:dialog-create-category-placeholder";
        private const string CreateCategoryPromptOkTranslationKey = "enhancedhandbook:dialog-create-category-ok";
        private const string CreateCategoryPromptCancelTranslationKey = "enhancedhandbook:dialog-create-category-cancel";
        private const string AddSearchResultsToggleTranslationKey = "enhancedhandbook:toggle-add-search-results";
        private const string SearchPrefixTooltipTranslationKey = "enhancedhandbook:tooltip-search-prefixes";
        private const string RenameCategoryButtonTranslationKey = "enhancedhandbook:button-rename-category";
        private const string RecipesOnlyTooltipTranslationKey = "enhancedhandbook:tooltip-recipes-only";
        private const string OriginalSearchTooltipTranslationKey = "enhancedhandbook:tooltip-original-search";
        private const string CreateCategoryTooltipTranslationKey = "enhancedhandbook:tooltip-create-category";
        private const string SetupDialogTitleTranslationKey = "enhancedhandbook:dialog-setup-title";
        private const string SetupDialogOkTranslationKey = "enhancedhandbook:dialog-setup-ok";
        private const string RenameCategoryPromptTitleTranslationKey = "enhancedhandbook:dialog-rename-category-title";
        internal const int MaxCategoryNameLength = 20;
        private const double CreateButtonMinimumWidth = 60.0;
        private const double CreateButtonCloseSpacing = 10.0;
        internal const string VanillaCloseButtonLangKey = "Close Handbook";
        internal const string CloseButtonLangKey = "general-close";
        private const long RowHighlightDurationMs = 2000L;

        private static readonly int CollapseHighlightColor = ColorUtil.ToRgba(160, 255, 230, 0);
        private static readonly int RestoreHighlightColor = ColorUtil.ToRgba(160, 80, 140, 255);

        private const string GroupCategoryCodePrefix = "handbookcategories-groupcat-";
        private const string GroupPageCodePrefix = "handbookcategories-grouppage-";
        private const string EverythingCategoryKey = "\0";
        private const string DefaultGroupName = "Group";
        private const string WoodGroupHiddenCodePrefix = GroupCategoryCodePrefix + "woodvariant-";
        private const string WoodGroupPageCodePrefix = GroupPageCodePrefix + "woodvariant-";
        private const string WoodGroupDisplayCategoryName = "Wood Variants";
        private static readonly string WoodGroupDisplayCategoryCode = string.Concat(CategoryCodePrefix, Sanitize(WoodGroupDisplayCategoryName));
        private const string StoneGroupHiddenCodePrefix = GroupCategoryCodePrefix + "stonevariant-";
        private const string StoneGroupPageCodePrefix = GroupPageCodePrefix + "stonevariant-";
        private const string StoneGroupDisplayCategoryName = "Stone Variants";
        private static readonly string StoneGroupDisplayCategoryCode = string.Concat(CategoryCodePrefix, Sanitize(StoneGroupDisplayCategoryName));
        private const string CeramicGroupHiddenCodePrefix = GroupCategoryCodePrefix + "ceramicvariant-";
        private const string CeramicGroupPageCodePrefix = GroupPageCodePrefix + "ceramicvariant-";
        private const string CeramicGroupDisplayCategoryName = "Ceramic Variants";
        private static readonly string CeramicGroupDisplayCategoryCode = string.Concat(CategoryCodePrefix, Sanitize(CeramicGroupDisplayCategoryName));
        private const string DefaultHandbookGroupHiddenCodePrefix = GroupCategoryCodePrefix + "default-";
        private const string DefaultHandbookGroupPageCodePrefix = GroupPageCodePrefix + "default-";
        private const int DefaultHandbookGroupMaximumSize = 48;
        private const int InheritedTaxonomyMinimumSize = DefaultHandbookGroupMaximumSize + 1;
        private const string ArmorSetTranslationKey = "enhancedhandbook:group-armor-set";
        private const string GroupPartTranslationKey = "enhancedhandbook:group-part";
        // "Grouped Recipes" (was "Everything (Auto)"): grid-craftable items in broad groups with
        // subgroups. It is rebuilt from scratch, so players can't file their own groups there.
        // The code keeps the old name so existing configs and saved tab state still match.
        private const string EverythingGroupsDisplayCategoryName = "Grouped Recipes";
        private const string EverythingGroupsLegacyCategoryName = "Everything (Groups)";
        private static readonly string EverythingGroupsDisplayCategoryCode = string.Concat(CategoryCodePrefix, Sanitize(EverythingGroupsLegacyCategoryName));

        private static readonly Dictionary<string, List<GuiHandbookPage>> pagesByCategory = new();
        private static readonly Dictionary<string, string> displayNameByCategory = new();
        private static readonly Dictionary<string, string> translationKeyByCategory = new();
        private static readonly List<string> orderedCategories = new();
        private static readonly Dictionary<string, double[]> tabBackgroundByCategory = new();
        private static readonly Dictionary<GuiHandbookPage, string> englishNormalizedTitleByPage = new();
        // The page list the title/search caches were built from; see RebuildCategories.
        private static List<GuiHandbookPage> pageCacheSource;
        // The page list the Grouped Recipes plan was computed from (see GroupedRecipes.cs).
        private static List<GuiHandbookPage> defaultGroupInfosSource;
        private static int defaultGroupInfosSourceCount = -1;
        private static int pageCacheSourceCount = -1;
        private static bool pageCacheUsedEnglishFallback;

        // Per-page search data (normalized titles, searchable text and word set). Building this
        // is the expensive part of matching a page, and it used to be rebuilt for every page on
        // every keystroke. Pages are categorized on the page-loading thread, so this is concurrent.
        // Idea adapted from BetterHandbook's handbook search cache (garward, MIT License).
        private static readonly ConcurrentDictionary<GuiHandbookPage, PageSearchData> pageSearchDataCache = new();
        private static readonly Dictionary<GuiHandbookPage, RowHighlight> rowHighlights = new();
        private static readonly List<GroupHandbookPage> activeGroupPages = new();
        private static readonly Dictionary<GuiHandbookPage, List<GroupHandbookPage>> groupsByMemberPage = new();
        private static readonly Dictionary<string, GroupHandbookPage> groupByHiddenCategoryCode = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<GroupHandbookPage>> groupPagesByDisplayCategory = new(StringComparer.Ordinal);
        private static readonly Dictionary<GuiDialogHandbook, PendingGroupCreation> pendingGroupCreations = new();
        private static readonly Dictionary<GuiDialogHandbook, Stack<NavigationEntry>> navigationHistory = new();
        private static readonly Dictionary<string, WoodVariantGroupBuilder> woodVariantGroupsByKey = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> woodVariantGroupAliases = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, StoneVariantGroupBuilder> stoneVariantGroupsByKey = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> stoneVariantGroupAliases = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, CeramicVariantGroupBuilder> ceramicVariantGroupsByKey = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> ceramicVariantGroupAliases = new(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] variantAliasPrefixesToStrip = { "block-", "item-" };
        private static readonly string[] woodVariantIgnoredPrefixes = { "clutter-", "block-clutter-" };
        private static readonly string[] stoneVariantIgnoredPrefixes = { "clutter-", "block-clutter-" };
        private static readonly string[] ceramicVariantIgnoredPrefixes = { "clutter-", "block-clutter-" };
        private static readonly string[] woodVariantTrailingDescriptors = { "wood", "timber" };
        private static readonly string[] stoneVariantTrailingDescriptors = { "stone", "rock" };
        private static readonly string[] ceramicVariantTrailingDescriptors = { "ceramic", "clay" };
        private static readonly string[] stoneVariantCompoundPrefixesToStrip = { "bone" };
        private static readonly FieldInfo ShownPagesField = typeof(GuiDialogHandbook).GetField("shownHandbookPages", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ListHeightField = typeof(GuiDialogHandbook).GetField("listHeight", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo OverviewGuiField = typeof(GuiDialogHandbook).GetField("overviewGui", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BrowseHistoryField = typeof(GuiDialogHandbook).GetField("browseHistory", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo CurrentSearchTextField = typeof(GuiDialogHandbook).GetField("currentSearchText", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VerticalTabsField = typeof(GuiElementVerticalTabs).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static int nextGroupId = 1;
        private static string lastCreatedGroupName;
        private static HandbookGroupConfig groupConfig = HandbookGroupConfig.CreateDefault();
        private static readonly Dictionary<string, HandbookGroupConfigEntry> groupConfigEntriesByHiddenCode = new(StringComparer.Ordinal);
        // How each configured group's "items" list was resolved on the last load (which pages came
        // from wildcards, which codes had no page). Used so saving a group keeps the player's wildcards.
        private static readonly Dictionary<string, GroupItemResolution> groupItemResolutionByHiddenCode = new(StringComparer.Ordinal);

        private const string EnglishLocaleCode = "en";
        private static bool usingDefaultEnglishWordCategories;

        internal const string CreateCategoryButtonKey = "handbookcategories-create-button";

        internal const string RecipesOnlyToggleKey = "handbookcategories-recipes-toggle";
        internal const string OriginalSearchToggleKey = "handbookcategories-original-search-toggle";
        private static bool onlyGridPages = false;

        private static bool useOriginalSearch = false;

        private static bool customCategoriesEnabled;

        private static bool groupsEnabled;

        private static bool showRecipesOnlyButton;

        private static bool hasUnseenFeatures;
        private static bool showOriginalSearchToggle = true;
        private static bool showTutorialTab = true;
        private static bool showBlocksAndItemsTab = true;
        private static bool showGuidesTab = true;
        private static bool enableDragAndDrop = true;
        private static bool enableFastReopen = true;
        private static bool enableSlideshowScroll = true;
        private static bool enableLookup = true;
        private static bool enableCreatedByRecipeIndex = true;
        private static int overviewLayoutVersion;
        private static bool enableGroupCreationHotkeys = false;
        private static bool createVariantCategories = false;
        private static bool createEverythingGrouped = false;

        private static readonly FieldInfo composerInteractiveElementsField = typeof(GuiComposer).GetField("interactiveElements", BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool categoriesInitialized;
        private static bool categoriesDirty = true;

        private static readonly HashSet<string> gridRecipePageCodes = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, HashSet<string>> vanillaSearchExtrasByPageCode = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> recipesOnlyExemptCategories = new(StringComparer.OrdinalIgnoreCase)
        {
            "tutorial",
            "blocksitems",
            "stack",
            "guide",
            "guides"
        };

        private static readonly AssetLocation WoodWorldPropertyCode = new("worldproperties/block/wood.json");
        private static readonly HashSet<string> knownWoodVariantNames = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> woodVariantDisplayNameByCode = new(StringComparer.OrdinalIgnoreCase);
        private static bool woodVariantsLoaded;
        private static readonly Dictionary<string, string> woodVariantFallbacks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["acacia"] = "Acacia",
            ["baldcypress"] = "Bald Cypress",
            ["birch"] = "Birch",
            ["ebony"] = "Ebony",
            ["kapok"] = "Kapok",
            ["larch"] = "Larch",
            ["maple"] = "Maple",
            ["oak"] = "Oak",
            ["pine"] = "Pine",
            ["purpleheart"] = "Purpleheart",
            ["redwood"] = "Redwood",
            ["walnut"] = "Walnut"
        };

        private static readonly AssetLocation StoneWorldPropertyCode = new("worldproperties/block/rock.json");
        private static readonly HashSet<string> knownStoneVariantNames = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> stoneVariantDisplayNameByCode = new(StringComparer.OrdinalIgnoreCase);
        private static bool stoneVariantsLoaded;
        private static readonly Dictionary<string, string> compoundStoneVariantFallbacks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["redmarble"] = "Pink Marble",
            ["greenmarble"] = "Green Marble",
            ["whitemarble"] = "White Marble"
        };
        private static readonly Dictionary<string, string> ceramicVariantDisplayNameByCode = new(StringComparer.OrdinalIgnoreCase);
        private static bool ceramicVariantsLoaded;
        private static readonly Dictionary<string, string> ceramicVariantColorMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["black"] = "black",
            ["brown"] = "brown",
            ["cream"] = "cream",
            ["fire"] = "fireclay",
            ["fireclay"] = "fireclay",
            ["gray"] = "gray",
            ["grey"] = "gray",
            ["orange"] = "orange",
            ["red"] = "red",
            ["tan"] = "tan",
        };

        internal static bool RecipesOnlyEnabled => onlyGridPages;

        internal static bool OriginalSearchEnabled => useOriginalSearch;

        internal static bool CustomCategoriesEnabled => customCategoriesEnabled;

        internal static bool GroupsEnabled => groupsEnabled;

        internal static bool ShowRecipesOnlyButton => showRecipesOnlyButton;

        /// <summary>True while the Enhanced Handbook panel lists an optional feature the player hasn't looked at yet.</summary>
        internal static bool HasUnseenFeatures => hasUnseenFeatures;

        /// <summary>Clicks and Back presses inside the list need our handling whenever groups or drag-and-drop exist.</summary>
        internal static bool ListInteractionsEnabled => enableDragAndDrop || groupsEnabled;

        internal static bool ShouldShowOriginalSearchToggle => showOriginalSearchToggle;

        internal static bool DragAndDropEnabled => enableDragAndDrop;

        internal static bool FastReopenEnabled => enableFastReopen;

        internal static bool SlideshowScrollEnabled => enableSlideshowScroll;

        /// <summary>R/U lookup keys and the "Show everything from this mod" page link.</summary>
        internal static bool LookupEnabled => enableLookup;

        internal static bool CreatedByRecipeIndexEnabled => enableCreatedByRecipeIndex;

        /// <summary>Changes whenever categories or tab layout may have changed.</summary>
        internal static int OverviewLayoutVersion => overviewLayoutVersion;

        /// <summary>True when the next genTabs call will rebuild categories (and so the tabs).</summary>
        internal static bool CategoriesNeedRebuild => categoriesDirty || !categoriesInitialized;

        internal static bool GroupCreationHotkeysEnabled => enableGroupCreationHotkeys;

        internal static bool TrySetRecipesOnly(bool enabled)
        {
            if (onlyGridPages == enabled)
            {
                return false;
            }

            onlyGridPages = enabled;
            StoreRecipesOnlySetting();
            MarkCategoriesDirty();
            return true;
        }

        internal static bool TrySetOriginalSearch(bool enabled)
        {
            if (useOriginalSearch == enabled)
            {
                return false;
            }

            useOriginalSearch = enabled;

            // The quick toggle and the "Smarter search" switch in the Enhanced Handbook panel are the same setting.
            if (capi != null)
            {
                HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                    ?? HandbookCategoriesConfig.CreateDefault();
                if (config.EnhancedSearch == enabled)
                {
                    config.EnhancedSearch = !enabled;
                    capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
                    RememberConfigFileTimes();
                }
            }

            return true;
        }

        /// <summary>Called by the Enhanced Handbook panel when it closes, so the "new" marker on the Customize button goes away.</summary>
        internal static void SetHasUnseenFeatures(bool value)
        {
            if (hasUnseenFeatures == value)
            {
                return;
            }

            hasUnseenFeatures = value;
            overviewLayoutVersion++;
        }

        internal static void MarkCategoriesDirty()
        {
            categoriesDirty = true;
        }

        private static void StoreRecipesOnlySetting()
        {
            if (capi == null)
            {
                return;
            }

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName);

            if (config == null)
            {
                config = LoadDefaultConfiguration() ?? HandbookCategoriesConfig.CreateDefault();
            }

            if (config == null || config.OnlyGridPages == onlyGridPages)
            {
                return;
            }

            config.OnlyGridPages = onlyGridPages;
            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            RememberConfigFileTimes();
        }

        internal static void RequestTabsRebuild()
        {
            if (capi?.Gui == null)
            {
                return;
            }

            capi.Event.EnqueueMainThreadTask(() =>
            {
                if (capi?.Gui?.OpenedGuis == null)
                {
                    return;
                }

                foreach (GuiDialogSurvivalHandbook dialog in capi.Gui.OpenedGuis.OfType<GuiDialogSurvivalHandbook>())
                {
                    HandbookCategoryPatches.RebuildTabs(dialog);
                }
            }, "handbookcategories-rebuildtabs-toggle");
        }

        private sealed class WordCategoryDefinition
        {
            private readonly double[] tabBackgroundColor;
            private readonly SearchTerm[] includeTerms;
            private readonly SearchTerm[] excludeTerms;

            internal WordCategoryDefinition(
                string categoryName,
                string sanitizedName,
                string[] matchWords,
                string[] matchPhrases,
                string[] matchTitleWords,
                string[] forbiddenWords,
                string[] forbiddenPhrases,
                string[] forbiddenTitleWords,
                double[] backgroundColor)
            {
                CategoryName = categoryName ?? string.Empty;
                SanitizedName = sanitizedName ?? string.Empty;
                CategoryCode = $"{CategoryCodePrefix}{SanitizedName}";
                TranslationKey = $"{TranslationPrefix}{SanitizedName}";
                MatchWords = matchWords ?? Array.Empty<string>();
                MatchPhrases = matchPhrases ?? Array.Empty<string>();
                MatchTitleWords = matchTitleWords ?? Array.Empty<string>();
                ForbiddenWords = forbiddenWords ?? Array.Empty<string>();
                ForbiddenPhrases = forbiddenPhrases ?? Array.Empty<string>();
                ForbiddenTitleWords = forbiddenTitleWords ?? Array.Empty<string>();
                tabBackgroundColor = NormalizeColor(backgroundColor);

                includeTerms = BuildSearchTerms(MatchWords, MatchPhrases, MatchTitleWords);
                excludeTerms = BuildSearchTerms(ForbiddenWords, ForbiddenPhrases, ForbiddenTitleWords);
            }

            internal string CategoryName { get; }

            internal string SanitizedName { get; }

            internal string CategoryCode { get; }

            internal string TranslationKey { get; }

            internal string[] MatchWords { get; }

            internal string[] MatchPhrases { get; }

            internal string[] MatchTitleWords { get; }

            internal string[] ForbiddenWords { get; }

            internal string[] ForbiddenPhrases { get; }

            internal string[] ForbiddenTitleWords { get; }

            internal double[] BackgroundColor => (double[])tabBackgroundColor.Clone();

            internal bool HasSearchTerms
            {
                get
                {
                    if (includeTerms == null || includeTerms.Length == 0)
                    {
                        return false;
                    }

                    for (int i = 0; i < includeTerms.Length; i++)
                    {
                        if (!includeTerms[i].IsRequired)
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }

            internal bool MatchesPage(GuiHandbookPage page, string normalizedTitle, string searchableContent, HashSet<string> searchableWords)
            {
                if (page == null || includeTerms.Length == 0)
                {
                    return false;
                }

                for (int i = 0; i < excludeTerms.Length; i++)
                {
                    if (MatchesTerm(page, normalizedTitle, excludeTerms[i], searchableContent, searchableWords, out _))
                    {
                        return false;
                    }
                }

                bool hasOptionalTerms = false;
                bool optionalMatchFound = false;

                for (int i = 0; i < includeTerms.Length; i++)
                {
                    SearchTerm term = includeTerms[i];
                    if (term.IsRequired)
                    {
                        if (!MatchesTerm(page, normalizedTitle, term, searchableContent, searchableWords, out _))
                        {
                            return false;
                        }

                        continue;
                    }

                    hasOptionalTerms = true;
                    if (MatchesTerm(page, normalizedTitle, term, searchableContent, searchableWords, out _))
                    {
                        optionalMatchFound = true;
                    }
                }

                if (!hasOptionalTerms)
                {
                    return false;
                }

                return optionalMatchFound;
            }

            private static double[] NormalizeColor(double[] color)
            {
                if (color == null || color.Length < 4)
                {
                    return HandbookCategoryColors.GetDefaultBackgroundColor();
                }

                double[] copy = new double[4];
                Array.Copy(color, copy, 4);
                return copy;
            }

            private static SearchTerm[] BuildSearchTerms(string[] words, string[] phrases, string[] titleMatchWords)
            {
                if ((words == null || words.Length == 0)
                    && (phrases == null || phrases.Length == 0)
                    && (titleMatchWords == null || titleMatchWords.Length == 0))
                {
                    return Array.Empty<SearchTerm>();
                }

                List<SearchTerm> terms = new();
                HashSet<string> seen = new(StringComparer.Ordinal);

                static void AddTerms(IEnumerable<string> source, List<SearchTerm> target, HashSet<string> seenCache, bool requiresTitleMatch)
                {
                    if (source == null)
                    {
                        return;
                    }

                    foreach (string raw in source)
                    {
                        if (string.IsNullOrWhiteSpace(raw))
                        {
                            continue;
                        }

                        string trimmed = raw.Trim();
                        bool isRequired = false;
                        if (trimmed.Length > 0 && trimmed[0] == '+')
                        {
                            isRequired = true;
                            trimmed = trimmed.Substring(1);
                        }

                        bool requiresCodeMatch = false;
                        bool requiresExactCodeMatch = false;

                        if (trimmed.Length > 0)
                        {
                            if (trimmed[0] == '=')
                            {
                                requiresCodeMatch = true;
                                requiresExactCodeMatch = true;
                                trimmed = trimmed.Substring(1);
                            }
                            else if (trimmed[0] == '%')
                            {
                                requiresCodeMatch = true;
                                trimmed = trimmed.Substring(1);

                                if (trimmed.Length > 0 && trimmed[0] == '%')
                                {
                                    requiresExactCodeMatch = true;
                                    trimmed = trimmed.Substring(1);
                                }
                            }
                        }

                        string normalized = requiresCodeMatch
                            ? NormalizePageCode(trimmed)
                            : NormalizeSearchTerm(trimmed);

                        if (requiresCodeMatch)
                        {
                            if (normalized.Length == 0)
                            {
                                continue;
                            }
                        }

                        if (normalized.Length == 0)
                        {
                            continue;
                        }

                        string cacheKey = requiresCodeMatch
                            ? requiresExactCodeMatch ? $"code-exact:{normalized}" : $"code:{normalized}"
                            : requiresTitleMatch ? $"title:{normalized}" : $"term:{normalized}";
                        if (isRequired)
                        {
                            cacheKey = $"required:{cacheKey}";
                        }
                        if (!seenCache.Add(cacheKey))
                        {
                            continue;
                        }

                        bool isExactMatch = !requiresCodeMatch || requiresExactCodeMatch;
                        target.Add(new SearchTerm(normalized, isExactMatch, requiresTitleMatch, requiresCodeMatch, isRequired));
                    }
                }

                AddTerms(words, terms, seen, requiresTitleMatch: false);
                AddTerms(phrases, terms, seen, requiresTitleMatch: false);
                AddTerms(titleMatchWords, terms, seen, requiresTitleMatch: true);

                return terms.ToArray();
            }

            private static string NormalizeSearchTerm(string term)
            {
                if (string.IsNullOrWhiteSpace(term))
                {
                    return string.Empty;
                }

                return term.ToSearchFriendly().ToLowerInvariant().Trim();
            }
        }

        private sealed class HiddenPageEntry
        {
            internal HiddenPageEntry(GuiHandbookPage page, int index)
            {
                Page = page;
                Index = index;
            }

            internal GuiHandbookPage Page { get; }

            internal int Index { get; }
        }

        private sealed class RowHighlight
        {
            internal RowHighlight(int color, long expiresAtMs)
            {
                Color = color;
                ExpiresAtMs = expiresAtMs;
            }

            internal int Color { get; }

            internal long ExpiresAtMs { get; }
        }

        private sealed class PendingGroupCreation
        {
            internal PendingGroupCreation(
                GuiDialogHandbook dialog,
                GuiComposer overviewGui,
                GuiElementFlatList searchList,
                List<IFlatListItem> shownPages,
                List<GuiHandbookPage> members,
                int insertIndex,
                string displayCategoryCode,
                GuiHandbookPage selectedPage)
            {
                Dialog = dialog;
                OverviewGui = overviewGui;
                SearchList = searchList;
                ShownPages = shownPages;
                Members = members;
                InsertIndex = insertIndex;
                DisplayCategoryCode = displayCategoryCode;
                SelectedPage = selectedPage;
            }

            internal GuiDialogHandbook Dialog { get; }

            internal GuiComposer OverviewGui { get; }

            internal GuiElementFlatList SearchList { get; }

            internal List<IFlatListItem> ShownPages { get; }

            internal List<GuiHandbookPage> Members { get; }

            internal int InsertIndex { get; }

            internal string DisplayCategoryCode { get; set; }

            internal GuiHandbookPage SelectedPage { get; }

            /// <summary>
            /// The group whose contents were on screen when the new group was requested, if any.
            /// The picked pages are moved out of it and the new group is placed next to it.
            /// </summary>
            internal GroupHandbookPage SourceGroup { get; set; }
        }

        private readonly struct WeightedHandbookPage
        {
            internal GuiHandbookPage Page { get; init; }

            internal float Weight { get; init; }

            internal int SortHint { get; init; }
        }

        internal sealed class NavigationEntry
        {
            private NavigationEntry(
                bool isDetail,
                GuiHandbookPage detailPage,
                string categoryCode,
                string activeTabCategoryCode,
                string searchText,
                float scrollPosition,
                string enteredGroupHiddenCode)
            {
                IsDetail = isDetail;
                DetailPage = detailPage;
                CategoryCode = categoryCode;
                ActiveTabCategoryCode = activeTabCategoryCode;
                SearchText = searchText ?? string.Empty;
                ScrollPosition = scrollPosition;
                EnteredGroupHiddenCode = enteredGroupHiddenCode;
            }

            internal static NavigationEntry ForOverview(
                string categoryCode,
                string activeTabCategoryCode,
                string searchText,
                float scrollPosition,
                string enteredGroupHiddenCode = null)
            {
                return new NavigationEntry(
                    isDetail: false,
                    detailPage: null,
                    categoryCode: categoryCode,
                    activeTabCategoryCode: activeTabCategoryCode,
                    searchText: searchText,
                    scrollPosition: scrollPosition,
                    enteredGroupHiddenCode: enteredGroupHiddenCode);
            }

            internal static NavigationEntry ForDetail(GuiHandbookPage detailPage, float scrollPosition)
            {
                return new NavigationEntry(
                    isDetail: true,
                    detailPage: detailPage,
                    categoryCode: null,
                    activeTabCategoryCode: null,
                    searchText: null,
                    scrollPosition: scrollPosition,
                    enteredGroupHiddenCode: null);
            }

            internal bool IsDetail { get; }

            internal GuiHandbookPage DetailPage { get; }

            internal string CategoryCode { get; }

            internal string ActiveTabCategoryCode { get; }

            internal string SearchText { get; }

            internal float ScrollPosition { get; }

            internal string EnteredGroupHiddenCode { get; }
        }

        private readonly struct SearchQuery
        {
            internal SearchQuery(SearchTerm[] includeTerms, SearchTerm[] excludeTerms, bool requiresAllMatches, string categoryName)
            {
                IncludeTerms = includeTerms ?? Array.Empty<SearchTerm>();
                ExcludeTerms = excludeTerms ?? Array.Empty<SearchTerm>();

                int optionalCount = 0;
                if (IncludeTerms.Length > 0)
                {
                    for (int i = 0; i < IncludeTerms.Length; i++)
                    {
                        if (!IncludeTerms[i].IsRequired)
                        {
                            optionalCount++;
                        }
                    }
                }

                OptionalTermCount = optionalCount;
                RequiresAllMatches = requiresAllMatches && OptionalTermCount > 0;
                CategoryName = string.IsNullOrWhiteSpace(categoryName) ? null : categoryName;
            }

            internal SearchTerm[] IncludeTerms { get; }

            internal SearchTerm[] ExcludeTerms { get; }

            internal bool RequiresAllMatches { get; }

            internal int OptionalTermCount { get; }

            internal string CategoryName { get; }

            internal bool HasCategoryName => !string.IsNullOrWhiteSpace(CategoryName);

            internal bool HasFilters => IncludeTerms.Length > 0 || ExcludeTerms.Length > 0;

            internal bool HasOptionalTerms => OptionalTermCount > 0;
        }

        private readonly struct SearchTerm
        {
            internal SearchTerm(string term, bool isExactMatch, bool requiresTitleMatch, bool requiresPageCodeMatch, bool isRequired = false, bool usesVanillaSearch = false, bool requireWholeWordVanillaMatch = false)
            {
                Term = term;
                IsExactMatch = isExactMatch;
                RequiresTitleMatch = requiresTitleMatch;
                RequiresPageCodeMatch = requiresPageCodeMatch;
                IsRequired = isRequired;
                UsesVanillaSearch = usesVanillaSearch;
                RequiresWholeWordVanillaMatch = requireWholeWordVanillaMatch;
            }

            internal string Term { get; }

            internal bool IsExactMatch { get; }

            internal bool RequiresTitleMatch { get; }

            internal bool RequiresPageCodeMatch { get; }

            internal bool IsRequired { get; }

            internal bool UsesVanillaSearch { get; }

            internal bool RequiresWholeWordVanillaMatch { get; }
        }

        private static WordCategoryDefinition[] wordCategories = Array.Empty<WordCategoryDefinition>();

        private static ICoreClientAPI capi;
        private static GuiComposer trackedCreateButtonComposer;
        private static GuiElementTextButton trackedCreateButton;
        private static bool createCategoryPromptOpen;
        private static GuiElementTextButton trackedCloseButton;
        private static long createButtonListenerId;
        private static GuiDialogHandbook trackedHandbookDialog;

        internal static ICoreClientAPI ClientApi => capi;

        // Grouped Recipes is built from the grid recipes, so it needs them loaded too.
        internal static bool IsReady => capi?.World != null && (capi.World.GridRecipes != null || (!onlyGridPages && !createEverythingGrouped));

        internal static void Initialize(ICoreClientAPI api)
        {
            capi = api;
            HandbookCraftable.Initialize(api);
            categoriesInitialized = false;
            categoriesDirty = true;
            ResetWoodVariantCache();
            ResetStoneVariantCache();
            ResetCeramicVariantCache();
            ReloadConfiguration();

            if (capi?.Event != null)
            {
                if (createButtonListenerId != 0)
                {
                    capi.Event.UnregisterGameTickListener(createButtonListenerId);
                    createButtonListenerId = 0;
                }

                createButtonListenerId = capi.Event.RegisterGameTickListener(MonitorCreateButtonState, 50);
            }
        }

        internal static void ReloadConfiguration()
        {
            categoriesDirty = true;
            overviewLayoutVersion++;
            categoriesInitialized = false;
            englishNormalizedTitleByPage.Clear();
            pageSearchDataCache.Clear();
            pageCacheSource = null;
            ResetGroupedRecipesPlan();
            defaultGroupInfosSource = null;
            ResetStoneVariantCache();
            ResetCeramicVariantCache();

            if (capi == null)
            {
                wordCategories = Array.Empty<WordCategoryDefinition>();
                onlyGridPages = false;
                showOriginalSearchToggle = false;
                useOriginalSearch = false;
                customCategoriesEnabled = false;
                groupsEnabled = false;
                showRecipesOnlyButton = false;
                hasUnseenFeatures = false;
                showTutorialTab = false;
                showBlocksAndItemsTab = false;
                showGuidesTab = false;
                enableDragAndDrop = false;
                enableGroupCreationHotkeys = false;
                createVariantCategories = false;
                createEverythingGrouped = true;
                usingDefaultEnglishWordCategories = false;
                HandbookPageDragManager.SetEnabled(null, false);
                groupConfig = HandbookGroupConfig.CreateDefault();
                groupConfigEntriesByHiddenCode.Clear();
                ResetNextGroupIdFromConfig();
                return;
            }

            bool shouldStoreConfig = false;
            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName);

            if (config == null)
            {
                config = LoadDefaultConfiguration();
                shouldStoreConfig = true;
            }

            if (config == null)
            {
                config = HandbookCategoriesConfig.CreateDefault();
                shouldStoreConfig = true;
            }

            if (config.NeedsSaveAfterMigration)
            {
                shouldStoreConfig = true;
            }

            bool usingDefaultCategories = HasDefaultCategories(config);

            wordCategories = BuildWordCategories(config);

            if (wordCategories.Length == 0 && usingDefaultCategories)
            {
                config.Categories = CreateDefaultCategoriesForUserLanguage();
                wordCategories = BuildWordCategories(config);
                shouldStoreConfig = true;
                usingDefaultCategories = HasDefaultCategories(config);
            }

            // Each optional feature is gated by its master switch from the Enhanced Handbook panel,
            // so turning a feature off never deletes its settings (categories, groups, sub-options).
            customCategoriesEnabled = config.EnableCustomCategories;
            groupsEnabled = config.EnableGroups;
            showRecipesOnlyButton = config.ShowRecipesOnlyButton;

            if (!customCategoriesEnabled)
            {
                wordCategories = Array.Empty<WordCategoryDefinition>();
            }

            onlyGridPages = showRecipesOnlyButton && config.OnlyGridPages;
            showTutorialTab = !(customCategoriesEnabled && config.DisableTutorialTab);
            showBlocksAndItemsTab = !(customCategoriesEnabled && config.DisableBlocksAndItemsTab);
            showGuidesTab = !(customCategoriesEnabled && config.DisableGuidesTab);
            showOriginalSearchToggle = !config.DisableOriginalSearchButton;
            useOriginalSearch = !config.EnhancedSearch;
            enableDragAndDrop = (customCategoriesEnabled || groupsEnabled) && !config.DisableDragAndDrop;
            enableFastReopen = !config.DisableFastReopen;
            enableSlideshowScroll = !config.DisableSlideshowScroll;
            enableLookup = !config.DisableRecipeLookup;
            enableCreatedByRecipeIndex = !config.DisableCreatedByRecipeIndex;
            HandbookCraftable.ApplyConfig(config);
            enableGroupCreationHotkeys = groupsEnabled && config.EnableGroupCreationHotkeys;
            createVariantCategories = groupsEnabled && config.CreateVariantCategories;
            createEverythingGrouped = groupsEnabled && config.CreateEverythingGrouped;
            hasUnseenFeatures = HandbookFeatures.HasUnseenFeatures(config);
            // The drag manager also handles the SHIFT/CTRL-click group shortcuts, so it stays on for those.
            // Dragging itself is only hooked up when drag and drop is on (see InitOverviewGuiPostfix).
            HandbookPageDragManager.SetEnabled(capi, enableDragAndDrop || enableGroupCreationHotkeys);

            usingDefaultEnglishWordCategories = usingDefaultCategories;

            if (shouldStoreConfig)
            {
                capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            }

            LoadGroupConfiguration();
            RememberConfigFileTimes();
        }

        internal static bool ShouldDisplayVanillaTab(string categoryCode)
        {
            if (categoryCode == null)
            {
                return true;
            }

            if (categoryCode.Equals("tutorial", StringComparison.OrdinalIgnoreCase))
            {
                return showTutorialTab;
            }

            if (categoryCode.Equals("blocksitems", StringComparison.OrdinalIgnoreCase) || categoryCode.Equals("stack", StringComparison.OrdinalIgnoreCase))
            {
                return showBlocksAndItemsTab;
            }

            if (categoryCode.Equals("guides", StringComparison.OrdinalIgnoreCase) || categoryCode.Equals("guide", StringComparison.OrdinalIgnoreCase))
            {
                return showGuidesTab;
            }

            return true;
        }

        internal static void Clear()
        {
            overviewLayoutVersion++;
            pagesByCategory.Clear();
            displayNameByCategory.Clear();
            translationKeyByCategory.Clear();
            orderedCategories.Clear();
            tabBackgroundByCategory.Clear();
            englishNormalizedTitleByPage.Clear();
            pageSearchDataCache.Clear();
            pageCacheSource = null;
            ResetGroupedRecipesPlan();
            defaultGroupInfosSource = null;

            gridRecipePageCodes.Clear();
            vanillaSearchExtrasByPageCode.Clear();
            ResetWoodVariantCache();
            ResetStoneVariantCache();
            ResetCeramicVariantCache();
            rowHighlights.Clear();
            createVariantCategories = false;
            createEverythingGrouped = false;


            if (createButtonListenerId != 0)
            {
                capi?.Event?.UnregisterGameTickListener(createButtonListenerId);
                createButtonListenerId = 0;
            }

            trackedCreateButtonComposer = null;
            trackedCreateButton = null;
            trackedCloseButton = null;
            trackedHandbookDialog = null;
            categoriesInitialized = false;
            categoriesDirty = true;

            ClearGroupData();

            HandbookPageDragManager.Clear();

        }

        internal static bool HasCategories => orderedCategories.Count > 0;

        internal static IEnumerable<string> OrderedCategoryCodes => orderedCategories;
    }
}
