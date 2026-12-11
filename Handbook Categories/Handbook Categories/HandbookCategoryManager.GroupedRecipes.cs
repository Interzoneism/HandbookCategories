using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// The "Grouped Recipes" tab (formerly "Everything (Auto)"). It only holds items that can be
    /// crafted in the grid, whatever the Recipes Only button says, and it is built that way: pages
    /// without a grid recipe never get into the tab or its groups.
    ///
    /// Layout: a top-level group per broad category ("Tools", "Weapons", "Armor", "Clothes", ...,
    /// and "Other" for the rest). Opening one shows its detailed subgroups (armor sets, variant
    /// families, ...) plus the items that didn't fall into a subgroup. The broad categories come
    /// from the built-in default category word lists (HandbookCategoriesConfig.CreateDefaultCategories),
    /// so they match the default tabs and follow the player's language.
    /// </summary>
    internal static partial class HandbookCategoryManager
    {
        private const string GroupedRecipesOtherTranslationKey = "enhancedhandbook:grouped-recipes-other";
        private const string GroupedRecipesBroadKeyPrefix = "broad-";

        private sealed class GroupedRecipesPlan
        {
            internal List<VariantGroupCreationInfo> BroadGroups { get; } = new();

            /// <summary>Subgroups of each broad group, keyed by the broad group's stable key.</summary>
            internal Dictionary<string, List<VariantGroupCreationInfo>> SubGroupsByBroadKey { get; } = new(StringComparer.Ordinal);
        }

        // The plan only depends on the page list, the grid recipes and the language, and it is the
        // slowest part of a rebuild, so it is reused until one of those changes.
        private static GroupedRecipesPlan groupedRecipesPlan;
        private static int groupedRecipesPlanRecipeCount = -1;

        /// <summary>Pages that go in the Grouped Recipes tab: item pages with a grid recipe.</summary>
        private static List<GuiHandbookItemStackPage> GetGridRecipeItemPages(IEnumerable<GuiHandbookPage> allPages)
        {
            if (allPages == null)
            {
                return new List<GuiHandbookItemStackPage>();
            }

            return allPages
                .OfType<GuiHandbookItemStackPage>()
                .Where(page => page != null
                    && page is not GuiHandbookGroupedItemstackPage
                    && !page.IsDuplicate
                    && page.Stack?.Collectible?.Code != null
                    && !string.IsNullOrEmpty(page.PageCode)
                    && gridRecipePageCodes.Contains(page.PageCode))
                .ToList();
        }

        /// <summary>
        /// A top-level group of the Grouped Recipes tab. Items are sorted in by their code first
        /// (language independent: "axe-felling-copper" starts with "axe", so Tools), and only when
        /// no code rule fits by the title word lists of the default categories named here, which
        /// also catches modded items with unfamiliar codes.
        /// </summary>
        private sealed class GroupedRecipesBroadCategory
        {
            internal GroupedRecipesBroadCategory(string key, string englishName, string[] codes, string[] prefixes, string[] defaultCategories)
            {
                Key = key;
                EnglishName = englishName;
                Codes = new HashSet<string>(codes, StringComparer.Ordinal);
                Prefixes = prefixes;
                DefaultCategories = defaultCategories;
            }

            internal string Key { get; }

            internal string EnglishName { get; }

            /// <summary>Code words: the first word of an item code, or failing that any later word.</summary>
            internal HashSet<string> Codes { get; }

            /// <summary>The first word of an item code starts with one of these (slantedroofingtop).</summary>
            internal string[] Prefixes { get; }

            /// <summary>English names of default categories whose word lists are the fallback.</summary>
            internal string[] DefaultCategories { get; }

            internal string DisplayName
            {
                get
                {
                    string text = Lang.GetMatchingIfExists("enhancedhandbook:grouped-recipes-" + Key);
                    return string.IsNullOrWhiteSpace(text) ? EnglishName : text;
                }
            }
        }

        // The first matching rule wins, checked in this order within each kind of rule.
        private static readonly GroupedRecipesBroadCategory[] GroupedRecipesBroadCategories =
        {
            new GroupedRecipesBroadCategory("tools", "Tools",
                codes: new[] { "axe", "pickaxe", "shovel", "hoe", "hammer", "saw", "scythe", "shears", "knife", "chisel", "tongs", "prospectingpick", "wrench", "cleaver", "firestarter", "sieve", "bugnet", "solderingiron", "plumbandsquare", "sewingkit", "wateringcan", "pan", "crowbar", "drill", "spyglass", "awl", "creaser", "dropspindle", "spindle", "pestle", "mortar", "knittingneedles", "bowdrill", "flintandsteel", "matches", "lighter", "ruler", "compass", "corpsecompass", "tuningspear", "grindstone", "whetstone", "helve" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Tools" }),
            new GroupedRecipesBroadCategory("weapons", "Weapons",
                codes: new[] { "spear", "blade", "sword", "falx", "bow", "arrow", "sling", "club", "bullet", "bullets", "firearm", "musket", "pistol", "crossbow", "bolt", "javelin", "pike", "halberd", "poleaxe", "warhammer", "mace", "beenade", "bomb", "scrapweaponkit", "strawdummy", "snowball", "throwingknife" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Weapons" }),
            new GroupedRecipesBroadCategory("armor", "Armor and shields",
                codes: new[] { "armor", "shield", "helmet", "gambeson", "brigandine" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Armor" }),
            new GroupedRecipesBroadCategory("clothing", "Clothing",
                codes: new[] { "clothes", "clothing", "cape", "cloak", "hat", "boots", "gloves", "mask", "necklace", "amulet", "ring" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Clothes" }),
            new GroupedRecipesBroadCategory("storage", "Bags and storage",
                codes: new[] { "backpack", "hunterbackpack", "miningbag", "miningbagsturdy", "linensack", "basket", "bag", "chest", "crate", "barrel", "vessel", "storagevessel", "toolrack", "shelf", "moldrack", "displaycase", "talldisplaycase", "armorstand", "rack", "cabinet", "trunk", "quiver", "sheath" },
                prefixes: Array.Empty<string>(),
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("food", "Food and cooking",
                codes: new[] { "dough", "crock", "pie", "meal", "rawcheese", "cheese", "vegetable", "bowl", "jug", "pot", "cookingpot", "claypot", "roller", "fruitpress", "oven", "cauldron", "kettle", "churn", "bread", "flour", "jam", "salt" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Kitchenware", "Cooking" }),
            new GroupedRecipesBroadCategory("farming", "Farming and animals",
                codes: new[] { "seeds", "henbox", "trough", "skep", "hay", "strawbedding", "baskettrap", "trapcrate", "hoovedwearables", "saddle", "bridle", "saddlebags", "fishingrod", "cage", "animalcage", "beehive", "nestbox", "feeder", "planter", "flowerpot", "compost", "farmland" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Farming", "Livestock", "Beekeeping", "Pets and Mounts" }),
            new GroupedRecipesBroadCategory("travel", "Travel and transport",
                codes: new[] { "boat", "boatseat", "oar", "anchor", "ratlines", "raft", "glider", "signpost", "cart", "wagon", "returnbase", "returndeath", "basereturnteleporter", "corpsereturnteleporter", "tobtlocator", "translocator", "nightvisiondevice", "nightvisionupgrades", "map", "figurehead" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Travel" }),
            new GroupedRecipesBroadCategory("machines", "Machines and power",
                codes: new[] { "angledgears", "archimedesscrew", "brake", "clutch", "helvehammer", "helvehammerbase", "largegear3", "largegearsection", "pounder", "pulverizerframe", "pulverizertoggle", "sail", "transmission", "windmillrotor", "woodenaxle", "woodentoggle", "axle", "chute", "hopper", "quern", "condenser", "verticalboiler", "resonator", "riftward", "lightningrod", "bloomerybase", "bloomerychimney", "forge", "kiln", "doorkiln", "anvil", "steamengine", "boiler", "cokeoven", "crucible" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Power" }),
            new GroupedRecipesBroadCategory("lighting", "Lighting",
                codes: new[] { "torch", "torchholder", "oillamp", "lantern", "candle", "chandelier", "lamp", "brazier", "firepit" },
                prefixes: Array.Empty<string>(),
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("furniture", "Furniture and decoration",
                codes: new[] { "chair", "table", "bed", "sign", "plaque", "painting", "rushmat", "carpet", "rug", "banner", "statue", "stonecoffinlid", "stonecoffinsection", "wildvine", "book", "instrument", "bookshelf", "bench", "stool", "curtain", "clutter", "linen", "bell", "flag", "vase" },
                prefixes: Array.Empty<string>(),
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("building", "Stone, brick and glass",
                codes: new[] { "brickcourse", "brickslabs", "claybricks", "claybrickchimney", "stonebricks", "stonebrickslab", "cobblestone", "cobblestonefan", "cobblestoneslab", "drystone", "rockpolished", "polishedrockslab", "glass", "glasspane", "glassslab", "quartzslab", "slab", "stairs", "stonepath", "stonepathslab", "stonepathstairs", "plaster", "rammed", "cob", "packeddirt", "drypackeddirt", "mudbrick", "mudbrickslab", "diamond", "metalblock", "refractorybricks", "refractorybrickgrating", "chimney", "wall", "pillar", "window" },
                prefixes: new[] { "brick", "stonebrick", "cobblestone", "glass", "polished" },
                defaultCategories: new[] { "Construction" }),
            new GroupedRecipesBroadCategory("wood", "Wood blocks",
                codes: new[] { "planks", "plankslab", "debarkedlog", "woodenpath", "supportbeam", "beam", "stackedbamboo", "stickslayer", "log", "woodstairs", "plankstairs" },
                prefixes: Array.Empty<string>(),
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("doors", "Doors, fences and gates",
                codes: new[] { "door", "metaldoor", "trapdoor", "fence", "woodenfence", "woodenfencegate", "fencebamboo", "fencecoral", "bamboogate", "roughhewnfence", "roughhewnfencegate", "wattle", "wattlegate", "gate", "drystonefence", "ladder", "fencegate" },
                prefixes: new[] { "fence" },
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("roofing", "Roofing",
                codes: new[] { "slantedroofing", "roof", "roofing", "clayshingleblock", "clayshinglelabs", "thatchroof" },
                prefixes: new[] { "slantedroofing", "clayshingle" },
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("materials", "Crafting materials",
                codes: new[] { "ingot", "metalbit", "metalplate", "plate", "plank", "stick", "rope", "flaxtwine", "twine", "cloth", "hide", "leather", "pelt", "bowstave", "rawbrick", "refractorybrick", "clay", "paper", "parchment", "blastingpowder", "solderbar", "firewood", "agedfirewood", "drygrass", "thatch", "stone", "amethyst", "clearquartz", "rosequartz", "smokyquartz", "quartz", "cattailtops", "papyrustops", "daubraw", "gear", "nugget", "powder", "glue", "wax", "candlewick", "lime", "charcoal", "coke", "sand", "gravel" },
                prefixes: Array.Empty<string>(),
                defaultCategories: Array.Empty<string>()),
            new GroupedRecipesBroadCategory("health", "Health",
                codes: new[] { "bandage", "poultice", "salve", "medicine", "potion", "tonic" },
                prefixes: Array.Empty<string>(),
                defaultCategories: new[] { "Health" })
        };

        // A family subgroup (all doors, all chain armor, ...) is only merged up to this size; past
        // it the family is split by the next word of the item code instead.
        private const int GroupedRecipesFamilyMaximumSize = 60;

        private sealed class GroupedRecipesUnit
        {
            internal VariantGroupCreationInfo Group;
            internal GuiHandbookItemStackPage Page;
            internal bool IsArmorFamily;

            internal IEnumerable<GuiHandbookItemStackPage> Members => Group != null ? Group.Members : new[] { Page };

            internal int Count => Group != null ? Group.Members.Count : 1;
        }

        /// <summary>
        /// Fallback word-list matchers, one array per broad category (empty when it has none),
        /// built from the player's language version of the default categories.
        /// </summary>
        private static WordCategoryDefinition[][] BuildGroupedRecipesFallbackMatchers()
        {
            List<HandbookCategoryConfigEntry> english = HandbookCategoriesConfig.CreateDefaultCategories();
            List<HandbookCategoryConfigEntry> localized = CreateDefaultCategoriesForUserLanguage();
            var definitionsByEnglishName = new Dictionary<string, WordCategoryDefinition>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < english.Count && i < localized.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(english[i]?.Name) || localized[i] == null)
                {
                    continue;
                }

                WordCategoryDefinition definition = BuildWordCategories(new HandbookCategoriesConfig
                {
                    Categories = new List<HandbookCategoryConfigEntry> { localized[i] }
                }).FirstOrDefault();
                if (definition != null && definition.HasSearchTerms)
                {
                    definitionsByEnglishName[english[i].Name] = definition;
                }
            }

            return GroupedRecipesBroadCategories
                .Select(category => category.DefaultCategories
                    .Select(name => definitionsByEnglishName.TryGetValue(name, out WordCategoryDefinition definition) ? definition : null)
                    .Where(definition => definition != null)
                    .ToArray())
                .ToArray();
        }

        private static int ClassifyGroupedRecipesPage(GuiHandbookItemStackPage page, WordCategoryDefinition[][] fallbackMatchers)
        {
            string path = page.Stack?.Collectible?.Code?.Path?.ToLowerInvariant() ?? string.Empty;
            string[] words = path.Split('-');
            string first = words[0];
            GroupedRecipesBroadCategory[] categories = GroupedRecipesBroadCategories;

            for (int i = 0; i < categories.Length; i++)
            {
                if (categories[i].Codes.Contains(first))
                {
                    return i;
                }
            }

            for (int i = 0; i < categories.Length; i++)
            {
                foreach (string prefix in categories[i].Prefixes)
                {
                    if (first.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        return i;
                    }
                }
            }

            for (int i = 0; i < categories.Length; i++)
            {
                for (int w = 1; w < words.Length; w++)
                {
                    if (categories[i].Codes.Contains(words[w]))
                    {
                        return i;
                    }
                }
            }

            PageSearchData searchData = GetPageSearchData(page);
            for (int i = 0; i < categories.Length; i++)
            {
                foreach (WordCategoryDefinition definition in fallbackMatchers[i])
                {
                    if (definition.MatchesPage(page, searchData.NormalizedTitle, searchData.SearchableContent, searchData.Words))
                    {
                        return i;
                    }
                }
            }

            return categories.Length;
        }

        private static GroupedRecipesPlan BuildGroupedRecipesPlan(List<GuiHandbookPage> allPages)
        {
            var plan = new GroupedRecipesPlan();
            List<GuiHandbookItemStackPage> recipePages = GetGridRecipeItemPages(allPages);
            if (recipePages.Count == 0)
            {
                return plan;
            }

            WordCategoryDefinition[][] fallbackMatchers = BuildGroupedRecipesFallbackMatchers();
            int otherIndex = GroupedRecipesBroadCategories.Length;
            var broadIndexByPage = new Dictionary<GuiHandbookPage, int>();
            foreach (GuiHandbookItemStackPage page in recipePages)
            {
                broadIndexByPage[page] = ClassifyGroupedRecipesPage(page, fallbackMatchers);
            }

            // Detailed groups (armor sets, variant families, taxonomy twins) from the recipe pages
            // only. Armor sets are folded into one group per kind of armor first, so the armor
            // group lists "Chain armor" once instead of a three-piece set for every metal.
            List<VariantGroupCreationInfo> detailedGroups = MergeArmorSetsIntoFamilies(
                CollectDefaultHandbookGroupInfos(recipePages),
                out HashSet<VariantGroupCreationInfo> armorFamilies);

            var unitsByBroad = new List<GroupedRecipesUnit>[otherIndex + 1];
            for (int i = 0; i <= otherIndex; i++)
            {
                unitsByBroad[i] = new List<GroupedRecipesUnit>();
            }

            // A detailed group stays whole: it goes where most of its members go.
            var groupedPages = new HashSet<GuiHandbookPage>();
            foreach (VariantGroupCreationInfo group in detailedGroups)
            {
                if (group?.Members == null || group.Members.Count == 0)
                {
                    continue;
                }

                int target = group.Members
                    .Select(member => broadIndexByPage.TryGetValue(member, out int index) ? index : otherIndex)
                    .GroupBy(index => index)
                    .OrderByDescending(votes => votes.Key == otherIndex ? 0 : votes.Count())
                    .ThenBy(votes => votes.Key)
                    .First()
                    .Key;

                unitsByBroad[target].Add(new GroupedRecipesUnit { Group = group, IsArmorFamily = armorFamilies.Contains(group) });
                groupedPages.UnionWith(group.Members);
            }

            foreach (GuiHandbookItemStackPage page in recipePages)
            {
                if (groupedPages.Add(page))
                {
                    unitsByBroad[broadIndexByPage[page]].Add(new GroupedRecipesUnit { Page = page });
                }
            }

            for (int i = 0; i <= otherIndex; i++)
            {
                string broadKey = i == otherIndex ? "other" : GroupedRecipesBroadCategories[i].Key;
                List<GroupedRecipesUnit> units = MergeFamilies(unitsByBroad[i], 1, broadKey);
                List<GuiHandbookItemStackPage> members = units.SelectMany(unit => unit.Members).Distinct().ToList();
                if (members.Count == 0)
                {
                    continue;
                }

                members.Sort((a, b) => a.PageNumber.CompareTo(b.PageNumber));

                string name = i == otherIndex ? GetGroupedRecipesOtherName() : GroupedRecipesBroadCategories[i].DisplayName;
                string stableKey = GroupedRecipesBroadKeyPrefix + broadKey;

                // Sort hints 0..n keep the broad groups in the table order, with Other last.
                plan.BroadGroups.Add(new VariantGroupCreationInfo(
                    name,
                    Sanitize(name),
                    members,
                    i,
                    DefaultHandbookGroupHiddenCodePrefix,
                    DefaultHandbookGroupPageCodePrefix,
                    stableKey));
                plan.SubGroupsByBroadKey[stableKey] = units.Where(unit => unit.Group != null).Select(unit => unit.Group).ToList();
            }

            return plan;
        }

        /// <summary>
        /// Folds armor-set groups into one group per kind of armor (all chain armor, all tailored
        /// armor, ...). A whole armor item type becomes one group when it fits; a big one (the
        /// metal armors) is split by the first variant each set shares (lamellar, chain, ...).
        /// </summary>
        private static List<VariantGroupCreationInfo> MergeArmorSetsIntoFamilies(
            List<VariantGroupCreationInfo> groups,
            out HashSet<VariantGroupCreationInfo> armorFamilies)
        {
            armorFamilies = new HashSet<VariantGroupCreationInfo>();
            var result = new List<VariantGroupCreationInfo>();
            var setsBySchema = new Dictionary<string, List<(VariantGroupCreationInfo Group, HandbookGroupingCandidate First)>>(StringComparer.Ordinal);
            var schemaOrder = new List<string>();
            foreach (VariantGroupCreationInfo group in groups)
            {
                HandbookGroupingCandidate first = group?.StableKey != null
                    && group.StableKey.StartsWith("armor-", StringComparison.Ordinal)
                    && group.Members.Count > 0
                        ? new HandbookGroupingCandidate(group.Members[0])
                        : null;
                if (first?.SchemaKey == null)
                {
                    result.Add(group);
                    continue;
                }

                if (!setsBySchema.TryGetValue(first.SchemaKey, out var list))
                {
                    list = new List<(VariantGroupCreationInfo, HandbookGroupingCandidate)>();
                    setsBySchema[first.SchemaKey] = list;
                    schemaOrder.Add(first.SchemaKey);
                }

                list.Add((group, first));
            }

            foreach (string schemaKey in schemaOrder)
            {
                List<(VariantGroupCreationInfo Group, HandbookGroupingCandidate First)> sets = setsBySchema[schemaKey];
                int total = sets.Sum(set => set.Group.Members.Count);
                foreach (var family in sets.GroupBy(
                    set => total <= GroupedRecipesFamilyMaximumSize ? string.Empty : GetArmorFamilyKey(set.Group, set.First),
                    StringComparer.Ordinal))
                {
                    List<GuiHandbookItemStackPage> members = family
                        .SelectMany(set => set.Group.Members)
                        .Distinct()
                        .OrderBy(page => page.PageNumber)
                        .ToList();
                    string name = BuildArmorFamilyName(members);
                    var merged = new VariantGroupCreationInfo(
                        name,
                        Sanitize(name),
                        members,
                        members.Min(member => member.PageNumber),
                        DefaultHandbookGroupHiddenCodePrefix,
                        DefaultHandbookGroupPageCodePrefix,
                        "armorfamily-" + StableHash(schemaKey + "|" + family.Key));
                    armorFamilies.Add(merged);
                    result.Add(merged);
                }
            }

            return result;
        }

        /// <summary>The first variant the whole set shares, first word only ("tailored-blue" gives "tailored").</summary>
        private static string GetArmorFamilyKey(VariantGroupCreationInfo set, HandbookGroupingCandidate first)
        {
            foreach (string axis in first.VariantOrder)
            {
                if (!first.Variant.TryGetValue(axis, out string value) || string.IsNullOrEmpty(value))
                {
                    continue;
                }

                bool shared = set.Members.All(member => member.Stack?.Collectible?.Variant != null
                    && member.Stack.Collectible.Variant.TryGetValue(axis, out string other)
                    && string.Equals(other, value, StringComparison.Ordinal));
                if (shared)
                {
                    int dash = value.IndexOf('-');
                    return dash > 0 ? value.Substring(0, dash) : value;
                }
            }

            return string.Empty;
        }

        private static readonly HashSet<string> ArmorSlotTitleWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "head", "body", "legs", "leg", "helmet", "helm", "cap", "hood", "coif", "chest", "chestplate", "cuirass",
            "hauberk", "greaves", "leggings", "trousers", "pants", "armor", "armour"
        };

        private static string BuildArmorFamilyName(IReadOnlyList<GuiHandbookItemStackPage> members)
        {
            List<string> words = FindCommonTitleWords(members)
                .Where(word => !ArmorSlotTitleWords.Contains(word))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            string descriptor = string.Join(" ", words);
            if (string.IsNullOrWhiteSpace(descriptor))
            {
                return GroupedRecipesBroadCategories.First(category => category.Key == "armor").DisplayName;
            }

            string template = Lang.GetMatchingIfExists("enhancedhandbook:grouped-recipes-armor-family");
            if (string.IsNullOrWhiteSpace(template))
            {
                template = "{0} armor";
            }

            return FormatStoneGroupDisplayName(string.Format(CultureInfo.CurrentCulture, template, descriptor));
        }

        /// <summary>
        /// Inside one broad group, puts groups and loose items of the same family (same first
        /// word of the item code: all doors, all brick courses, ...) into one subgroup, so the
        /// broad group lists "Doors" once instead of a row per door style. A family too big for
        /// one subgroup is split by the next code word instead ("brickcourse-four", "-eight").
        /// </summary>
        private static List<GroupedRecipesUnit> MergeFamilies(List<GroupedRecipesUnit> units, int depth, string scope)
        {
            var result = new List<GroupedRecipesUnit>();
            var bins = new Dictionary<string, List<GroupedRecipesUnit>>(StringComparer.Ordinal);
            var binOrder = new List<string>();
            foreach (GroupedRecipesUnit unit in units)
            {
                if (unit.IsArmorFamily)
                {
                    result.Add(unit);
                    continue;
                }

                string root = GetFamilyRoot(unit, depth);
                if (!bins.TryGetValue(root, out List<GroupedRecipesUnit> bin))
                {
                    bin = new List<GroupedRecipesUnit>();
                    bins[root] = bin;
                    binOrder.Add(root);
                }

                bin.Add(unit);
            }

            foreach (string root in binOrder)
            {
                List<GroupedRecipesUnit> bin = bins[root];
                int total = bin.Sum(unit => unit.Count);
                if (bin.Count == 1 || (total < 3 && bin.All(unit => unit.Group == null)))
                {
                    result.AddRange(bin);
                    continue;
                }

                if (total > GroupedRecipesFamilyMaximumSize)
                {
                    result.AddRange(depth < 3 ? MergeFamilies(bin, depth + 1, scope) : bin);
                    continue;
                }

                List<GuiHandbookItemStackPage> members = bin
                    .SelectMany(unit => unit.Members)
                    .Distinct()
                    .OrderBy(page => page.PageNumber)
                    .ToList();
                string name = BuildFamilyName(members, root);
                result.Add(new GroupedRecipesUnit
                {
                    Group = new VariantGroupCreationInfo(
                        name,
                        Sanitize(name),
                        members,
                        members.Min(member => member.PageNumber),
                        DefaultHandbookGroupHiddenCodePrefix,
                        DefaultHandbookGroupPageCodePrefix,
                        "family-" + StableHash(scope + "|" + root))
                });
            }

            return result;
        }

        private static string GetFamilyRoot(GroupedRecipesUnit unit, int depth)
        {
            return unit.Members
                .Select(member =>
                {
                    AssetLocation code = member.Stack?.Collectible?.Code;
                    string[] words = (code?.Path ?? string.Empty).ToLowerInvariant().Split('-');
                    return (code?.Domain ?? "game") + ":" + string.Join("-", words.Take(depth));
                })
                .GroupBy(root => root, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .First()
                .Key;
        }

        /// <summary>A family's name: the words all its titles share, else their shared start or end, else its code.</summary>
        private static string BuildFamilyName(IReadOnlyList<GuiHandbookItemStackPage> members, string root)
        {
            List<string> words = FindCommonTitleWords(members).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string name = words.Count > 0 ? string.Join(" ", words) : FindCommonTitleGraphemeAffix(members);
            if (string.IsNullOrWhiteSpace(name))
            {
                int colon = root.IndexOf(':');
                name = string.Join(" ", HumanizeCodeWords(colon >= 0 ? root.Substring(colon + 1) : root));
            }

            return FormatStoneGroupDisplayName(string.IsNullOrWhiteSpace(name) ? DefaultGroupName : name);
        }

        private static string GetGroupedRecipesOtherName()
        {
            string text = Lang.GetMatchingIfExists(GroupedRecipesOtherTranslationKey);
            return string.IsNullOrWhiteSpace(text) ? "Other" : text;
        }

        /// <summary>
        /// Builds the Grouped Recipes tab: registers the broad groups in the tab, then each broad
        /// group's subgroups inside it (their display category is the broad group's hidden code,
        /// so they show when the broad group is opened, and Back returns to it).
        /// </summary>
        private static void CreateEverythingGroupsCategory(List<GuiHandbookPage> allPages)
        {
            if (allPages == null || allPages.Count == 0)
            {
                return;
            }

            if (groupedRecipesPlan == null
                || !ReferenceEquals(defaultGroupInfosSource, allPages)
                || defaultGroupInfosSourceCount != allPages.Count
                || groupedRecipesPlanRecipeCount != gridRecipePageCodes.Count)
            {
                groupedRecipesPlan = BuildGroupedRecipesPlan(allPages);
                defaultGroupInfosSource = allPages;
                defaultGroupInfosSourceCount = allPages.Count;
                groupedRecipesPlanRecipeCount = gridRecipePageCodes.Count;
            }

            GroupedRecipesPlan plan = groupedRecipesPlan;
            if (plan.BroadGroups.Count == 0)
            {
                return;
            }

            var broadGroups = new List<GroupHandbookPage>();
            foreach (VariantGroupCreationInfo info in plan.BroadGroups)
            {
                GroupHandbookPage broadGroup = RegisterVariantGroups(new[] { info }, EverythingGroupsDisplayCategoryCode, null).FirstOrDefault();
                if (broadGroup == null)
                {
                    continue;
                }

                broadGroups.Add(broadGroup);
                if (info.StableKey != null
                    && plan.SubGroupsByBroadKey.TryGetValue(info.StableKey, out List<VariantGroupCreationInfo> subGroups)
                    && subGroups.Count > 0)
                {
                    RegisterVariantGroups(subGroups, broadGroup.HiddenCategoryCode, null);
                }
            }

            PopulateEverythingGroupsCategory(GetGridRecipeItemPages(allPages).Cast<GuiHandbookPage>().ToList(), broadGroups);
        }

        private static void ResetGroupedRecipesPlan()
        {
            groupedRecipesPlan = null;
            groupedRecipesPlanRecipeCount = -1;
        }

        /// <summary>Group pages of the Grouped Recipes tab, broad groups and their subgroups alike.</summary>
        private static bool IsGroupedRecipesGroup(GroupHandbookPage group)
        {
            return group?.HiddenCategoryCode != null
                && group.HiddenCategoryCode.StartsWith(DefaultHandbookGroupHiddenCodePrefix, StringComparison.Ordinal);
        }
    }
}
