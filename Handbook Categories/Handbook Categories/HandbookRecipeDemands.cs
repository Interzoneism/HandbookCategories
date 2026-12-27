using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Enhanced_Handbook
{
    /// <summary>
    /// One thing a grid recipe needs: identical grid cells are merged and their quantities added.
    /// Shared by the client-side Craftable filter and the server-side Fetch, so both agree on what
    /// a recipe asks for.
    /// </summary>
    internal sealed class RecipeDemand
    {
        internal CraftingRecipeIngredient Ingredient;
        internal int Quantity;
        internal bool IsTool;
        internal bool IsWildcard;

        /// <summary>For exact ingredients: the collectible's class and id.</summary>
        internal EnumItemClass ExactClass;
        internal int ExactId;

        /// <summary>For wildcard ingredients: a key that is equal for ingredients that match the same stacks.</summary>
        internal string WildcardKey;

        /// <summary>How many items must be on hand: a tool is needed once and isn't used up.</summary>
        internal int Needed => IsTool ? 1 : Quantity;

        internal bool Accepts(ItemStack stack)
        {
            return stack?.Collectible != null && Ingredient.SatisfiesAsIngredient(stack, false);
        }
    }

    internal static class HandbookRecipeDemands
    {
        /// <summary>
        /// The merged demands of a grid recipe, exact ones first, then wildcards (so a wildcard never
        /// takes what an exact cell needs). Null when the recipe can never be satisfied.
        /// </summary>
        internal static RecipeDemand[] Build(GridRecipe recipe, IWorldAccessor world)
        {
            CraftingRecipeIngredient[] cells = recipe?.ResolvedIngredients;
            if (cells == null)
            {
                return null;
            }

            var merged = new List<RecipeDemand>();
            foreach (CraftingRecipeIngredient cell in cells)
            {
                if (cell == null)
                {
                    continue;
                }

                bool wildcard = cell.MatchingType > EnumRecipeMatchType.Exact;
                ItemStack resolved = cell.ResolvedItemStack;
                if (!wildcard && resolved?.Collectible == null)
                {
                    // An exact ingredient that didn't resolve can never be satisfied.
                    return null;
                }

                string wildcardKey = wildcard ? BuildWildcardKey(cell) : null;
                int quantity = Math.Max(1, cell.Quantity);

                RecipeDemand existing = merged.FirstOrDefault(demand =>
                    demand.IsTool == cell.IsTool
                    && demand.IsWildcard == wildcard
                    && (wildcard
                        ? string.Equals(demand.WildcardKey, wildcardKey, StringComparison.Ordinal)
                        : demand.ExactClass == resolved.Class
                            && demand.ExactId == resolved.Collectible.Id
                            && resolved.Equals(world, demand.Ingredient.ResolvedItemStack, GlobalConstants.IgnoredStackAttributes)));

                if (existing != null)
                {
                    if (!existing.IsTool)
                    {
                        existing.Quantity += quantity;
                    }

                    continue;
                }

                merged.Add(new RecipeDemand
                {
                    Ingredient = cell,
                    Quantity = quantity,
                    IsTool = cell.IsTool,
                    IsWildcard = wildcard,
                    ExactClass = wildcard ? default : resolved.Class,
                    ExactId = wildcard ? 0 : resolved.Collectible.Id,
                    WildcardKey = wildcardKey
                });
            }

            if (merged.Count == 0)
            {
                return null;
            }

            return merged.OrderBy(d => d.IsWildcard).ThenByDescending(d => d.Quantity).ToArray();
        }

        private static string BuildWildcardKey(CraftingRecipeIngredient cell)
        {
            string allowed = cell.AllowedVariants == null ? string.Empty : string.Join(",", cell.AllowedVariants);
            string skipped = cell.SkipVariants == null ? string.Empty : string.Join(",", cell.SkipVariants);
            string key = $"{(int)cell.Type}|{cell.Code}|{allowed}|{skipped}";

            // A bare "*" code usually means the ingredient is matched by something other than its
            // code (tags, attributes), so don't share its matches with other ingredients.
            string path = cell.Code?.Path;
            if (string.IsNullOrEmpty(path) || path == "*")
            {
                key += "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(cell);
            }

            return key;
        }

        /// <summary>
        /// Identifies a grid recipe the same way on the client and the server, from data the server
        /// sends with every recipe. The server only uses it to look up its own copy of the recipe;
        /// nothing else in a Fetch request is trusted.
        /// </summary>
        internal static string Signature(GridRecipe recipe)
        {
            if (recipe == null)
            {
                return null;
            }

            var builder = new StringBuilder(128);
            builder.Append(recipe.Name?.ToShortString() ?? string.Empty)
                .Append('|').Append(recipe.Output?.Code?.ToShortString() ?? string.Empty)
                .Append('|').Append(recipe.Output?.Quantity ?? 0)
                .Append('|').Append(recipe.Width).Append('x').Append(recipe.Height)
                .Append(recipe.Shapeless ? "s" : string.Empty);

            CraftingRecipeIngredient[] cells = recipe.ResolvedIngredients;
            if (cells != null)
            {
                foreach (CraftingRecipeIngredient cell in cells)
                {
                    builder.Append('|');
                    if (cell != null)
                    {
                        builder.Append(cell.Code?.ToShortString() ?? "?").Append('*').Append(cell.Quantity);
                        if (cell.IsTool)
                        {
                            builder.Append('t');
                        }
                    }
                }
            }

            return builder.ToString();
        }
    }
}
