using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Recipe lookup: hover an item anywhere (inventory, a chest, the handbook list or any item
    /// picture on a handbook page) and press R for its recipes or U for what it is used in.
    /// Also owns the two lookup search words, <c>@mod</c> and <c>uses:item</c>, and the
    /// "More from this mod" link on item pages.
    /// </summary>
    internal static class HandbookLookup
    {
        internal const string RecipeHotkeyCode = "enhancedhandbook-recipe";
        internal const string UsesHotkeyCode = "enhancedhandbook-uses";
        private const string BetterHandbookModId = "betterhandbook";

        private static readonly FieldInfo DetailViewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "detailViewGui");
        private static readonly FieldInfo OverviewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "overviewGui");
        private static readonly FieldInfo ListHeightField = AccessTools.Field(typeof(GuiDialogHandbook), "listHeight");
        private static readonly MethodInfo DetailScrollMethod = AccessTools.Method(typeof(GuiDialogHandbook), "OnNewScrollbarvalueDetailPage", new[] { typeof(float) });

        private static ICoreClientAPI capi;
        private static bool failureLogged;

        /// <summary>The exact stacks the U key was pressed on, by search word, so attributes (e.g. a specific liquid) are kept.</summary>
        private static readonly Dictionary<string, ItemStack> usesStacksByToken = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Lookup results, by search word. Recipes don't change during a session.</summary>
        private static readonly Dictionary<string, UsesResult> usesCache = new(StringComparer.OrdinalIgnoreCase);

        internal static void Initialize(ICoreClientAPI api)
        {
            capi = api;
            if (api?.Input == null)
            {
                return;
            }

            api.Input.RegisterHotKey(
                RecipeHotkeyCode,
                HandbookFeatures.Text("hotkey-recipe", "Enhanced Handbook: show recipes for the item under the mouse"),
                GlKeys.R,
                HotkeyType.GUIOrOtherControls);
            api.Input.SetHotKeyHandler(RecipeHotkeyCode, OnRecipeHotkey);

            // BetterHandbook already puts "show uses" on U with its own window. Two windows for
            // one key press would be confusing, so leave U to it when it is installed.
            if (api.ModLoader?.IsModEnabled(BetterHandbookModId) != true)
            {
                api.Input.RegisterHotKey(
                    UsesHotkeyCode,
                    HandbookFeatures.Text("hotkey-uses", "Enhanced Handbook: show what the item under the mouse is used in"),
                    GlKeys.U,
                    HotkeyType.GUIOrOtherControls);
                api.Input.SetHotKeyHandler(UsesHotkeyCode, OnUsesHotkey);
            }
        }

        internal static void ClearCaches()
        {
            usesStacksByToken.Clear();
            usesCache.Clear();
        }

        internal static void Reset()
        {
            ClearCaches();
            capi = null;
        }

        private static bool OnRecipeHotkey(KeyCombination keys) => RunSafely(() => HandleHotkey(showUses: false));

        private static bool OnUsesHotkey(KeyCombination keys) => RunSafely(() => HandleHotkey(showUses: true));

        private static bool RunSafely(System.Func<bool> action)
        {
            try
            {
                return action();
            }
            catch (Exception ex)
            {
                if (!failureLogged)
                {
                    failureLogged = true;
                    capi?.Logger?.Error("[Enhanced Handbook] Recipe lookup failed. Further failures will not be logged: {0}", ex);
                }

                return false;
            }
        }

        private static bool HandleHotkey(bool showUses)
        {
            if (capi == null || !HandbookCategoryManager.LookupEnabled)
            {
                return false;
            }

            ItemStack stack = GetHoveredStack();
            if (stack?.Collectible == null)
            {
                return false;
            }

            return showUses ? ShowUses(stack) : ShowRecipes(stack);
        }

        /// <summary>
        /// The item under the mouse: an inventory slot (player inventory, chests, any container
        /// dialog), else a row of the handbook list or an item picture on the open handbook page.
        /// </summary>
        private static ItemStack GetHoveredStack()
        {
            ItemStack slotStack = capi.World?.Player?.InventoryManager?.CurrentHoveredSlot?.Itemstack;
            if (slotStack != null)
            {
                return slotStack;
            }

            GuiDialogHandbook handbook = GetHandbook();
            if (handbook == null || !handbook.IsOpened())
            {
                return null;
            }

            return HandbookPageDragManager.TryGetHoveredHandbookStack(handbook, capi.Input.MouseX, capi.Input.MouseY, out ItemStack stack)
                ? stack
                : null;
        }

        internal static GuiDialogHandbook GetHandbook()
        {
            return capi?.Gui?.LoadedGuis?.OfType<GuiDialogSurvivalHandbook>().FirstOrDefault();
        }

        private static GuiDialogHandbook OpenHandbook()
        {
            GuiDialogHandbook handbook = GetHandbook();
            if (handbook == null)
            {
                return null;
            }

            if (!handbook.IsOpened())
            {
                handbook.TryOpen();
            }

            // The key press that triggered the lookup arrives next as a typed character. Without
            // this it would land in the focused search box ("uses:flintu").
            handbook.ignoreNextKeyPress = true;
            return handbook;
        }

        // ---------------------------------------------------------------- R: recipes

        private static bool ShowRecipes(ItemStack stack)
        {
            GuiDialogHandbook handbook = OpenHandbook();
            if (handbook == null)
            {
                return false;
            }

            string pageCode = stack.Collectible.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(capi.World, stack)
                ?? GuiHandbookItemStackPage.PageCodeForStack(stack);

            bool opened = handbook.OpenDetailPageFor(pageCode)
                || handbook.OpenDetailPageFor(GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(stack.Collectible)));

            if (opened)
            {
                ScrollToHeading(handbook, Lang.Get("Created by"));
            }

            return true;
        }

        /// <summary>Scrolls the open handbook page so the given section heading is at the top.</summary>
        private static void ScrollToHeading(GuiDialogHandbook handbook, string heading)
        {
            if (string.IsNullOrWhiteSpace(heading) || DetailViewGuiField?.GetValue(handbook) is not GuiComposer detail)
            {
                return;
            }

            GuiElementRichtext richtext = detail.GetRichtext("richtext");
            GuiElementScrollbar scrollbar = detail.GetScrollbar("scrollbar");
            if (richtext?.Components == null || scrollbar == null)
            {
                return;
            }

            string wanted = heading.Trim();
            RichTextComponentBase headingComponent = richtext.Components.FirstOrDefault(component =>
                component is RichTextComponent text
                && component is not LinkTextComponent
                && text.DisplayText != null
                && string.Equals(text.DisplayText.Trim(), wanted, StringComparison.OrdinalIgnoreCase));

            if (headingComponent?.BoundsPerLine == null || headingComponent.BoundsPerLine.Length == 0)
            {
                return;
            }

            double scale = GuiElement.scaled(1);
            float y = (float)(headingComponent.BoundsPerLine[0].Y / (scale > 0 ? scale : 1));
            double listHeight = ListHeightField?.GetValue(handbook) is double height ? height : 500d;
            float maxY = (float)Math.Max(0, richtext.Bounds.fixedHeight - listHeight);
            y = Math.Max(0, Math.Min(maxY, y - 5));

            scrollbar.CurrentYPosition = y;
            DetailScrollMethod?.Invoke(handbook, new object[] { y });
        }

        // ---------------------------------------------------------------- U: uses

        private static bool ShowUses(ItemStack stack)
        {
            GuiDialogHandbook handbook = OpenHandbook();
            if (handbook == null)
            {
                return false;
            }

            string token = stack.Collectible.Code.ToShortString();
            usesStacksByToken[token] = stack.Clone();
            usesCache.Remove(token);

            handbook.Search(HandbookLookupQuery.UsesPrefix + token);
            return true;
        }

        /// <summary>Opens the handbook list with everything from one mod (the item page's "More from" link).</summary>
        private static void ShowModPages(string domain)
        {
            GuiDialogHandbook handbook = GetHandbook();
            if (handbook == null || string.IsNullOrEmpty(domain))
            {
                return;
            }

            if (!handbook.IsOpened())
            {
                handbook.TryOpen();
            }

            handbook.Search(HandbookLookupQuery.ModPrefix + domain);
        }

        // ---------------------------------------------------------------- search filter

        /// <summary>
        /// Builds the page test for the lookup words in a search text, or null when there are none.
        /// <paramref name="remainingText"/> is the search text without them, for the normal search.
        /// </summary>
        internal static System.Func<GuiHandbookPage, bool> CreatePageFilter(string searchText, out string remainingText)
        {
            HandbookLookupQuery query = HandbookLookupQuery.Parse(searchText);
            remainingText = query.RemainingText;

            if (!query.HasLookupWords || capi == null)
            {
                return null;
            }

            HashSet<string> domains = query.ModTokens.Count > 0 ? ResolveModDomains(query.ModTokens) : null;
            UsesResult uses = query.UsesTokens.Count > 0 ? ResolveUses(query.UsesTokens) : null;

            return page =>
            {
                if (page == null)
                {
                    return false;
                }

                if (domains != null)
                {
                    string domain = (page as GuiHandbookItemStackPage)?.Stack?.Collectible?.Code?.Domain;
                    if (domain == null || !domains.Contains(domain))
                    {
                        return false;
                    }
                }

                return uses == null || uses.Matches(page);
            };
        }

        /// <summary>
        /// Every mod domain the @words point at. A word matches a mod whose id starts with it or whose
        /// name contains it (spaces ignored), so "@prim" finds Primitive Survival. "@game" and
        /// "@vanilla" are the base game.
        /// </summary>
        private static HashSet<string> ResolveModDomains(IReadOnlyList<string> tokens)
        {
            var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<Mod> mods = capi.ModLoader?.Mods?.ToList() ?? new List<Mod>();

            foreach (string rawToken in tokens)
            {
                string token = HandbookLookupQuery.NormalizeModWord(rawToken);
                if (token.Length == 0)
                {
                    continue;
                }

                if (token == "game" || token == "vanilla" || token == "vintagestory")
                {
                    domains.Add("game");
                    continue;
                }

                // Exact domains always count, even when no loaded mod claims them (asset-only mods).
                domains.Add(token);

                foreach (Mod mod in mods)
                {
                    string modId = mod?.Info?.ModID;
                    if (string.IsNullOrEmpty(modId))
                    {
                        continue;
                    }

                    if (modId.StartsWith(token, StringComparison.OrdinalIgnoreCase)
                        || HandbookLookupQuery.NormalizeModWord(mod.Info.Name).Contains(token, StringComparison.Ordinal))
                    {
                        domains.Add(modId);
                    }
                }
            }

            return domains;
        }

        private static UsesResult ResolveUses(IReadOnlyList<string> tokens)
        {
            var combined = new UsesResult();

            foreach (string token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                if (!usesCache.TryGetValue(token, out UsesResult result))
                {
                    result = BuildUses(token);
                    usesCache[token] = result;
                }

                combined.Add(result);
            }

            return combined;
        }

        private static UsesResult BuildUses(string token)
        {
            var result = new UsesResult();
            foreach (ItemStack stack in ResolveStacksForToken(token))
            {
                CollectUses(stack, result);
            }

            return result;
        }

        /// <summary>
        /// The items a uses: word stands for: the exact stack U was pressed on, else items and blocks
        /// with that code. "*" wildcards work, e.g. uses:ingot-* .
        /// </summary>
        private static IEnumerable<ItemStack> ResolveStacksForToken(string token)
        {
            if (usesStacksByToken.TryGetValue(token, out ItemStack exact) && exact != null)
            {
                yield return exact;
                yield break;
            }

            AssetLocation code;
            try
            {
                code = new AssetLocation(token.ToLowerInvariant());
            }
            catch
            {
                yield break;
            }

            if (token.Contains('*'))
            {
                IEnumerable<CollectibleObject> matches = Enumerable.Empty<CollectibleObject>();
                try
                {
                    matches = (capi.World.SearchItems(code) ?? Array.Empty<Item>()).Cast<CollectibleObject>()
                        .Concat((capi.World.SearchBlocks(code) ?? Array.Empty<Block>()).Cast<CollectibleObject>());
                }
                catch
                {
                    // An odd pattern just matches nothing.
                }

                foreach (CollectibleObject collectible in matches.Where(c => c?.Code != null).Take(500))
                {
                    yield return new ItemStack(collectible);
                }

                yield break;
            }

            Item item = capi.World.GetItem(code);
            if (item?.Code != null)
            {
                yield return new ItemStack(item);
            }

            Block block = capi.World.GetBlock(code);
            if (block?.Code != null && block.Id != 0)
            {
                yield return new ItemStack(block);
            }
        }

        /// <summary>
        /// Everything the stack is an ingredient (or tool) for: grid, smithing, knapping, clay forming,
        /// barrel and cooking recipes. Mirrors the vanilla page's "Ingredient for" section, minus
        /// molds, anvils and juicing.
        /// </summary>
        private static void CollectUses(ItemStack stack, UsesResult result)
        {
            if (stack?.Collectible == null)
            {
                return;
            }

            TryCollect(() => CollectGridUses(stack, result));
            TryCollect(() => CollectRecipeBaseUses(capi.GetSmithingRecipes(), stack, result));
            TryCollect(() => CollectRecipeBaseUses(capi.GetKnappingRecipes(), stack, result));
            TryCollect(() => CollectRecipeBaseUses(capi.GetClayformingRecipes(), stack, result));
            TryCollect(() => CollectRecipeBaseUses(capi.GetBarrelRecipes(), stack, result));
            TryCollect(() => CollectCookingUses(stack, result));
        }

        private static void TryCollect(Action collect)
        {
            try
            {
                collect();
            }
            catch (Exception ex)
            {
                capi?.Logger?.VerboseDebug("[Enhanced Handbook] Skipped one recipe type in the uses lookup: {0}", ex.Message);
            }
        }

        private static void CollectGridUses(ItemStack stack, UsesResult result)
        {
            List<GridRecipe> recipes = capi.World.GridRecipes;
            if (recipes == null)
            {
                return;
            }

            foreach (GridRecipe recipe in recipes)
            {
                CraftingRecipeIngredient[] ingredients = recipe?.ResolvedIngredients;
                if (ingredients == null || !recipe.Enabled)
                {
                    continue;
                }

                foreach (CraftingRecipeIngredient ingredient in ingredients)
                {
                    if (ingredient == null || !ingredient.SatisfiesAsIngredient(stack, false))
                    {
                        continue;
                    }

                    result.AddOutput(GetGridOutput(recipe, ingredient, stack));
                    break;
                }
            }
        }

        /// <summary>The output for this particular input, so a wood-typed recipe gives the matching wood.</summary>
        private static ItemStack GetGridOutput(GridRecipe recipe, CraftingRecipeIngredient matched, ItemStack stack)
        {
            try
            {
                var outSlot = new DummySlot();
                var inSlots = new DummySlot[recipe.Width * recipe.Height];

                for (int x = 0; x < recipe.Width; x++)
                {
                    for (int y = 0; y < recipe.Height; y++)
                    {
                        CraftingRecipeIngredient cell = recipe.GetElementInGrid(y, x, recipe.ResolvedIngredients, recipe.Width);
                        ItemStack cellStack = cell == matched ? stack.Clone() : cell?.ResolvedItemStack?.Clone();
                        inSlots[y * recipe.Width + x] = new DummySlot(cellStack);
                    }
                }

                recipe.GenerateOutputStack(inSlots, outSlot);
                if (outSlot.Itemstack != null)
                {
                    return outSlot.Itemstack;
                }
            }
            catch
            {
                // Fall back to the recipe's plain output below.
            }

            return recipe.RecipeOutput?.ResolvedItemStack;
        }

        private static void CollectRecipeBaseUses(IEnumerable<IRecipeBase> recipes, ItemStack stack, UsesResult result)
        {
            if (recipes == null)
            {
                return;
            }

            foreach (IRecipeBase recipe in recipes)
            {
                if (recipe == null || !recipe.Enabled)
                {
                    continue;
                }

                try
                {
                    if (recipe.RecipeIngredients?.Any(ingredient => ingredient != null && ingredient.SatisfiesAsIngredient(stack, false)) == true)
                    {
                        result.AddOutput(recipe.RecipeOutput?.ResolvedItemStack);
                    }
                }
                catch
                {
                    // A recipe without ingredients or output throws here; skip just that one.
                }
            }
        }

        private static void CollectCookingUses(ItemStack stack, UsesResult result)
        {
            foreach (CookingRecipe recipe in capi.GetCookingRecipes() ?? new List<CookingRecipe>())
            {
                if (recipe?.Ingredients == null || !recipe.Ingredients.Any(ingredient => ingredient?.GetMatchingStack(stack) != null))
                {
                    continue;
                }

                if (recipe.CooksInto?.ResolvedItemStack is ItemStack cooksInto)
                {
                    result.AddOutput(cooksInto);
                }
                else if (!string.IsNullOrEmpty(recipe.Code))
                {
                    result.PageCodes.Add("handbook-mealrecipe-" + recipe.Code);
                }
            }

            CookingRecipe[] pieRecipes = ObjectCacheUtil.TryGet<CookingRecipe[]>(capi, "handbookpierecipes");
            if (pieRecipes == null)
            {
                return;
            }

            foreach (CookingRecipe recipe in pieRecipes)
            {
                if (recipe?.Ingredients == null || recipe.CooksInto?.ResolvedItemStack != null || string.IsNullOrEmpty(recipe.Code))
                {
                    continue;
                }

                if (recipe.Ingredients.Any(ingredient => ingredient?.GetMatchingStack(stack) != null))
                {
                    result.PageCodes.Add("handbook-mealrecipe-" + recipe.Code + "-pie");
                }
            }
        }

        private sealed class UsesResult
        {
            /// <summary>"item:game:plank-oak" style keys for the outputs, matched against item and block pages.</summary>
            internal HashSet<string> OutputKeys { get; } = new(StringComparer.OrdinalIgnoreCase);

            /// <summary>Pages without a stack, such as meal recipes.</summary>
            internal HashSet<string> PageCodes { get; } = new(StringComparer.OrdinalIgnoreCase);

            internal void AddOutput(ItemStack output)
            {
                string key = KeyFor(output);
                if (key != null)
                {
                    OutputKeys.Add(key);
                }
            }

            internal void Add(UsesResult other)
            {
                OutputKeys.UnionWith(other.OutputKeys);
                PageCodes.UnionWith(other.PageCodes);
            }

            internal bool Matches(GuiHandbookPage page)
            {
                if (page is GuiHandbookItemStackPage stackPage)
                {
                    string key = KeyFor(stackPage.Stack);
                    return key != null && OutputKeys.Contains(key);
                }

                return page.PageCode != null && PageCodes.Contains(page.PageCode);
            }

            private static string KeyFor(ItemStack stack)
            {
                AssetLocation code = stack?.Collectible?.Code;
                return code == null ? null : stack.Class + ":" + code;
            }
        }

        // ---------------------------------------------------------------- "More from this mod" link

        /// <summary>
        /// Postfix on the vanilla item page's first block (icon, name, description). Vanilla already
        /// says "Mod: X" there for modded items; this adds a link that lists everything from that mod.
        /// </summary>
        public static void AddGeneralInfoPostfix(ICoreClientAPI capi, ItemStack stack, List<RichTextComponentBase> components)
        {
            try
            {
                if (!HandbookCategoryManager.LookupEnabled || capi == null || components == null)
                {
                    return;
                }

                string domain = stack?.Collectible?.Code?.Domain;
                if (string.IsNullOrEmpty(domain) || string.Equals(domain, "game", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string modName = capi.ModLoader?.GetMod(domain)?.Info?.Name;
                if (string.IsNullOrWhiteSpace(modName))
                {
                    modName = domain;
                }

                string format = HandbookFeatures.Text("lookup-more-from-mod", "Show everything from {0}");
                string text;
                try
                {
                    text = string.Format(format, modName);
                }
                catch (FormatException)
                {
                    text = "Show everything from " + modName;
                }

                components.Add(new LinkTextComponent(capi, text + "\n", CairoFont.WhiteSmallText(), _ => ShowModPages(domain)));
            }
            catch (Exception ex)
            {
                if (!failureLogged)
                {
                    failureLogged = true;
                    capi?.Logger?.Error("[Enhanced Handbook] Could not add the mod link to a handbook page: {0}", ex);
                }
            }
        }
    }

    /// <summary>
    /// Splits a handbook search text into the lookup words (<c>@mod</c>, <c>uses:item</c>) and the
    /// rest. Pure string handling, no game types, so it is easy to test.
    /// </summary>
    internal sealed class HandbookLookupQuery
    {
        internal const string ModPrefix = "@";
        internal const string UsesPrefix = "uses:";

        private HandbookLookupQuery(List<string> modTokens, List<string> usesTokens, string remainingText, bool hasLookupWords)
        {
            ModTokens = modTokens;
            UsesTokens = usesTokens;
            RemainingText = remainingText;
            HasLookupWords = hasLookupWords;
        }

        /// <summary>The words after each @, as typed (may be empty while the player is still typing).</summary>
        internal IReadOnlyList<string> ModTokens { get; }

        /// <summary>The item codes after each uses:, as typed.</summary>
        internal IReadOnlyList<string> UsesTokens { get; }

        /// <summary>The search text with the lookup words taken out, for the normal search.</summary>
        internal string RemainingText { get; }

        /// <summary>True when at least one lookup word has something after its prefix.</summary>
        internal bool HasLookupWords { get; }

        internal static HandbookLookupQuery Parse(string searchText)
        {
            var modTokens = new List<string>();
            var usesTokens = new List<string>();

            if (string.IsNullOrWhiteSpace(searchText))
            {
                return new HandbookLookupQuery(modTokens, usesTokens, searchText ?? string.Empty, false);
            }

            var remaining = new StringBuilder();
            bool sawPrefix = false;

            foreach (string word in searchText.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (word.StartsWith(ModPrefix, StringComparison.Ordinal))
                {
                    sawPrefix = true;
                    string token = word.Substring(ModPrefix.Length).Trim();
                    if (token.Length > 0)
                    {
                        modTokens.Add(token);
                    }

                    continue;
                }

                if (word.StartsWith(UsesPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    sawPrefix = true;
                    string token = word.Substring(UsesPrefix.Length).Trim();
                    if (token.Length > 0)
                    {
                        usesTokens.Add(token);
                    }

                    continue;
                }

                if (remaining.Length > 0)
                {
                    remaining.Append(' ');
                }

                remaining.Append(word);
            }

            // Text without any lookup word is passed through untouched (spacing included), so the
            // normal search sees exactly what was typed.
            string remainingText = sawPrefix ? remaining.ToString() : searchText;
            return new HandbookLookupQuery(modTokens, usesTokens, remainingText, modTokens.Count > 0 || usesTokens.Count > 0);
        }

        /// <summary>Lower case without spaces, dashes or underscores, so "Primitive Survival" matches "@primitivesurvival".</summary>
        internal static string NormalizeModWord(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    builder.Append(char.ToLowerInvariant(ch));
                }
            }

            return builder.ToString();
        }
    }
}
