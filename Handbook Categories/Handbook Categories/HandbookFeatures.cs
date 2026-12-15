using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Config;

namespace Enhanced_Handbook
{
    /// <summary>
    /// The list of things a player can switch on or off in the Enhanced Handbook panel.
    ///
    /// Design rule: a feature is <see cref="HandbookFeature.OnByDefault"/> only when it is a pure
    /// improvement to the vanilla handbook (same look, same controls, just better or faster).
    /// Anything that adds UI, changes tabs or changes what a click or the mouse wheel does is opt-in.
    /// Opt-in features the player hasn't looked at yet get a "new" marker in the panel and on the
    /// handbook's Customize button, so they are discoverable without a chat message or a popup.
    /// </summary>
    internal static class HandbookFeatures
    {
        internal const string SearchId = "search";
        internal const string SpeedId = "speed";
        internal const string CategoriesId = "categories";
        internal const string GroupsId = "groups";
        internal const string RecipesOnlyId = "recipesonly";
        internal const string WheelScrollId = "wheelscroll";
        internal const string LookupId = "lookup";
        internal const string CraftableId = "craftable";

        private static List<HandbookFeature> all;

        internal static IReadOnlyList<HandbookFeature> All => all ??= Build();

        internal static IEnumerable<HandbookFeature> Recommended => All.Where(feature => feature.OnByDefault);

        internal static IEnumerable<HandbookFeature> Optional => All.Where(feature => !feature.OnByDefault);

        internal static bool IsUnseen(HandbookCategoriesConfig config, HandbookFeature feature)
        {
            if (config == null || feature == null || feature.OnByDefault)
            {
                return false;
            }

            return config.SeenFeatures == null
                || !config.SeenFeatures.Any(id => string.Equals(id, feature.Id, StringComparison.OrdinalIgnoreCase));
        }

        internal static bool HasUnseenFeatures(HandbookCategoriesConfig config)
        {
            return config != null && Optional.Any(feature => IsUnseen(config, feature));
        }

        /// <summary>Marks every feature as seen. Returns true when the config changed.</summary>
        internal static bool MarkAllSeen(HandbookCategoriesConfig config)
        {
            if (config == null)
            {
                return false;
            }

            config.SeenFeatures ??= new List<string>();
            bool changed = false;

            foreach (HandbookFeature feature in Optional)
            {
                if (IsUnseen(config, feature))
                {
                    config.SeenFeatures.Add(feature.Id);
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>Puts every feature back to its recommended state. Categories and groups themselves are kept.</summary>
        internal static void ApplyRecommended(HandbookCategoriesConfig config)
        {
            if (config == null)
            {
                return;
            }

            HandbookCategoriesConfig defaults = HandbookCategoriesConfig.CreateDefault();

            foreach (HandbookFeature feature in All)
            {
                feature.Set(config, feature.OnByDefault);

                foreach (HandbookFeatureOption option in feature.Options)
                {
                    option.Set(config, option.Get(defaults));
                }
            }

            config.OnlyGridPages = false;
        }

        internal static string Text(string key, string fallback)
        {
            string text = Lang.GetMatchingIfExists("enhancedhandbook:" + key);
            return string.IsNullOrWhiteSpace(text) ? fallback : text;
        }

        private static List<HandbookFeature> Build()
        {
            return new List<HandbookFeature>
            {
                new HandbookFeature(
                    SearchId,
                    "feature-search",
                    "Smarter search",
                    "Best matches first. Understands +word, !word, =code and more.",
                    onByDefault: true,
                    get: config => config.EnhancedSearch,
                    set: (config, on) => config.EnhancedSearch = on,
                    tooltipFallback: HandbookCategoryManager.GetSearchPrefixTooltip(),
                    options: new[]
                    {
                        new HandbookFeatureOption(
                            "option-search-quicktoggle",
                            "\"Orig. Search\" button in the handbook",
                            "Adds a button to switch between smarter and vanilla search without opening this panel.",
                            config => !config.DisableOriginalSearchButton,
                            (config, on) => config.DisableOriginalSearchButton = !on)
                    }),

                new HandbookFeature(
                    SpeedId,
                    "feature-speed",
                    "Faster handbook",
                    "Reopens instantly and builds \"Created by\" lists much faster.",
                    onByDefault: true,
                    get: config => !config.DisableFastReopen || !config.DisableCreatedByRecipeIndex,
                    set: (config, on) =>
                    {
                        config.DisableFastReopen = !on;
                        config.DisableCreatedByRecipeIndex = !on;
                    },
                    tooltipFallback: "Skipped automatically when BetterHandbook is installed, because it has its own versions.",
                    options: new[]
                    {
                        new HandbookFeatureOption(
                            "option-speed-reopen",
                            "Instant reopen",
                            "Keeps the handbook ready between openings instead of rebuilding it every time.",
                            config => !config.DisableFastReopen,
                            (config, on) => config.DisableFastReopen = !on),
                        new HandbookFeatureOption(
                            "option-speed-createdby",
                            "Fast \"Created by\" lists",
                            "Indexes crafting recipes once so item pages open faster.",
                            config => !config.DisableCreatedByRecipeIndex,
                            (config, on) => config.DisableCreatedByRecipeIndex = !on)
                    }),

                new HandbookFeature(
                    LookupId,
                    "feature-lookup",
                    "Recipe lookup keys",
                    "Hover any item and press R for its recipes or U for what it is used in.",
                    onByDefault: true,
                    get: config => !config.DisableRecipeLookup,
                    set: (config, on) => config.DisableRecipeLookup = !on,
                    tooltipFallback: "Works in your inventory, in chests and on handbook pages. In the handbook list it works when the search box isn't being typed in.\nU shows its results as a search, uses:item, and @mod in the search box lists everything from a mod.\nChange the keys in the game's Controls settings. When BetterHandbook is installed, U is left to BetterHandbook."),

                new HandbookFeature(
                    CategoriesId,
                    "feature-categories",
                    "Your own tabs",
                    "Coloured tabs you create. Drag items onto a tab to file them there.",
                    onByDefault: false,
                    get: config => config.EnableCustomCategories,
                    set: (config, on) =>
                    {
                        config.EnableCustomCategories = on;
                        if (on && (config.Categories == null || config.Categories.Count == 0))
                        {
                            config.Categories = new List<HandbookCategoryConfigEntry>
                            {
                                new HandbookCategoryConfigEntry { Name = "Bookmarks" }
                            };
                        }
                    },
                    tooltipFallback: "Starts with a Bookmarks tab. Use the Category button at the bottom of the handbook to create a new tab, or to modify or delete the open one.\nTyping #name in the search box adds the matching items to a tab.",
                    options: new[]
                    {
                        new HandbookFeatureOption(
                            "option-categories-drag",
                            "Drag and drop",
                            "Drag items from the list or a page onto a tab or group. Drag them out to remove them.",
                            config => !config.DisableDragAndDrop,
                            (config, on) => config.DisableDragAndDrop = !on),
                        new HandbookFeatureOption(
                            "option-categories-hidetutorial",
                            "Hide the Tutorial tab",
                            null,
                            config => config.DisableTutorialTab,
                            (config, on) => config.DisableTutorialTab = on),
                        new HandbookFeatureOption(
                            "option-categories-hideblocksitems",
                            "Hide the Blocks & Items tab",
                            null,
                            config => config.DisableBlocksAndItemsTab,
                            (config, on) => config.DisableBlocksAndItemsTab = on),
                        new HandbookFeatureOption(
                            "option-categories-hideguides",
                            "Hide the Guides tab",
                            null,
                            config => config.DisableGuidesTab,
                            (config, on) => config.DisableGuidesTab = on)
                    },
                    actionKey: "action-categories-premade",
                    actionFallback: "Add ready-made tabs",
                    actionTooltipFallback: "Replaces your tabs with Tools, Weapons, Armor, Clothes, Food, Farming, Building and more."),

                new HandbookFeature(
                    GroupsId,
                    "feature-groups",
                    "Item groups",
                    "Folds variants (every wood, stone, colour) into one row you can open.",
                    onByDefault: false,
                    get: config => config.EnableGroups,
                    set: (config, on) => config.EnableGroups = on,
                    tooltipFallback: "SHIFT-click an item to group it with similar items. SHIFT-click a group to dissolve it.\nCTRL+SHIFT-click groups only the clicked item. Drag items in or out of a group to change it.",
                    options: new[]
                    {
                        new HandbookFeatureOption(
                            "option-groups-hotkeys",
                            "SHIFT/CTRL-click to make groups",
                            null,
                            config => config.EnableGroupCreationHotkeys,
                            (config, on) => config.EnableGroupCreationHotkeys = on),
                        new HandbookFeatureOption(
                            "option-groups-everything",
                            "\"Grouped Recipes\" tab",
                            "A tab with every item you can craft in the grid, sorted into broad groups (Tools, Weapons, Clothes...) with detailed subgroups inside. It is built automatically, so you can't make groups in it.",
                            config => config.CreateEverythingGrouped,
                            (config, on) => config.CreateEverythingGrouped = on),
                        new HandbookFeatureOption(
                            "option-groups-variants",
                            "Wood, Stone and Ceramic variant tabs",
                            "Used only when the Grouped Recipes tab is off.",
                            config => config.CreateVariantCategories,
                            (config, on) => config.CreateVariantCategories = on)
                    }),

                new HandbookFeature(
                    RecipesOnlyId,
                    "feature-recipesonly",
                    "Recipes Only filter",
                    "A button that lists only items you can craft in the grid.",
                    onByDefault: false,
                    get: config => config.ShowRecipesOnlyButton,
                    set: (config, on) =>
                    {
                        config.ShowRecipesOnlyButton = on;
                        if (!on)
                        {
                            config.OnlyGridPages = false;
                        }
                    }),

                new HandbookFeature(
                    CraftableId,
                    "feature-craftable",
                    "Craftable filter",
                    "A button that narrows any tab, search or group to what you can craft right now.",
                    onByDefault: false,
                    get: config => config.ShowCraftableButton,
                    set: (config, on) =>
                    {
                        config.ShowCraftableButton = on;
                        if (!on)
                        {
                            config.CraftableOnly = false;
                        }
                    },
                    tooltipFallback: "Counts your hotbar, backpack and crafting grid, plus nearby containers you are allowed to open. Grid recipes only.",
                    options: new[]
                    {
                        new HandbookFeatureOption(
                            "option-craftable-storage",
                            "Count nearby containers",
                            "Include chests, crates, ground piles and other containers near you (that you are allowed to open). The range is craftableSearchRadius in the config file (16 blocks by default).",
                            config => config.CraftableIncludeNearbyStorage,
                            (config, on) => config.CraftableIncludeNearbyStorage = on),
                        new HandbookFeatureOption(
                            "option-craftable-fetch",
                            "Fetch button on recipes",
                            "A # button next to each grid recipe that pulls the missing ingredients from nearby containers into your inventory. Only shows on servers that also run Enhanced Handbook.",
                            config => config.CraftableFetchButton,
                            (config, on) => config.CraftableFetchButton = on)
                    }),

                new HandbookFeature(
                    WheelScrollId,
                    "feature-wheelscroll",
                    "Mouse wheel recipe browsing",
                    "Hover a cycling recipe or ingredient and scroll to step through it.",
                    onByDefault: false,
                    get: config => !config.DisableSlideshowScroll,
                    set: (config, on) => config.DisableSlideshowScroll = !on,
                    tooltipFallback: "While the mouse is over a cycling recipe, the wheel steps through it instead of scrolling the page.\nOver one crafting grid cell it cycles that ingredient. Elsewhere on the grid it switches recipes.")
            };
        }
    }

    internal sealed class HandbookFeature
    {
        private readonly string nameKey;
        private readonly string nameFallback;
        private readonly string descriptionFallback;
        private readonly string tooltipFallback;
        private readonly string actionKey;
        private readonly string actionFallback;
        private readonly string actionTooltipFallback;
        private readonly Func<HandbookCategoriesConfig, bool> get;
        private readonly Action<HandbookCategoriesConfig, bool> set;

        internal HandbookFeature(
            string id,
            string nameKey,
            string nameFallback,
            string descriptionFallback,
            bool onByDefault,
            Func<HandbookCategoriesConfig, bool> get,
            Action<HandbookCategoriesConfig, bool> set,
            string tooltipFallback = null,
            HandbookFeatureOption[] options = null,
            string actionKey = null,
            string actionFallback = null,
            string actionTooltipFallback = null)
        {
            Id = id;
            this.nameKey = nameKey;
            this.nameFallback = nameFallback;
            this.descriptionFallback = descriptionFallback;
            OnByDefault = onByDefault;
            this.get = get;
            this.set = set;
            this.tooltipFallback = tooltipFallback;
            Options = options ?? Array.Empty<HandbookFeatureOption>();
            this.actionKey = actionKey;
            this.actionFallback = actionFallback;
            this.actionTooltipFallback = actionTooltipFallback;
        }

        internal string Id { get; }

        internal bool OnByDefault { get; }

        internal IReadOnlyList<HandbookFeatureOption> Options { get; }

        internal bool HasAction => !string.IsNullOrEmpty(actionKey);

        internal bool HasDetails => Options.Count > 0 || HasAction;

        internal string Name => HandbookFeatures.Text(nameKey, nameFallback);

        internal string Description => HandbookFeatures.Text(nameKey + "-desc", descriptionFallback);

        internal string Tooltip => string.IsNullOrEmpty(tooltipFallback)
            ? null
            : HandbookFeatures.Text(nameKey + "-tooltip", tooltipFallback);

        internal string ActionText => HasAction ? HandbookFeatures.Text(actionKey, actionFallback) : null;

        internal string ActionTooltip => HasAction && !string.IsNullOrEmpty(actionTooltipFallback)
            ? HandbookFeatures.Text(actionKey + "-tooltip", actionTooltipFallback)
            : null;

        internal bool Get(HandbookCategoriesConfig config) => config != null && get(config);

        internal void Set(HandbookCategoriesConfig config, bool on)
        {
            if (config != null)
            {
                set(config, on);
            }
        }
    }

    internal sealed class HandbookFeatureOption
    {
        private readonly string key;
        private readonly string labelFallback;
        private readonly string tooltipFallback;
        private readonly Func<HandbookCategoriesConfig, bool> get;
        private readonly Action<HandbookCategoriesConfig, bool> set;

        internal HandbookFeatureOption(
            string key,
            string labelFallback,
            string tooltipFallback,
            Func<HandbookCategoriesConfig, bool> get,
            Action<HandbookCategoriesConfig, bool> set)
        {
            this.key = key;
            this.labelFallback = labelFallback;
            this.tooltipFallback = tooltipFallback;
            this.get = get;
            this.set = set;
        }

        internal string Key => key;

        internal string Label => HandbookFeatures.Text(key, labelFallback);

        internal string Tooltip => string.IsNullOrEmpty(tooltipFallback)
            ? null
            : HandbookFeatures.Text(key + "-tooltip", tooltipFallback);

        internal bool Get(HandbookCategoriesConfig config) => config != null && get(config);

        internal void Set(HandbookCategoriesConfig config, bool on)
        {
            if (config != null)
            {
                set(config, on);
            }
        }
    }
}
