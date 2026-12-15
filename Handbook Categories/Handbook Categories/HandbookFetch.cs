using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// "Fetch" button on handbook grid recipes: pulls the missing ingredients from nearby containers
    /// into the player's inventory. Only works when the server runs Enhanced Handbook too; the mod is
    /// Universal but required on neither side, so the rest of it still works anywhere.
    ///
    /// Security model (the server trusts nothing but the recipe's identity):
    ///  - The client sends only recipe signatures. The server looks up its own copy of the recipe and
    ///    works out the ingredients itself, so a client can't ask for arbitrary items.
    ///  - The search radius comes from the server config, never from the client.
    ///  - Each container is checked with the server's land claim and reinforcement lock rules.
    ///  - Requests are rate-limited per player and capped in size.
    ///  - All or nothing: nothing moves unless every missing ingredient was found.
    ///  - Items that don't fit go back where they came from; nothing is deleted.
    ///
    /// Concept from the ShowCraftable mod (same author), rebuilt.
    /// </summary>
    public class HandbookFetchSystem : ModSystem
    {
        internal const string ChannelName = "enhancedhandbook-fetch";
        private const string HarmonyId = "enhancedhandbook.fetch";
        private const int MaxSignaturesPerRequest = 32;
        private const int MaxSignatureLength = 4096;
        private const int VerticalReachBelow = 3;
        private const int VerticalReachAbove = 4;

        private static readonly string[] PlayerInventoryClassNames =
        {
            GlobalConstants.hotBarInvClassName,
            GlobalConstants.backpackInvClassName,
            GlobalConstants.craftingInvClassName,
            GlobalConstants.mousecursorInvClassName
        };

        // Client side
        private static ICoreClientAPI capi;
        private static IClientNetworkChannel clientChannel;
        private static bool serverFetchEnabled;
        private static long lastClientRequestMs;
        private Harmony harmony;

        // Server side
        private ICoreServerAPI sapi;
        private IServerNetworkChannel serverChannel;
        private HandbookFetchServerConfig serverConfig;
        private readonly Dictionary<string, long> lastRequestMsByPlayer = new(StringComparer.Ordinal);
        private Dictionary<string, GridRecipe> recipesBySignature;

        public override void Start(ICoreAPI api)
        {
            api.Network.RegisterChannel(ChannelName)
                .RegisterMessageType<FetchRequestPacket>()
                .RegisterMessageType<FetchReplyPacket>()
                .RegisterMessageType<FetchAvailabilityPacket>();
        }

        // ---------------------------------------------------------------------------------------
        // Client
        // ---------------------------------------------------------------------------------------

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            serverFetchEnabled = false;
            clientChannel = api.Network.GetChannel(ChannelName)
                .SetMessageHandler<FetchReplyPacket>(OnFetchReply)
                .SetMessageHandler<FetchAvailabilityPacket>(packet => serverFetchEnabled = packet.Enabled);

            harmony = new Harmony(HarmonyId);
            try
            {
                harmony.Patch(
                    AccessTools.Method(typeof(CollectibleBehaviorHandbookTextAndExtraInfo), "addCreatedByInfo"),
                    postfix: new HarmonyMethod(typeof(HandbookFetchSystem), nameof(AddCreatedByInfoPostfix)));
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[Enhanced Handbook] Could not add the Fetch button to handbook recipes: {0}", ex);
            }
        }

        /// <summary>True when the player may see and use the Fetch button right now.</summary>
        internal static bool ClientCanFetch =>
            capi != null
            && HandbookCraftable.FeatureEnabled
            && HandbookCraftable.FetchButtonEnabled
            && serverFetchEnabled
            && capi.Network.GetChannelState(ChannelName) == EnumChannelState.Connected;

        /// <summary>Adds a Fetch button after each grid recipe in a handbook page's "Created by" section.</summary>
        public static void AddCreatedByInfoPostfix(List<RichTextComponentBase> components)
        {
            try
            {
                if (components == null || !ClientCanFetch)
                {
                    return;
                }

                for (int i = 0; i < components.Count; i++)
                {
                    if (components[i] is SlideshowGridRecipeTextComponent slideshow
                        && (i + 1 >= components.Count || components[i + 1] is not FetchButtonComponent))
                    {
                        components.Insert(i + 1, new FetchButtonComponent(capi, () => RequestFetch(slideshow)));
                        i++;
                    }
                }
            }
            catch (Exception ex)
            {
                capi?.Logger?.Warning("[Enhanced Handbook] Adding the Fetch button failed: {0}", ex);
            }
        }

        private static void RequestFetch(SlideshowGridRecipeTextComponent slideshow)
        {
            if (!ClientCanFetch || slideshow?.GridRecipesAndUnnamedIngredients == null)
            {
                capi?.ShowChatMessage(HandbookFeatures.Text("fetch-unavailable", "Fetching isn't available on this server."));
                return;
            }

            // A small client-side cooldown just avoids double clicks; the server enforces its own.
            long now = capi.ElapsedMilliseconds;
            if (now - lastClientRequestMs < 300)
            {
                return;
            }

            lastClientRequestMs = now;

            // The recipe on screen first, then the other variants of this grid.
            var signatures = new List<string>();
            GridRecipe current = slideshow.CurrentVisibleRecipe?.Recipe;
            if (current != null)
            {
                signatures.Add(HandbookRecipeDemands.Signature(current));
            }

            foreach (GridRecipeAndUnnamedIngredients variant in slideshow.GridRecipesAndUnnamedIngredients)
            {
                string signature = HandbookRecipeDemands.Signature(variant?.Recipe);
                if (signature != null && !signatures.Contains(signature))
                {
                    signatures.Add(signature);
                }

                if (signatures.Count >= MaxSignaturesPerRequest)
                {
                    break;
                }
            }

            if (signatures.Count == 0)
            {
                return;
            }

            capi.Gui.PlaySound("menubutton_press");
            clientChannel?.SendPacket(new FetchRequestPacket { RecipeSignatures = signatures });
        }

        private static void OnFetchReply(FetchReplyPacket reply)
        {
            if (capi == null || reply == null)
            {
                return;
            }

            string text = reply.Result switch
            {
                FetchResult.Fetched => HandbookFeatures.Text("fetch-done", "Fetched {0} items.").Replace("{0}", reply.ItemsMoved.ToString()),
                FetchResult.AlreadyHave => HandbookFeatures.Text("fetch-already", "You already have everything for this recipe."),
                FetchResult.Missing => HandbookFeatures.Text("fetch-missing", "Not all ingredients are in your inventory or nearby containers."),
                FetchResult.InventoryFull => HandbookFeatures.Text("fetch-full", "Your inventory is full; some ingredients stayed in their containers."),
                FetchResult.Cooldown => HandbookFeatures.Text("fetch-cooldown", "Please wait a moment before fetching again."),
                FetchResult.Disabled => HandbookFeatures.Text("fetch-disabled", "Fetching is turned off on this server."),
                _ => HandbookFeatures.Text("fetch-unknown-recipe", "The server doesn't know this recipe.")
            };

            if (reply.Result == FetchResult.Fetched)
            {
                capi.ShowChatMessage(text);
            }
            else
            {
                capi.TriggerIngameError(typeof(HandbookFetchSystem), "enhancedhandbook-fetch", text);
            }

            HandbookCraftable.RequestRefresh(immediate: false);
        }

        // ---------------------------------------------------------------------------------------
        // Server
        // ---------------------------------------------------------------------------------------

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            serverConfig = LoadServerConfig(api);

            serverChannel = api.Network.GetChannel(ChannelName)
                .SetMessageHandler<FetchRequestPacket>(OnFetchRequest);

            api.Event.PlayerNowPlaying += player => SendAvailability(player);
            api.Event.PlayerDisconnect += player =>
            {
                if (player?.PlayerUID != null)
                {
                    lastRequestMsByPlayer.Remove(player.PlayerUID);
                }
            };

            api.ChatCommands.Create("enhancedhandbookfetch")
                .WithDescription("Turns the Enhanced Handbook Fetch button on or off for everyone, or shows its state.")
                .RequiresPrivilege(Privilege.controlserver)
                .WithArgs(api.ChatCommands.Parsers.OptionalWordRange("state", "on", "off", "status"))
                .HandleWith(OnFetchCommand);
        }

        private static HandbookFetchServerConfig LoadServerConfig(ICoreServerAPI api)
        {
            HandbookFetchServerConfig config = null;
            try
            {
                config = api.LoadModConfig<HandbookFetchServerConfig>(HandbookFetchServerConfig.FileName);
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[Enhanced Handbook] {0} could not be read, using defaults: {1}", HandbookFetchServerConfig.FileName, ex.Message);
            }

            config ??= new HandbookFetchServerConfig();
            config.Normalize();
            api.StoreModConfig(config, HandbookFetchServerConfig.FileName);
            return config;
        }

        private TextCommandResult OnFetchCommand(TextCommandCallingArgs args)
        {
            string state = args.Parsers.Count > 0 ? args[0] as string : null;
            if (string.Equals(state, "on", StringComparison.OrdinalIgnoreCase) || string.Equals(state, "off", StringComparison.OrdinalIgnoreCase))
            {
                serverConfig.FetchEnabled = string.Equals(state, "on", StringComparison.OrdinalIgnoreCase);
                sapi.StoreModConfig(serverConfig, HandbookFetchServerConfig.FileName);
                foreach (IPlayer player in sapi.World.AllOnlinePlayers)
                {
                    SendAvailability(player as IServerPlayer);
                }
            }

            return TextCommandResult.Success($"Enhanced Handbook Fetch is {(serverConfig.FetchEnabled ? "on" : "off")} (radius {serverConfig.FetchRadius}).");
        }

        private void SendAvailability(IServerPlayer player)
        {
            if (player == null || serverChannel == null)
            {
                return;
            }

            serverChannel.SendPacket(new FetchAvailabilityPacket { Enabled = serverConfig.FetchEnabled }, player);
        }

        private void Reply(IServerPlayer player, FetchResult result, int moved = 0)
        {
            serverChannel?.SendPacket(new FetchReplyPacket { Result = result, ItemsMoved = moved }, player);
        }

        private void OnFetchRequest(IServerPlayer player, FetchRequestPacket request)
        {
            try
            {
                HandleFetchRequest(player, request);
            }
            catch (Exception ex)
            {
                sapi.Logger.Error("[Enhanced Handbook] Fetch request from {0} failed: {1}", player?.PlayerName, ex);
            }
        }

        private void HandleFetchRequest(IServerPlayer player, FetchRequestPacket request)
        {
            if (player?.Entity == null || !player.Entity.Alive || player.WorldData?.CurrentGameMode == EnumGameMode.Spectator)
            {
                return;
            }

            if (!serverConfig.FetchEnabled)
            {
                Reply(player, FetchResult.Disabled);
                return;
            }

            long now = sapi.World.ElapsedMilliseconds;
            if (lastRequestMsByPlayer.TryGetValue(player.PlayerUID, out long last) && now - last < serverConfig.FetchCooldownMs)
            {
                Reply(player, FetchResult.Cooldown);
                return;
            }

            lastRequestMsByPlayer[player.PlayerUID] = now;

            List<string> signatures = request?.RecipeSignatures;
            if (signatures == null || signatures.Count == 0)
            {
                return;
            }

            // Look up the server's own copies. Anything unknown is ignored.
            List<GridRecipe> recipes = signatures
                .Take(MaxSignaturesPerRequest)
                .Where(signature => signature != null && signature.Length <= MaxSignatureLength)
                .Select(FindRecipe)
                .Where(recipe => recipe != null && recipe.Enabled)
                .Distinct()
                .ToList();

            if (recipes.Count == 0)
            {
                Reply(player, FetchResult.UnknownRecipe);
                return;
            }

            List<SourceSlot> playerSlots = CollectPlayerSlots(player);
            List<SourceSlot> containerSlots = null;

            foreach (GridRecipe recipe in recipes)
            {
                RecipeDemand[] demands = HandbookRecipeDemands.Build(recipe, sapi.World);
                if (demands == null)
                {
                    continue;
                }

                containerSlots ??= CollectContainerSlots(player);

                List<(SourceSlot source, int amount)> plan = PlanFetch(demands, playerSlots, containerSlots);
                if (plan == null)
                {
                    continue;
                }

                if (plan.Count == 0)
                {
                    Reply(player, FetchResult.AlreadyHave);
                    return;
                }

                (int moved, bool full) = ExecutePlan(player, plan);
                sapi.Logger.Audit("[Enhanced Handbook] {0} fetched {1} items for recipe {2} at {3}", player.PlayerName, moved, recipe.Name, player.Entity.Pos.AsBlockPos);
                Reply(player, full ? FetchResult.InventoryFull : FetchResult.Fetched, moved);
                return;
            }

            Reply(player, FetchResult.Missing);
        }

        private GridRecipe FindRecipe(string signature)
        {
            if (recipesBySignature == null)
            {
                recipesBySignature = new Dictionary<string, GridRecipe>(StringComparer.Ordinal);
                foreach (GridRecipe recipe in sapi.World.GridRecipes)
                {
                    string key = HandbookRecipeDemands.Signature(recipe);
                    if (key != null && !recipesBySignature.ContainsKey(key))
                    {
                        recipesBySignature[key] = recipe;
                    }
                }
            }

            return recipesBySignature.TryGetValue(signature, out GridRecipe found) ? found : null;
        }

        private sealed class SourceSlot
        {
            internal ItemSlot Slot;
            internal BlockEntity BlockEntity;
            internal int Available;
        }

        private static List<SourceSlot> CollectPlayerSlots(IServerPlayer player)
        {
            var result = new List<SourceSlot>();
            var seen = new HashSet<ItemSlot>();
            foreach (string className in PlayerInventoryClassNames)
            {
                IInventory inventory = player.InventoryManager.GetOwnInventory(className);
                if (inventory == null)
                {
                    continue;
                }

                foreach (ItemSlot slot in inventory)
                {
                    if (slot?.Itemstack?.Collectible != null && seen.Add(slot))
                    {
                        result.Add(new SourceSlot { Slot = slot, Available = slot.StackSize });
                    }
                }
            }

            return result;
        }

        private List<SourceSlot> CollectContainerSlots(IServerPlayer player)
        {
            var result = new List<SourceSlot>();
            int radius = serverConfig.FetchRadius;
            if (radius <= 0)
            {
                return result;
            }

            BlockPos center = player.Entity.Pos.AsBlockPos;
            IBlockAccessor blockAccessor = sapi.World.BlockAccessor;
            ModSystemBlockReinforcement reinforcement = sapi.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
            int chunkSize = GlobalConstants.ChunkSize;

            int minX = center.X - radius, maxX = center.X + radius;
            int minY = center.Y - VerticalReachBelow, maxY = center.Y + VerticalReachAbove;
            int minZ = center.Z - radius, maxZ = center.Z + radius;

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

                        // Copy first: moving items can change the dictionary (an emptied pile removes itself).
                        foreach (KeyValuePair<BlockPos, BlockEntity> pair in blockEntities.ToList())
                        {
                            BlockPos pos = pair.Key;
                            if (pos == null
                                || pos.X < minX || pos.X > maxX
                                || pos.Y < minY || pos.Y > maxY
                                || pos.Z < minZ || pos.Z > maxZ)
                            {
                                continue;
                            }

                            if (pair.Value is not IBlockEntityContainer container || container.Inventory == null)
                            {
                                continue;
                            }

                            if (!seenInventories.Add(container.Inventory) || !CanUse(player, reinforcement, pos))
                            {
                                continue;
                            }

                            foreach (ItemSlot slot in container.Inventory)
                            {
                                if (slot?.Itemstack?.Collectible != null && slot.StackSize > 0)
                                {
                                    result.Add(new SourceSlot { Slot = slot, BlockEntity = pair.Value, Available = slot.StackSize });
                                }
                            }
                        }
                    }
                }
            }

            // Nearest containers first, so fetching empties what's at hand before what's across the room.
            return result
                .OrderBy(source => source.BlockEntity.Pos.DistanceSqTo(center.X, center.Y, center.Z))
                .ToList();
        }

        private bool CanUse(IServerPlayer player, ModSystemBlockReinforcement reinforcement, BlockPos pos)
        {
            if (sapi.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.Use) != EnumWorldAccessResponse.Granted)
            {
                return false;
            }

            return reinforcement == null || !reinforcement.IsLockedForInteract(pos, player);
        }

        /// <summary>
        /// Works out which container slots to take from. Player items count first, so only what is
        /// missing is fetched. Returns null when something can't be found at all (nothing is moved).
        /// </summary>
        private static List<(SourceSlot source, int amount)> PlanFetch(RecipeDemand[] demands, List<SourceSlot> playerSlots, List<SourceSlot> containerSlots)
        {
            var playerLeft = playerSlots.ToDictionary(source => source, source => source.Available);
            var containerLeft = containerSlots.ToDictionary(source => source, source => source.Available);
            var plan = new List<(SourceSlot source, int amount)>();

            foreach (RecipeDemand demand in demands)
            {
                int need = demand.Needed;

                foreach (SourceSlot source in playerSlots)
                {
                    if (need <= 0)
                    {
                        break;
                    }

                    int have = playerLeft[source];
                    if (have <= 0 || !demand.Accepts(source.Slot.Itemstack))
                    {
                        continue;
                    }

                    int take = demand.IsTool ? need : Math.Min(have, need);
                    if (!demand.IsTool)
                    {
                        playerLeft[source] = have - take;
                    }

                    need -= take;
                }

                foreach (SourceSlot source in containerSlots)
                {
                    if (need <= 0)
                    {
                        break;
                    }

                    int have = containerLeft[source];
                    if (have <= 0 || !demand.Accepts(source.Slot.Itemstack))
                    {
                        continue;
                    }

                    int take = Math.Min(have, need);
                    containerLeft[source] = have - take;
                    plan.Add((source, take));
                    need -= take;
                }

                if (need > 0)
                {
                    return null;
                }
            }

            return plan;
        }

        private (int moved, bool inventoryFull) ExecutePlan(IServerPlayer player, List<(SourceSlot source, int amount)> plan)
        {
            int moved = 0;
            bool full = false;
            var touched = new HashSet<BlockEntity>();

            foreach ((SourceSlot source, int amount) in plan)
            {
                ItemSlot slot = source.Slot;
                if (slot.Itemstack == null || slot.StackSize <= 0)
                {
                    continue;
                }

                ItemStack taken = slot.TakeOut(Math.Min(amount, slot.StackSize));
                if (taken == null)
                {
                    continue;
                }

                int before = taken.StackSize;
                player.InventoryManager.TryGiveItemstack(taken, true);
                moved += before - taken.StackSize;

                if (taken.StackSize > 0)
                {
                    // Didn't fit: put it back where it came from, or at the player's feet as a last resort.
                    full = true;
                    var leftover = new DummySlot(taken);
                    leftover.TryPutInto(sapi.World, slot, taken.StackSize);
                    if (!leftover.Empty)
                    {
                        sapi.World.SpawnItemEntity(leftover.Itemstack, player.Entity.Pos.XYZ);
                    }
                }

                slot.MarkDirty();
                touched.Add(source.BlockEntity);
            }

            foreach (BlockEntity blockEntity in touched)
            {
                if (blockEntity is BlockEntityGroundStorage groundStorage && groundStorage.Inventory.Empty)
                {
                    // An emptied pile removes itself, like when a player takes the last item by hand.
                    sapi.World.BlockAccessor.SetBlock(0, groundStorage.Pos);
                    sapi.World.BlockAccessor.TriggerNeighbourBlockUpdate(groundStorage.Pos);
                }
                else
                {
                    blockEntity?.MarkDirty(true);
                }
            }

            return (moved, full);
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (capi != null)
            {
                capi = null;
                clientChannel = null;
                serverFetchEnabled = false;
            }

            recipesBySignature = null;
            lastRequestMsByPlayer.Clear();
        }
    }

    public class HandbookFetchServerConfig
    {
        internal const string FileName = "EnhancedHandbookServer.json";

        /// <summary>Let players use the Fetch button on this server.</summary>
        [JsonProperty("fetchEnabled")]
        public bool FetchEnabled { get; set; } = true;

        /// <summary>How far sideways (in blocks) Fetch takes from containers. 0 to 32. It also reaches 3 blocks down and 4 up.</summary>
        [JsonProperty("fetchRadius")]
        public int FetchRadius { get; set; } = 16;

        /// <summary>Minimum time between two Fetch requests of one player, in milliseconds.</summary>
        [JsonProperty("fetchCooldownMs")]
        public int FetchCooldownMs { get; set; } = 750;

        internal void Normalize()
        {
            FetchRadius = Math.Clamp(FetchRadius, 0, 32);
            FetchCooldownMs = Math.Clamp(FetchCooldownMs, 100, 60000);
        }
    }

    public enum FetchResult
    {
        Fetched = 0,
        AlreadyHave = 1,
        Missing = 2,
        InventoryFull = 3,
        Cooldown = 4,
        Disabled = 5,
        UnknownRecipe = 6
    }

    [ProtoContract]
    public class FetchRequestPacket
    {
        [ProtoMember(1)]
        public List<string> RecipeSignatures { get; set; } = new();
    }

    [ProtoContract]
    public class FetchReplyPacket
    {
        [ProtoMember(1)]
        public FetchResult Result { get; set; }

        [ProtoMember(2)]
        public int ItemsMoved { get; set; }
    }

    [ProtoContract]
    public class FetchAvailabilityPacket
    {
        [ProtoMember(1)]
        public bool Enabled { get; set; }
    }
}
