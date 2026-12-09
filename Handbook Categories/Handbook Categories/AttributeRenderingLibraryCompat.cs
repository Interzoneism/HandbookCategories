using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    /// <summary>
    /// Soft compatibility with Attribute Rendering Library (modid "attributerenderinglibrary").
    ///
    /// ARL replaces GuiDialogHandbook.FilterItems with its own prefix (which returns false) so it can hide
    /// attribute variants flagged with "excludeFromHandbookSearch". Enhanced Handbook's FilterItems prefix
    /// therefore runs first (Priority.First) and, whenever it handles the filtering itself, applies the same
    /// exclusion here so ARL-hidden variants stay hidden inside Enhanced Handbook categories.
    ///
    /// ARL items (for example Quivers and Sheaths Fork) can also map a stack to a different handbook page
    /// through the vanilla IHandBookPageCodeProvider interface, which is honoured by <see cref="GetProviderPageCode"/>.
    /// No compile-time reference to ARL is needed: everything is resolved by reflection.
    /// </summary>
    internal static class AttributeRenderingLibraryCompat
    {
        public const string ModId = "attributerenderinglibrary";
        private const string HandbookInterfaceName = "AttributeRenderingLibrary.IHandbookARL";

        private static bool initialized;
        private static Type handbookInterface;
        private static MethodInfo excludeMethod;
        private static readonly Dictionary<CollectibleObject, object> excludersByCollectible = new();

        public static bool IsActive
        {
            get
            {
                EnsureInitialized();
                return excludeMethod != null;
            }
        }

        public static void Reset()
        {
            initialized = false;
            handbookInterface = null;
            excludeMethod = null;
            excludersByCollectible.Clear();
        }

        private static void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }

            ICoreClientAPI capi = HandbookCategoryManager.ClientApi;
            if (capi == null)
            {
                return;
            }

            initialized = true;

            try
            {
                if (!capi.ModLoader.IsModEnabled(ModId))
                {
                    return;
                }

                handbookInterface = AccessTools.TypeByName(HandbookInterfaceName);
                excludeMethod = handbookInterface == null
                    ? null
                    : AccessTools.Method(handbookInterface, "ExcludeFromHandbookSearch", new[] { typeof(ItemStack) });

                if (excludeMethod == null)
                {
                    capi.Logger.Warning("[Enhanced Handbook] Attribute Rendering Library is loaded but {0}.ExcludeFromHandbookSearch was not found; ARL search exclusions will not be applied inside categories.", HandbookInterfaceName);
                }
            }
            catch (Exception ex)
            {
                handbookInterface = null;
                excludeMethod = null;
                capi.Logger.Warning("[Enhanced Handbook] Failed to set up Attribute Rendering Library compatibility: {0}", ex);
            }
        }

        /// <summary>
        /// Mirrors ARL's own FilterItems logic: a stack page whose collectible implements IHandbookARL and
        /// reports ExcludeFromHandbookSearch(stack) == true is not listed.
        /// </summary>
        public static bool IsExcludedFromHandbook(GuiHandbookPage page)
        {
            if (page is not GuiHandbookItemStackPage stackPage || stackPage.Stack?.Collectible == null || !IsActive)
            {
                return false;
            }

            object excluder = GetExcluder(stackPage.Stack.Collectible);
            if (excluder == null)
            {
                return false;
            }

            try
            {
                return excludeMethod.Invoke(excluder, new object[] { stackPage.Stack }) is bool excluded && excluded;
            }
            catch
            {
                return false;
            }
        }

        private static object GetExcluder(CollectibleObject collectible)
        {
            if (excludersByCollectible.TryGetValue(collectible, out object cached))
            {
                return cached;
            }

            object found = null;
            if (handbookInterface.IsInstanceOfType(collectible))
            {
                found = collectible;
            }
            else if (collectible.CollectibleBehaviors != null)
            {
                foreach (CollectibleBehavior behavior in collectible.CollectibleBehaviors)
                {
                    if (behavior != null && handbookInterface.IsInstanceOfType(behavior))
                    {
                        found = behavior;
                        break;
                    }
                }
            }

            excludersByCollectible[collectible] = found;
            return found;
        }

        /// <summary>
        /// Returns the page code a collectible (or one of its behaviours) wants for this stack through the vanilla
        /// IHandBookPageCodeProvider interface, which ARL implements for attribute variants. Null when none applies.
        /// </summary>
        public static string GetProviderPageCode(ItemStack stack)
        {
            ICoreClientAPI capi = HandbookCategoryManager.ClientApi;
            if (stack?.Collectible == null || capi == null)
            {
                return null;
            }

            try
            {
                string code = stack.Collectible.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(capi.World, stack);
                return string.IsNullOrWhiteSpace(code) ? null : code;
            }
            catch
            {
                return null;
            }
        }
    }
}
