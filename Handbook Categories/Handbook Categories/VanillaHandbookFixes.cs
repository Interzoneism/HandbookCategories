using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Small fixes for vanilla handbook bugs that affect every handbook page.
    ///
    /// Both fixes are adapted from BetterHandbook by garward
    /// (https://github.com/Garward/VintageStoryModding/tree/main/BetterHandbook),
    /// used under the MIT License:
    ///
    ///   Copyright (c) 2026 garward
    ///   Permission is hereby granted, free of charge, to any person obtaining a copy of this
    ///   software and associated documentation files (the "Software"), to deal in the Software
    ///   without restriction, including without limitation the rights to use, copy, modify,
    ///   merge, publish, distribute, sublicense, and/or sell copies of the Software, and to
    ///   permit persons to whom the Software is furnished to do so, subject to the following
    ///   conditions: The above copyright notice and this permission notice shall be included
    ///   in all copies or substantial portions of the Software.
    ///   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.
    ///
    /// When BetterHandbook itself is installed it applies the same fixes, so these are skipped.
    /// </summary>
    internal static class VanillaHandbookFixes
    {
        internal const string BetterHandbookModId = "betterhandbook";

        private static ILogger logger;
        private static readonly HashSet<string> ReportedContainerCodes = new(StringComparer.Ordinal);

        internal static void Apply(Harmony harmony, ICoreClientAPI api)
        {
            if (harmony == null || api == null)
            {
                return;
            }

            logger = api.Logger;

            if (api.ModLoader?.IsModEnabled(BetterHandbookModId) == true)
            {
                logger?.Notification("[Enhanced Handbook] BetterHandbook is installed; leaving the barrel recipe and container drop fixes to it.");
                return;
            }

            TryPatch(
                harmony,
                AccessTools.Method(typeof(CollectibleBehaviorHandbookTextAndExtraInfo), "BuildBarrelRecipesText"),
                postfix: new HarmonyMethod(typeof(VanillaHandbookFixes), nameof(IsolateBarrelRecipeStacksPostfix)));

            TryPatch(
                harmony,
                AccessTools.Method(typeof(BlockGenericTypedContainer), nameof(BlockGenericTypedContainer.GetDropsForHandbook)),
                prefix: new HarmonyMethod(typeof(VanillaHandbookFixes), nameof(GenericTypedContainerDropsPrefix)));
        }

        private static void TryPatch(Harmony harmony, MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            string patchName = (prefix ?? postfix)?.method?.Name ?? "<unknown patch>";
            if (original == null)
            {
                logger?.Warning("[Enhanced Handbook] Skipping optional fix {0}: game method not found.", patchName);
                return;
            }

            try
            {
                harmony.Patch(original, prefix: prefix, postfix: postfix);
            }
            catch (Exception ex)
            {
                logger?.Error("[Enhanced Handbook] Failed to apply optional fix {0}: {1}", patchName, ex);
            }
        }

        /// <summary>
        /// Barrel recipe slideshows in the handbook share ItemStack instances with the real
        /// recipes, and rendering them can mutate those stacks (VintageStory-Issues #9175).
        /// Give each slideshow its own copies so the canonical recipe stays untouched.
        /// </summary>
        public static void IsolateBarrelRecipeStacksPostfix(List<RichTextComponentBase> __result)
        {
            if (__result == null)
            {
                return;
            }

            try
            {
                foreach (RichTextComponentBase component in __result)
                {
                    if (component is not SlideshowItemstackTextComponent slideshow)
                    {
                        continue;
                    }

                    ItemStack[] source = slideshow.Itemstacks;
                    if (source == null)
                    {
                        continue;
                    }

                    ItemStack[] isolated = new ItemStack[source.Length];
                    for (int i = 0; i < source.Length; i++)
                    {
                        isolated[i] = source[i]?.Clone();
                    }

                    slideshow.Itemstacks = isolated;
                }
            }
            catch (Exception ex)
            {
                logger?.Warning("[Enhanced Handbook] Could not isolate barrel recipe stacks: {0}", ex.Message);
            }
        }

        /// <summary>
        /// Generic typed containers (chests, crates, ...) shown in the handbook without a stored
        /// "type" attribute make vanilla log a warning every time the page is built. The result
        /// is an empty drop list either way, so return it directly and report each block once.
        /// </summary>
        public static bool GenericTypedContainerDropsPrefix(ItemStack handbookStack, ref BlockDropItemStack[] __result)
        {
            ITreeAttribute attributes = handbookStack?.Attributes;
            if (attributes?.GetString("type", null) != null)
            {
                return true;
            }

            string code = handbookStack?.Collectible?.Code?.ToString() ?? "<unknown>";
            bool firstReport;
            lock (ReportedContainerCodes)
            {
                firstReport = ReportedContainerCodes.Add(code);
            }

            if (firstReport)
            {
                logger?.VerboseDebug("[Enhanced Handbook] Handbook drop preview skipped for {0}: container entry has no stored type.", code);
            }

            __result = Array.Empty<BlockDropItemStack>();
            return false;
        }
    }
}
