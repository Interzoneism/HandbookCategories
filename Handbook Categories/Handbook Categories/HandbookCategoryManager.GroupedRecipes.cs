using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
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

        private static WordCategoryDefinition[] BuildBroadRecipeCategories()
        {
            var config = new HandbookCategoriesConfig
            {
                Categories = CreateDefaultCategoriesForUserLanguage()
            };

            return BuildWordCategories(config)
                .Where(definition => definition != null && definition.HasSearchTerms)
                .ToArray();
        }

        private static GroupedRecipesPlan BuildGroupedRecipesPlan(List<GuiHandbookPage> allPages)
        {
            var plan = new GroupedRecipesPlan();
            List<GuiHandbookItemStackPage> recipePages = GetGridRecipeItemPages(allPages);
            if (recipePages.Count == 0)
            {
                return plan;
            }

            // Detailed groups (armor sets, variant families, taxonomy twins) from the recipe pages only.
            List<VariantGroupCreationInfo> detailedGroups = CollectDefaultHandbookGroupInfos(recipePages);

            WordCategoryDefinition[] broadCategories = BuildBroadRecipeCategories();
            int otherIndex = broadCategories.Length;

            // The first matching broad category wins, in the order of the default list
            // (Tools before Weapons, Armor before Clothes, ...).
            var broadIndexByPage = new Dictionary<GuiHandbookPage, int>();
            foreach (GuiHandbookItemStackPage page in recipePages)
            {
                broadIndexByPage[page] = FindBroadCategoryIndex(page, broadCategories, otherIndex);
            }

            var membersByBroad = new List<GuiHandbookItemStackPage>[otherIndex + 1];
            var subGroupsByBroad = new List<VariantGroupCreationInfo>[otherIndex + 1];
            for (int i = 0; i <= otherIndex; i++)
            {
                membersByBroad[i] = new List<GuiHandbookItemStackPage>();
                subGroupsByBroad[i] = new List<VariantGroupCreationInfo>();
            }

            // A detailed group stays whole: it goes where most of its members go.
            var placedPages = new HashSet<GuiHandbookPage>();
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

                subGroupsByBroad[target].Add(group);
                foreach (GuiHandbookItemStackPage member in group.Members)
                {
                    if (placedPages.Add(member))
                    {
                        membersByBroad[target].Add(member);
                    }
                }
            }

            foreach (GuiHandbookItemStackPage page in recipePages)
            {
                if (placedPages.Add(page))
                {
                    membersByBroad[broadIndexByPage[page]].Add(page);
                }
            }

            for (int i = 0; i <= otherIndex; i++)
            {
                List<GuiHandbookItemStackPage> members = membersByBroad[i];
                if (members.Count == 0)
                {
                    continue;
                }

                members.Sort((a, b) => a.PageNumber.CompareTo(b.PageNumber));

                string name = i == otherIndex ? GetGroupedRecipesOtherName() : broadCategories[i].CategoryName;
                string sanitized = i == otherIndex ? "other" : broadCategories[i].SanitizedName;
                string stableKey = GroupedRecipesBroadKeyPrefix + sanitized;

                // Sort hints 0..n keep the broad groups in the default list order, with Other last.
                plan.BroadGroups.Add(new VariantGroupCreationInfo(
                    name,
                    Sanitize(name),
                    members,
                    i,
                    DefaultHandbookGroupHiddenCodePrefix,
                    DefaultHandbookGroupPageCodePrefix,
                    stableKey));
                plan.SubGroupsByBroadKey[stableKey] = subGroupsByBroad[i];
            }

            return plan;
        }

        private static int FindBroadCategoryIndex(GuiHandbookPage page, WordCategoryDefinition[] broadCategories, int otherIndex)
        {
            PageSearchData searchData = GetPageSearchData(page);
            for (int i = 0; i < broadCategories.Length; i++)
            {
                if (broadCategories[i].MatchesPage(page, searchData.NormalizedTitle, searchData.SearchableContent, searchData.Words))
                {
                    return i;
                }
            }

            return otherIndex;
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
