using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// The "Craftable" filter: narrows whatever the handbook is showing (any tab, custom category,
    /// search result or group) to pages the player can craft in the grid right now, from their own
    /// inventory and, optionally, nearby containers.
    ///
    /// Concept from the ShowCraftable mod (same author), rebuilt to run entirely on the client:
    /// container contents of loaded chunks are already synced to the client with the block entity
    /// data, so there is no server part, no network packet and nothing a modified client could abuse.
    ///
    /// Flow:
    ///  1. The category build registers every grid recipe with its handbook page code (<see cref="SetRecipes"/>).
    ///  2. <see cref="RequestRefresh"/> takes a snapshot of the available items on the main thread
    ///     (cheap: player inventories plus the block entities of nearby chunks, not every block position).
    ///  3. The recipe check runs on a worker thread. Only recipes whose exact ingredients are all
    ///     present are tested in full; wildcard matches are memoized per snapshot.
    ///  4. When the result set changes, open handbooks are re-filtered on the main thread.
    /// </summary>
    internal static class HandbookCraftable
    {
        internal const string ToggleKey = "enhancedhandbook-craftable-toggle";
        internal const string HoverKey = "enhancedhandbook-craftable-hover";

        private const int RefreshDebounceMs = 250;
        private const int VerticalReachBelow = 3;
        private const int VerticalReachAbove = 4;

        private static ICoreClientAPI capi;

        /// <summary>Feature switch from the Customize panel (shows the button).</summary>
        private static bool featureEnabled;

        /// <summary>The button state: filter on or off.</summary>
        private static bool filterOn;

        private static bool includeNearbyStorage = true;
        private static int searchRadius = 16;

        private static volatile RecipeEntry[] recipes = Array.Empty<RecipeEntry>();

        /// <summary>Page codes that can be crafted, from the last finished check. Replaced, never mutated.</summary>
        private static volatile HashSet<string> craftablePageCodes;

        private static int refreshGeneration;
        private static long refreshCallbackId;
        private static bool refreshQueued;
        private static bool inventoryHooksAttached;
        private static readonly List<(IInventory inventory, Action<int> handler)> inventoryHooks = new();

        internal static bool FeatureEnabled => featureEnabled;

        /// <summary>True when the filter is switched on and should narrow the list.</summary>
        internal static bool Active => featureEnabled && filterOn;

        internal static void Initialize(ICoreClientAPI api)
        {
            capi = api;
        }

        internal static void Shutdown()
        {
            DetachInventoryHooks();
            CancelPendingRefresh();
            Interlocked.Increment(ref refreshGeneration);
            craftablePageCodes = null;
            recipes = Array.Empty<RecipeEntry>();
            capi = null;
        }

        internal static void ApplyConfig(HandbookCategoriesConfig config)
        {
            if (config == null)
            {
                return;
            }

            featureEnabled = config.ShowCraftableButton;
            filterOn = featureEnabled && config.CraftableOnly;
            includeNearbyStorage = config.CraftableIncludeNearbyStorage;
            searchRadius = Math.Clamp(config.CraftableSearchRadius, 0, 64);

            if (!Active)
            {
                DetachInventoryHooks();
            }
        }

        /// <summary>Turns the filter on or off from the handbook button. Returns true when the state changed.</summary>
        internal static bool TrySetFilter(bool enabled)
        {
            if (!featureEnabled || filterOn == enabled)
            {
                return false;
            }

            filterOn = enabled;
            StoreFilterSetting();

            if (enabled)
            {
                RequestRefresh(immediate: true);
            }
            else
            {
                DetachInventoryHooks();
                CancelPendingRefresh();
            }

            return true;
        }

        /// <summary>Called by the category build with every grid recipe that has a handbook page.</summary>
        internal static void SetRecipes(IEnumerable<(GridRecipe recipe, string pageCode)> recipesWithPages)
        {
            var list = new List<RecipeEntry>();
            if (recipesWithPages != null)
            {
                foreach ((GridRecipe recipe, string pageCode) in recipesWithPages)
                {
                    RecipeEntry entry = RecipeEntry.TryCreate(recipe, pageCode);
                    if (entry != null)
                    {
                        list.Add(entry);
                    }
                }
            }

            recipes = list.ToArray();

            if (Active)
            {
                RequestRefresh(immediate: false);
            }
        }

        /// <summary>
        /// Whether a page passes the filter. A group passes when any member does. Until the first
        /// check of the session finishes the list is empty rather than unfiltered; after that the
        /// last result is shown while a new check runs, so the list doesn't flash.
        /// </summary>
        internal static bool IsPageCraftable(GuiHandbookPage page)
        {
            HashSet<string> codes = craftablePageCodes;
            if (codes == null || page == null)
            {
                return false;
            }

            if (page is GroupHandbookPage group)
            {
                return group.Members != null && group.Members.Any(IsPageCraftable);
            }

            return page is GuiHandbookItemStackPage itemPage
                && !string.IsNullOrEmpty(itemPage.PageCode)
                && codes.Contains(itemPage.PageCode);
        }

        /// <summary>Called when the handbook opens, so containers that changed while it was closed are counted.</summary>
        internal static void OnHandbookOpened()
        {
            if (Active)
            {
                RequestRefresh(immediate: true);
            }
        }

        /// <summary>
        /// Schedules a new check. Bursts (moving a stack fires several slot events) are coalesced
        /// into one check after a short delay.
        /// </summary>
        internal static void RequestRefresh(bool immediate)
        {
            if (capi == null || !Active)
            {
                return;
            }

            AttachInventoryHooks();

            if (immediate)
            {
                CancelPendingRefresh();
                StartRefresh();
                return;
            }

            if (refreshQueued)
            {
                return;
            }

            refreshQueued = true;
            refreshCallbackId = capi.Event.RegisterCallback(_ =>
            {
                refreshQueued = false;
                StartRefresh();
            }, RefreshDebounceMs);
        }

        private static void CancelPendingRefresh()
        {
            if (refreshQueued && capi != null)
            {
                capi.Event.UnregisterCallback(refreshCallbackId);
            }

            refreshQueued = false;
        }

        private static void StartRefresh()
        {
            if (capi?.World?.Player?.Entity == null || !Active)
            {
                return;
            }

            ItemPool pool;
            bool hasTraitCheck;
            Func<string, bool> traitCheck;
            try
            {
                pool = TakeSnapshot(capi);
                traitCheck = CreateTraitCheck(capi, out hasTraitCheck);
            }
            catch (Exception ex)
            {
                capi.Logger.Warning("[Enhanced Handbook] Craftable filter could not read the inventory: {0}", ex);
                return;
            }

            RecipeEntry[] recipeSnapshot = recipes;
            int generation = Interlocked.Increment(ref refreshGeneration);
            ICoreClientAPI api = capi;

            Task.Run(() =>
            {
                HashSet<string> result;
                try
                {
                    result = ComputeCraftablePages(recipeSnapshot, pool, hasTraitCheck ? traitCheck : null);
                }
                catch (Exception ex)
                {
                    api.Logger.Warning("[Enhanced Handbook] Craftable filter check failed: {0}", ex);
                    return;
                }

                api.Event.EnqueueMainThreadTask(() => OnRefreshFinished(generation, result), "enhancedhandbook-craftable");
            });
        }

        private static void OnRefreshFinished(int generation, HashSet<string> result)
        {
            // A newer check was started (or the filter was turned off) while this one ran.
            if (generation != refreshGeneration || !Active)
            {
                return;
            }

            HashSet<string> previous = craftablePageCodes;
            craftablePageCodes = result;

            if (previous != null && previous.SetEquals(result))
            {
                return;
            }

            HandbookCategoryPatches.RefilterOpenHandbooks();
        }

        // ---------------------------------------------------------------------------------------
        // Snapshot (main thread)
        // ---------------------------------------------------------------------------------------

        private static ItemPool TakeSnapshot(ICoreClientAPI api)
        {
            var pool = new ItemPool();
            IPlayer player = api.World.Player;
            IPlayerInventoryManager inventories = player.InventoryManager;

            foreach (string className in PlayerInventoryClassNames)
            {
                AddInventory(pool, inventories.GetOwnInventory(className));
            }

            if (includeNearbyStorage && searchRadius > 0)
            {
                AddNearbyContainers(api, player, pool);
            }

            pool.Seal();
            return pool;
        }

        private static readonly string[] PlayerInventoryClassNames =
        {
            GlobalConstants.hotBarInvClassName,
            GlobalConstants.backpackInvClassName,
            GlobalConstants.craftingInvClassName,
            GlobalConstants.mousecursorInvClassName
        };

        private static void AddInventory(ItemPool pool, IInventory inventory)
        {
            if (inventory == null)
            {
                return;
            }

            foreach (ItemSlot slot in inventory)
            {
                ItemStack stack = slot?.Itemstack;
                if (stack?.Collectible != null && stack.StackSize > 0)
                {
                    pool.Add(stack);
                }
            }
        }

        /// <summary>
        /// Visits only the block entities of the chunks around the player (not every block position),
        /// and skips containers the player couldn't open themselves.
        /// </summary>
        private static void AddNearbyContainers(ICoreClientAPI api, IPlayer player, ItemPool pool)
        {
            BlockPos center = player.Entity.Pos.AsBlockPos;
            IBlockAccessor blockAccessor = api.World.BlockAccessor;
            int chunkSize = GlobalConstants.ChunkSize;

            int minX = center.X - searchRadius, maxX = center.X + searchRadius;
            int minY = center.Y - VerticalReachBelow, maxY = center.Y + VerticalReachAbove;
            int minZ = center.Z - searchRadius, maxZ = center.Z + searchRadius;

            ModSystemBlockReinforcement reinforcement = api.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
            var seenInventories = new HashSet<IInventory>();

            for (int cx = Math.Max(0, minX) / chunkSize; cx <= maxX / chunkSize; cx++)
            {
                for (int cy = Math.Max(0, minY) / chunkSize; cy <= maxY / chunkSize; cy++)
                {
                    for (int cz = Math.Max(0, minZ) / chunkSize; cz <= maxZ / chunkSize; cz++)
                    {
                        IWorldChunk chunk = blockAccessor.GetChunk(cx, cy, cz);
                        Dictionary<BlockPos, BlockEntity> blockEntities = chunk?.BlockEntities;
                        if (blockEntities == null || blockEntities.Count == 0)
                        {
                            continue;
                        }

                        foreach (KeyValuePair<BlockPos, BlockEntity> pair in blockEntities)
                        {
                            BlockPos pos = pair.Key;
                            if (pos == null
                                || pos.X < minX || pos.X > maxX
                                || pos.Y < minY || pos.Y > maxY
                                || pos.Z < minZ || pos.Z > maxZ)
                            {
                                continue;
                            }

                            if (pair.Value is not IBlockEntityContainer container)
                            {
                                continue;
                            }

                            IInventory inventory = container.Inventory;
                            if (inventory == null || !seenInventories.Add(inventory))
                            {
                                continue;
                            }

                            if (!CanUse(api, player, reinforcement, pos))
                            {
                                continue;
                            }

                            AddInventory(pool, inventory);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Client-side version of the land claim and reinforcement lock checks. The game's own
        /// <c>Claims.TestAccess</c> always says yes on the client, so the claim data is read directly.
        /// When in doubt the container is skipped, so the filter never promises items the player can't take.
        /// </summary>
        private static bool CanUse(ICoreClientAPI api, IPlayer player, ModSystemBlockReinforcement reinforcement, BlockPos pos)
        {
            try
            {
                if (reinforcement != null && reinforcement.IsLockedForInteract(pos, player))
                {
                    return false;
                }

                LandClaim[] claims = api.World.Claims?.Get(pos);
                if (claims == null || claims.Length == 0)
                {
                    return true;
                }

                foreach (LandClaim claim in claims)
                {
                    if (claim != null && !ClaimAllowsUse(claim, player))
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool ClaimAllowsUse(LandClaim claim, IPlayer player)
        {
            string uid = player.PlayerUID;
            if (uid != null && uid.Equals(claim.OwnedByPlayerUid))
            {
                return true;
            }

            PlayerGroupMembership[] groups = player.Groups ?? Array.Empty<PlayerGroupMembership>();

            if (claim.OwnedByPlayerGroupUid > 0 && groups.Any(group => group != null && group.GroupUid == claim.OwnedByPlayerGroupUid))
            {
                return true;
            }

            if (claim.AllowUseEveryone)
            {
                return true;
            }

            if (uid != null
                && claim.PermittedPlayerUids != null
                && claim.PermittedPlayerUids.TryGetValue(uid, out EnumBlockAccessFlags flags)
                && (flags & EnumBlockAccessFlags.Use) != 0)
            {
                return true;
            }

            if (claim.PermittedPlayerGroupIds != null)
            {
                foreach (PlayerGroupMembership group in groups)
                {
                    if (group != null
                        && claim.PermittedPlayerGroupIds.TryGetValue(group.GroupUid, out EnumBlockAccessFlags groupFlags)
                        && (groupFlags & EnumBlockAccessFlags.Use) != 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Func<string, bool> CreateTraitCheck(ICoreClientAPI api, out bool available)
        {
            CharacterSystem characters = api.ModLoader.GetModSystem<CharacterSystem>();
            IPlayer player = api.World.Player;
            if (characters == null || player == null)
            {
                available = false;
                return null;
            }

            // Resolve each trait once on the main thread; the worker only reads this dictionary.
            var results = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (RecipeEntry entry in recipes)
            {
                string trait = entry.RequiresTrait;
                if (trait != null && !results.ContainsKey(trait))
                {
                    bool has;
                    try
                    {
                        has = characters.HasTrait(player, trait);
                    }
                    catch (Exception)
                    {
                        has = true;
                    }

                    results[trait] = has;
                }
            }

            available = true;
            return trait => !results.TryGetValue(trait, out bool has) || has;
        }

        // ---------------------------------------------------------------------------------------
        // Check (worker thread)
        // ---------------------------------------------------------------------------------------

        private static HashSet<string> ComputeCraftablePages(RecipeEntry[] recipeList, ItemPool pool, Func<string, bool> hasTrait)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (recipeList == null || recipeList.Length == 0 || pool.IsEmpty)
            {
                return result;
            }

            var wildcardMatches = new Dictionary<string, int[]>(StringComparer.Ordinal);
            int[] remaining = new int[pool.Count];

            foreach (RecipeEntry recipe in recipeList)
            {
                if (result.Contains(recipe.PageCode))
                {
                    continue;
                }

                if (recipe.RequiresTrait != null && hasTrait != null && !hasTrait(recipe.RequiresTrait))
                {
                    continue;
                }

                // Fast reject: every exact ingredient's item must be somewhere in the pool.
                if (!recipe.ExactCollectibles.All(pool.HasCollectible))
                {
                    continue;
                }

                if (recipe.CanCraft(pool, remaining, wildcardMatches))
                {
                    result.Add(recipe.PageCode);
                }
            }

            return result;
        }

        private static void StoreFilterSetting()
        {
            if (capi == null)
            {
                return;
            }

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();
            if (config.CraftableOnly == filterOn)
            {
                return;
            }

            config.CraftableOnly = filterOn;
            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            HandbookCategoryManager.RememberConfigFileTimes();
        }

        // ---------------------------------------------------------------------------------------
        // Inventory change hooks: re-check while the filter is on and a handbook is open.
        // ---------------------------------------------------------------------------------------

        private static void AttachInventoryHooks()
        {
            if (inventoryHooksAttached || capi?.World?.Player?.InventoryManager == null)
            {
                return;
            }

            foreach (string className in PlayerInventoryClassNames)
            {
                if (className == GlobalConstants.mousecursorInvClassName)
                {
                    // Picking a stack up and putting it down fires twice; the other inventories already cover it.
                    continue;
                }

                IInventory inventory = capi.World.Player.InventoryManager.GetOwnInventory(className);
                if (inventory == null)
                {
                    continue;
                }

                Action<int> handler = _ => OnPlayerSlotModified();
                inventory.SlotModified += handler;
                inventoryHooks.Add((inventory, handler));
            }

            inventoryHooksAttached = true;
        }

        private static void DetachInventoryHooks()
        {
            foreach ((IInventory inventory, Action<int> handler) in inventoryHooks)
            {
                try
                {
                    inventory.SlotModified -= handler;
                }
                catch (Exception)
                {
                    // The inventory is gone with the world; nothing to unhook.
                }
            }

            inventoryHooks.Clear();
            inventoryHooksAttached = false;
        }

        private static void OnPlayerSlotModified()
        {
            if (!Active || capi?.Gui?.OpenedGuis == null)
            {
                return;
            }

            // With the handbook closed, the next open re-checks anyway.
            if (capi.Gui.OpenedGuis.OfType<GuiDialogHandbook>().Any())
            {
                RequestRefresh(immediate: false);
            }
        }

        // ---------------------------------------------------------------------------------------
        // Data
        // ---------------------------------------------------------------------------------------

        /// <summary>
        /// The items available to craft with, merged into distinct stacks with counts. Built on the
        /// main thread, then only read by the worker.
        /// </summary>
        private sealed class ItemPool
        {
            private readonly List<ItemStack> samples = new();
            private readonly List<int> counts = new();
            private readonly Dictionary<CollectibleKey, List<int>> indicesByCollectible = new();
            private readonly Dictionary<EnumItemClass, List<int>> indicesByClass = new();

            internal int Count => samples.Count;

            internal bool IsEmpty => samples.Count == 0;

            internal ItemStack this[int index] => samples[index];

            internal int CountAt(int index) => counts[index];

            internal void Add(ItemStack stack)
            {
                var key = new CollectibleKey(stack.Class, stack.Collectible.Id);
                if (!indicesByCollectible.TryGetValue(key, out List<int> indices))
                {
                    indices = new List<int>(1);
                    indicesByCollectible[key] = indices;
                }

                foreach (int index in indices)
                {
                    if (samples[index].Equals(capi?.World, stack, GlobalConstants.IgnoredStackAttributes))
                    {
                        counts[index] += stack.StackSize;
                        return;
                    }
                }

                // Clone so the worker never reads a stack the game is changing.
                ItemStack sample = stack.Clone();
                sample.StackSize = 1;
                indices.Add(samples.Count);
                samples.Add(sample);
                counts.Add(stack.StackSize);
            }

            internal void Seal()
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    EnumItemClass itemClass = samples[i].Class;
                    if (!indicesByClass.TryGetValue(itemClass, out List<int> list))
                    {
                        list = new List<int>();
                        indicesByClass[itemClass] = list;
                    }

                    list.Add(i);
                }
            }

            internal bool HasCollectible(CollectibleKey key) => indicesByCollectible.ContainsKey(key);

            internal IReadOnlyList<int> IndicesFor(CollectibleKey key)
            {
                return indicesByCollectible.TryGetValue(key, out List<int> indices) ? indices : (IReadOnlyList<int>)Array.Empty<int>();
            }

            internal IReadOnlyList<int> IndicesFor(EnumItemClass itemClass)
            {
                return indicesByClass.TryGetValue(itemClass, out List<int> indices) ? indices : (IReadOnlyList<int>)Array.Empty<int>();
            }
        }

        internal readonly struct CollectibleKey : IEquatable<CollectibleKey>
        {
            internal readonly EnumItemClass Class;
            internal readonly int Id;

            internal CollectibleKey(EnumItemClass itemClass, int id)
            {
                Class = itemClass;
                Id = id;
            }

            public bool Equals(CollectibleKey other) => Class == other.Class && Id == other.Id;

            public override bool Equals(object obj) => obj is CollectibleKey other && Equals(other);

            public override int GetHashCode() => ((int)Class * 397) ^ Id;
        }

        /// <summary>One ingredient demand of a recipe: identical grid cells are merged and their quantities added.</summary>
        private sealed class Demand
        {
            internal CraftingRecipeIngredient Ingredient;
            internal int Quantity;
            internal bool IsTool;
            internal bool IsWildcard;
            internal CollectibleKey ExactKey;
            internal string WildcardKey;
        }

        private sealed class RecipeEntry
        {
            internal string PageCode;
            internal string RequiresTrait;
            internal CollectibleKey[] ExactCollectibles;

            /// <summary>Exact demands first, then wildcards, so a wildcard never takes what an exact cell needs.</summary>
            private Demand[] demands;

            internal static RecipeEntry TryCreate(GridRecipe recipe, string pageCode)
            {
                CraftingRecipeIngredient[] cells = recipe?.ResolvedIngredients;
                if (cells == null || string.IsNullOrEmpty(pageCode))
                {
                    return null;
                }

                var merged = new List<Demand>();
                foreach (CraftingRecipeIngredient cell in cells)
                {
                    if (cell == null)
                    {
                        continue;
                    }

                    bool wildcard = cell.IsWildCard;
                    ItemStack resolved = cell.ResolvedItemStack;
                    if (!wildcard && resolved?.Collectible == null)
                    {
                        // An exact ingredient that didn't resolve can never be satisfied.
                        return null;
                    }

                    string signature = wildcard ? BuildWildcardKey(cell) : null;
                    CollectibleKey exactKey = wildcard ? default : new CollectibleKey(resolved.Class, resolved.Collectible.Id);
                    int quantity = Math.Max(1, cell.Quantity);

                    Demand existing = merged.FirstOrDefault(demand =>
                        demand.IsTool == cell.IsTool
                        && demand.IsWildcard == wildcard
                        && (wildcard
                            ? string.Equals(demand.WildcardKey, signature, StringComparison.Ordinal)
                            : demand.ExactKey.Equals(exactKey) && resolved.Equals(capi?.World, demand.Ingredient.ResolvedItemStack, GlobalConstants.IgnoredStackAttributes)));

                    if (existing != null)
                    {
                        if (!existing.IsTool)
                        {
                            existing.Quantity += quantity;
                        }

                        continue;
                    }

                    merged.Add(new Demand
                    {
                        Ingredient = cell,
                        Quantity = quantity,
                        IsTool = cell.IsTool,
                        IsWildcard = wildcard,
                        ExactKey = exactKey,
                        WildcardKey = signature
                    });
                }

                if (merged.Count == 0)
                {
                    return null;
                }

                return new RecipeEntry
                {
                    PageCode = pageCode,
                    RequiresTrait = string.IsNullOrEmpty(recipe.RequiresTrait) ? null : recipe.RequiresTrait,
                    ExactCollectibles = merged.Where(d => !d.IsWildcard).Select(d => d.ExactKey).Distinct().ToArray(),
                    demands = merged.OrderBy(d => d.IsWildcard).ThenByDescending(d => d.Quantity).ToArray()
                };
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
            /// Greedy assignment over the pool. Exact demands go first; wildcard demands then take
            /// from what is left. Tools must be present but aren't used up.
            /// </summary>
            internal bool CanCraft(ItemPool pool, int[] remaining, Dictionary<string, int[]> wildcardMatches)
            {
                // Reset only the entries this recipe touches.
                var touched = new List<int>(8);

                try
                {
                    foreach (Demand demand in demands)
                    {
                        IEnumerable<int> candidates = demand.IsWildcard
                            ? GetWildcardCandidates(demand, pool, wildcardMatches)
                            : GetExactCandidates(demand, pool);

                        int need = demand.IsTool ? 1 : demand.Quantity;

                        foreach (int index in candidates)
                        {
                            if (!touched.Contains(index))
                            {
                                touched.Add(index);
                                remaining[index] = pool.CountAt(index);
                            }

                            int have = remaining[index];
                            if (have <= 0)
                            {
                                continue;
                            }

                            if (demand.IsTool)
                            {
                                need = 0;
                                break;
                            }

                            int take = Math.Min(have, need);
                            remaining[index] = have - take;
                            need -= take;
                            if (need <= 0)
                            {
                                break;
                            }
                        }

                        if (need > 0)
                        {
                            return false;
                        }
                    }

                    return true;
                }
                finally
                {
                    foreach (int index in touched)
                    {
                        remaining[index] = 0;
                    }
                }
            }

            private static IEnumerable<int> GetExactCandidates(Demand demand, ItemPool pool)
            {
                // Exact ingredients may still care about attributes (e.g. a specific type), so let the game decide.
                return pool.IndicesFor(demand.ExactKey).Where(i => demand.Ingredient.SatisfiesAsIngredient(pool[i], false));
            }

            private static int[] GetWildcardCandidates(Demand demand, ItemPool pool, Dictionary<string, int[]> cache)
            {
                if (cache.TryGetValue(demand.WildcardKey, out int[] cached))
                {
                    return cached;
                }

                var matches = new List<int>();
                foreach (int index in pool.IndicesFor(demand.Ingredient.Type))
                {
                    if (demand.Ingredient.SatisfiesAsIngredient(pool[index], false))
                    {
                        matches.Add(index);
                    }
                }

                int[] result = matches.ToArray();
                cache[demand.WildcardKey] = result;
                return result;
            }
        }
    }
}
