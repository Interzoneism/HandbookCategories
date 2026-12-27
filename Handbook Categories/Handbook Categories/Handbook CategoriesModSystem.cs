using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    public class Handbook_CategoriesModSystem : ModSystem
    {
        //Hi Dana! Legend!
        private const string HarmonyId = "handbookcategories.core";

        private Harmony harmony;

        private ICoreClientAPI capi;

        private HandbookSetupDialog setupDialog;

        /// <summary>The running mod system, so handbook patches can open the Enhanced Handbook panel.</summary>
        internal static Handbook_CategoriesModSystem Instance { get; private set; }

        private static readonly char[] QuoteCharacters = { '"', '\'' };

        private readonly struct CommandToken
        {
            internal CommandToken(string value, bool requiresTitleMatch)
            {
                Value = value;
                RequiresTitleMatch = requiresTitleMatch;
            }

            internal string Value { get; }

            internal bool RequiresTitleMatch { get; }
        }

        public override bool ShouldLoad(EnumAppSide side)
        {
            return side == EnumAppSide.Client;
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api ?? throw new ArgumentNullException(nameof(api));
            Instance = this;
            HandbookCategoryManager.Initialize(api);

            capi.ChatCommands
                .Create("categorymod")
                .WithDescription("Adds allowed or forbidden words to a handbook category")
                .IgnoreAdditionalArgs()
                .HandleWith(OnCategoryModCommand);

            capi.ChatCommands
                .Create("categorymoddelete")
                .WithDescription("Deletes a handbook category or clears custom categories")
                .IgnoreAdditionalArgs()
                .HandleWith(OnCategoryModDeleteCommand);

            capi.ChatCommands
                .Create("categorymodsave")
                .WithDescription("Copies a .categorymod command for the specified category to the clipboard")
                .IgnoreAdditionalArgs()
                .HandleWith(OnCategoryModSaveCommand);

            capi.ChatCommands
                .Create("categorymoddefault")
                .WithDescription("Restores the default handbook categories")
                .IgnoreAdditionalArgs()
                .HandleWith(OnCategoryModDefaultCommand);

            capi.ChatCommands
                .Create("setupbook")
                .WithDescription("Opens the Enhanced Handbook panel, where you switch its features on or off")
                .IgnoreAdditionalArgs()
                .HandleWith(OnSetupBookCommand);

            harmony = new Harmony(HarmonyId);

            var baseType = typeof(GuiDialogHandbook);
            SafePatch(AccessTools.Method(baseType, "LoadPages_Async"),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.AfterPagesLoaded)));

            SafePatch(AccessTools.Method(baseType, "initOverviewGui"),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.InitOverviewGuiPostfix)),
                transpiler: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.ShortCloseLabelTranspiler)));

            SafePatch(AccessTools.PropertyGetter(typeof(GuiDialogSurvivalHandbook), nameof(GuiDialogSurvivalHandbook.DialogTitle)),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.DialogTitlePostfix)));

            SafePatch(AccessTools.Method(baseType, "initDetailGui"),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.InitDetailGuiPostfix)));

            // Priority.First: other mods (e.g. Attribute Rendering Library) replace FilterItems with a prefix that
            // returns false. Harmony then skips every later bool prefix, so ours must run before theirs.
            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.FilterItems)),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.FilterItemsPrefix)) { priority = Priority.First });

            // Priority.First: fast reopen (ours or BetterHandbook's) may skip the rest of OnGuiOpened,
            // and edited config files have to be picked up before it decides to reuse the old tabs.
            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.OnGuiOpened)),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnGuiOpenedReloadPrefix)) { priority = Priority.First });

            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.OnGuiClosed)),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnGuiClosedPostfix)));

            SafePatch(AccessTools.Method(baseType, "onLeftClickListElement"),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnLeftClickListElementPrefix)));

            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.OpenDetailPageFor), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OpenDetailPageForPrefix)));

            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.Search), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.SearchPrefix)),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.SearchPostfix)));

            SafePatch(AccessTools.Method(baseType, "OnTabClicked", new[] { typeof(int), typeof(GuiTab) }),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnTabClickedPrefix)));

            SafePatch(AccessTools.Method(baseType, "OnButtonOverview"),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnButtonOverviewPrefix)));

            SafePatch(AccessTools.Method(baseType, "OnButtonBack"),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnButtonBackPrefix)));

            SafePatch(AccessTools.Method(baseType, nameof(GuiDialogHandbook.OnRenderGUI), new[] { typeof(float) }),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnRenderGuiPostfix)),
                transpiler: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnRenderGuiTranspiler)));

            SafePatch(AccessTools.Method(baseType, "OnNewScrollbarvalueDetailPage", new[] { typeof(float) }),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnNewScrollbarvalueDetailPagePrefix)));

            SafePatch(AccessTools.Method(typeof(GuiDialogSurvivalHandbook), "genTabs"),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.GenTabsPostfix)));

            SafePatch(AccessTools.Method(typeof(GuiElementVerticalTabs), nameof(GuiElementVerticalTabs.ComposeTextElements), new[]
            {
                typeof(Cairo.Context),
                typeof(Cairo.ImageSurface)
            }), prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.ComposeVerticalTabsPrefix)));

            SafePatch(AccessTools.Method(typeof(GuiElementFlatList), nameof(GuiElementFlatList.OnMouseUpOnElement)),
                prefix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnMouseUpOnElementPrefix)));

            SafePatch(AccessTools.Method(typeof(GuiElementFlatList), nameof(GuiElementFlatList.OnMouseDownOnElement)),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.OnMouseDownOnElementPostfix)));

            SafePatch(AccessTools.Method(typeof(GuiElementFlatList), nameof(GuiElementFlatList.RenderInteractiveElements)),
                postfix: new HarmonyMethod(typeof(HandbookCategoryPatches), nameof(HandbookCategoryPatches.RenderFlatListPostfix)));

            // "Show everything from this mod" link under a modded item's description.
            SafePatch(AccessTools.Method(typeof(CollectibleBehaviorHandbookTextAndExtraInfo), "addGeneralInfo"),
                postfix: new HarmonyMethod(typeof(HandbookLookup), nameof(HandbookLookup.AddGeneralInfoPostfix)));

            HandbookLookup.Initialize(api);
            VanillaHandbookFixes.Apply(harmony, api);
            HandbookPerformancePatches.Apply(harmony, api);
            BetterHandbookCompat.Apply(api, harmony);

            api.Event.LeaveWorld += OnLeaveWorld;
        }

        private void SafePatch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null, HarmonyMethod transpiler = null)
        {
            string target = original == null ? "<missing method>" : $"{original.DeclaringType?.Name}.{original.Name}";
            HarmonyMethod patch = prefix ?? postfix ?? transpiler;
            string patchName = patch?.method?.Name ?? "<unknown patch>";

            if (original == null)
            {
                capi?.Logger?.Warning("[Enhanced Handbook] Could not find the game method for patch {0}; that feature is disabled. This usually means the game version changed.", patchName);
                return;
            }

            try
            {
                harmony.Patch(original, prefix: prefix, postfix: postfix, transpiler: transpiler);
            }
            catch (Exception ex)
            {
                capi?.Logger?.Error("[Enhanced Handbook] Failed to apply patch {0} to {1}; that feature is disabled: {2}", patchName, target, ex);
            }
        }

        public override void Dispose()
        {
            base.Dispose();

            if (capi != null)
            {
                capi.Event.LeaveWorld -= OnLeaveWorld;
            }

            HandbookCategoryManager.Clear();
            HandbookCraftable.Shutdown();
            HandbookPerformancePatches.Reset();
            HandbookLookup.Reset();
            if (ReferenceEquals(Instance, this))
            {
                Instance = null;
            }

            harmony?.UnpatchAll(HarmonyId);
            BetterHandbookCompat.Reset();
            harmony = null;
            capi = null;
            setupDialog = null;
        }

        private void OnLeaveWorld()
        {
            HandbookCategoryManager.Clear();
            HandbookCraftable.Shutdown();
            HandbookPerformancePatches.ClearCaches();
            HandbookLookup.ClearCaches();
            AttributeRenderingLibraryCompat.Reset();
            setupDialog = null;
        }

        private TextCommandResult OnCategoryModCommand(TextCommandCallingArgs args)
        {
            if (capi == null)
            {
                return TextCommandResult.Error("Client API unavailable");
            }

            string rawInput = args?.RawArgs?.PopAll();
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                return TextCommandResult.Error("Usage: .categorymod [category] [words]");
            }

            List<CommandToken> parsedTokens = TokenizeArguments(rawInput);
            if (parsedTokens.Count == 0)
            {
                return TextCommandResult.Error("Usage: .categorymod [category] [words]");
            }

            string categoryNameInput = parsedTokens[0].Value;
            if (string.IsNullOrWhiteSpace(categoryNameInput))
            {
                return TextCommandResult.Error("You must specify a category name");
            }

            categoryNameInput = categoryNameInput.Trim();

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();

            if (config.Categories == null)
            {
                config.Categories = new List<HandbookCategoryConfigEntry>();
            }

            HandbookCategoryConfigEntry category = config.Categories
                .FirstOrDefault(entry => entry != null && entry.Name != null && entry.Name.Equals(categoryNameInput, StringComparison.OrdinalIgnoreCase));

            // Using a category command means the player wants custom tabs.
            config.EnableCustomCategories = true;

            bool createdCategory = false;
            if (category == null)
            {
                category = new HandbookCategoryConfigEntry
                {
                    Name = categoryNameInput,
                    MatchWords = new List<string>(),
                    MatchTitleWords = new List<string>(),
                    ForbiddenWords = new List<string>(),
                    ForbiddenTitleWords = new List<string>()
                };

                config.Categories.Add(category);
                createdCategory = true;
            }

            category.MatchWords ??= new List<string>();
            category.MatchTitleWords ??= new List<string>();
            category.ForbiddenWords ??= new List<string>();
            category.ForbiddenTitleWords ??= new List<string>();

            List<string> addedMatches = new();
            List<string> addedForbidden = new();
            List<string> removedFromMatches = new();
            List<string> removedFromForbidden = new();
            List<string> skipped = new();

            bool nextIsForbidden = false;
            for (int i = 1; i < parsedTokens.Count; i++)
            {
                CommandToken token = parsedTokens[i];
                string tokenValue = token.Value;
                if (string.IsNullOrWhiteSpace(tokenValue))
                {
                    continue;
                }

                string trimmedToken = tokenValue.Trim();
                if (trimmedToken.Length == 0)
                {
                    continue;
                }

                if (trimmedToken.Equals("-", StringComparison.Ordinal) || trimmedToken.Equals("!", StringComparison.Ordinal))
                {
                    nextIsForbidden = true;
                    continue;
                }

                bool isForbidden = nextIsForbidden;
                nextIsForbidden = false;
                bool requiresTitleMatch = token.RequiresTitleMatch;
                char? inlinePrefix = null;

                if (trimmedToken.StartsWith("-", StringComparison.Ordinal) || trimmedToken.StartsWith("!", StringComparison.Ordinal))
                {
                    isForbidden = true;
                    inlinePrefix = trimmedToken[0];
                    trimmedToken = trimmedToken.Substring(1);
                }

                string word = trimmedToken.Trim();
                if (string.IsNullOrWhiteSpace(word))
                {
                    continue;
                }

                List<string> targetList;
                List<string> conflictingList;
                bool conflictingRequiresTitleMatch;

                if (requiresTitleMatch)
                {
                    targetList = isForbidden ? category.ForbiddenTitleWords : category.MatchTitleWords;
                    conflictingList = isForbidden ? category.MatchTitleWords : category.ForbiddenTitleWords;
                    conflictingRequiresTitleMatch = true;
                }
                else
                {
                    targetList = isForbidden ? category.ForbiddenWords : category.MatchWords;
                    conflictingList = isForbidden ? category.MatchWords : category.ForbiddenWords;
                    conflictingRequiresTitleMatch = false;
                }

                bool removedFromConflicting = RemoveWordCaseInsensitive(conflictingList, word);
                if (removedFromConflicting)
                {
                    string removedWord = FormatWordForMessage(word, conflictingRequiresTitleMatch);
                    if (isForbidden)
                    {
                        if (!removedFromMatches.Any(existing => existing.Equals(removedWord, StringComparison.OrdinalIgnoreCase)))
                        {
                            removedFromMatches.Add(removedWord);
                        }
                    }
                    else
                    {
                        if (!removedFromForbidden.Any(existing => existing.Equals(removedWord, StringComparison.OrdinalIgnoreCase)))
                        {
                            removedFromForbidden.Add(removedWord);
                        }
                    }
                }

                if (targetList.Any(existing => existing != null && existing.Equals(word, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!removedFromConflicting)
                    {
                        string skippedToken = FormatWordForMessage(word, requiresTitleMatch);
                        if (inlinePrefix.HasValue)
                        {
                            skippedToken = inlinePrefix.Value + skippedToken;
                        }

                        skipped.Add(skippedToken);
                    }

                    continue;
                }

                targetList.Add(word);

                string formattedWord = FormatWordForMessage(word, requiresTitleMatch);
                if (isForbidden)
                {
                    addedForbidden.Add(formattedWord);
                }
                else
                {
                    addedMatches.Add(formattedWord);
                }
            }

            bool hasNewWords = addedMatches.Count > 0 || addedForbidden.Count > 0;
            bool hasRemovals = removedFromMatches.Count > 0 || removedFromForbidden.Count > 0;

            if (!hasNewWords)
            {
                List<string> noAdditionParts = new();
                if (removedFromMatches.Count > 0)
                {
                    noAdditionParts.Add($"removed from matches: {string.Join(", ", removedFromMatches)}");
                }

                if (removedFromForbidden.Count > 0)
                {
                    noAdditionParts.Add($"removed from forbidden words: {string.Join(", ", removedFromForbidden)}");
                }

                string removalMessage = noAdditionParts.Count > 0
                    ? $" {string.Join(". ", noAdditionParts)}."
                    : string.Empty;

                if (createdCategory || hasRemovals)
                {
                    capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
                    HandbookCategoryManager.ReloadConfiguration();
                    RebuildHandbookTabs();
                }

                string action = createdCategory ? "created" : "updated";
                string message = createdCategory
                    ? $"Created category \"{category.Name}\" with no automatic matches.{removalMessage}"
                    : $"Category \"{category.Name}\" {action}, but no new words were added.{removalMessage}";

                return TextCommandResult.Success(data: message);
            }

            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            HandbookCategoryManager.ReloadConfiguration();
            RebuildHandbookTabs();

            List<string> parts = new();
            parts.Add(createdCategory ? $"Created category \"{category.Name}\"" : $"Updated category \"{category.Name}\"");

            if (addedMatches.Count > 0)
            {
                parts.Add($"added matches: {string.Join(", ", addedMatches)}");
            }

            if (addedForbidden.Count > 0)
            {
                parts.Add($"added forbidden words: {string.Join(", ", addedForbidden)}");
            }

            if (removedFromMatches.Count > 0)
            {
                parts.Add($"removed from matches: {string.Join(", ", removedFromMatches)}");
            }

            if (removedFromForbidden.Count > 0)
            {
                parts.Add($"removed from forbidden words: {string.Join(", ", removedFromForbidden)}");
            }

            if (skipped.Count > 0)
            {
                parts.Add($"skipped existing: {string.Join(", ", skipped)}");
            }

            parts.Add("Handbook tabs refreshed");

            string summary = string.Join(". ", parts) + ".";
            return TextCommandResult.Success(data: summary);
        }

        private static bool RemoveWordCaseInsensitive(List<string> list, string word)
        {
            if (list == null || string.IsNullOrWhiteSpace(word))
            {
                return false;
            }

            bool removedAny = false;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                string existing = list[i];
                if (HandbookCategoryManager.AreCategoryWordsEquivalent(existing, word))
                {
                    list.RemoveAt(i);
                    removedAny = true;
                }
            }

            return removedAny;
        }

        private TextCommandResult OnCategoryModDeleteCommand(TextCommandCallingArgs args)
        {
            if (capi == null)
            {
                return TextCommandResult.Error("Client API unavailable");
            }

            CmdArgs rawArgs = args?.RawArgs;
            if (rawArgs == null || rawArgs.Length == 0)
            {
                return TextCommandResult.Error("Usage: .categorymoddelete [category]");
            }

            string categoryNameInput = ParseCategoryNameArgument(rawArgs);
            if (string.IsNullOrWhiteSpace(categoryNameInput))
            {
                return TextCommandResult.Error("You must specify a category name");
            }

            categoryNameInput = categoryNameInput.Trim();

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();

            config.Categories ??= new List<HandbookCategoryConfigEntry>();

            if (categoryNameInput.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                HashSet<string> defaultNames = new(HandbookCategoriesConfig.CreateDefaultCategories()
                    .Where(entry => !string.IsNullOrWhiteSpace(entry?.Name))
                    .Select(entry => entry.Name)
                    .Concat(HandbookCategoriesConfig.LegacyDefaultCategoryNames), StringComparer.OrdinalIgnoreCase);

                int removed = config.Categories.RemoveAll(entry => entry != null && !defaultNames.Contains(entry.Name ?? string.Empty));

                if (removed == 0)
                {
                    return TextCommandResult.Error("No custom categories to delete.");
                }

                capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
                HandbookCategoryManager.ReloadConfiguration();
                RebuildHandbookTabs();

                string deletionSummary = $"Deleted {removed} custom categor{(removed == 1 ? "y" : "ies")}. Handbook tabs refreshed.";
                return TextCommandResult.Success(data: deletionSummary);
            }

            HandbookCategoryConfigEntry category = config.Categories
                .FirstOrDefault(entry => entry != null && entry.Name != null && entry.Name.Equals(categoryNameInput, StringComparison.OrdinalIgnoreCase));

            if (category == null)
            {
                return TextCommandResult.Error($"Category \"{categoryNameInput}\" was not found");
            }

            config.Categories.Remove(category);

            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            HandbookCategoryManager.ReloadConfiguration();
            RebuildHandbookTabs();

            string categoryDeletionSummary = $"Deleted category \"{category.Name}\". Handbook tabs refreshed.";
            return TextCommandResult.Success(data: categoryDeletionSummary);
        }

        private TextCommandResult OnCategoryModSaveCommand(TextCommandCallingArgs args)
        {
            if (capi == null)
            {
                return TextCommandResult.Error("Client API unavailable");
            }

            string rawInput = args?.RawArgs?.PopAll();
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                return TextCommandResult.Error("Usage: .categorymodsave [category]");
            }

            List<CommandToken> tokens = TokenizeArguments(rawInput);
            if (tokens.Count == 0)
            {
                return TextCommandResult.Error("Usage: .categorymodsave [category]");
            }

            string categoryNameInput = tokens[0].Value;
            if (string.IsNullOrWhiteSpace(categoryNameInput))
            {
                return TextCommandResult.Error("You must specify a category name");
            }

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();

            config.Categories ??= new List<HandbookCategoryConfigEntry>();

            HandbookCategoryConfigEntry category = config.Categories
                .FirstOrDefault(entry => entry != null && entry.Name != null && entry.Name.Equals(categoryNameInput, StringComparison.OrdinalIgnoreCase));

            if (category == null)
            {
                return TextCommandResult.Error($"Category \"{categoryNameInput}\" was not found");
            }

            string command = BuildCategoryCommand(category);
            bool clipboardCopied = false;

            if (!string.IsNullOrWhiteSpace(command))
            {
                try
                {
                    capi.Forms?.SetClipboardText(command);
                    clipboardCopied = true;
                }
                catch (Exception ex)
                {
                    capi.Logger?.Warning("Handbook Categories: Failed to copy category command to clipboard: {0}", ex.Message);
                }
            }

            List<string> messageParts = new()
            {
                $"Category \"{category.Name}\" command: {command}",
                clipboardCopied ? "Copied to clipboard." : "Unable to copy to clipboard."
            };

            string saveSummary = string.Join(" ", messageParts);
            return TextCommandResult.Success(data: saveSummary);
        }

        private static string ParseCategoryNameArgument(CmdArgs rawArgs)
        {
            if (rawArgs == null)
            {
                return null;
            }

            string rawInput = rawArgs.PopAll();
            if (string.IsNullOrWhiteSpace(rawInput))
            {
                return null;
            }

            rawInput = rawInput.Trim();
            if (rawInput.Length == 0)
            {
                return null;
            }

            char firstChar = rawInput[0];
            if (QuoteCharacters.Contains(firstChar))
            {
                return ParseQuotedArgument(rawInput, firstChar);
            }

            int separatorIndex = rawInput.IndexOf(' ');
            return separatorIndex >= 0 ? rawInput.Substring(0, separatorIndex) : rawInput;
        }

        private static string ParseQuotedArgument(string rawInput, char quoteChar)
        {
            StringBuilder builder = new StringBuilder(rawInput.Length);
            bool escaping = false;

            for (int i = 1; i < rawInput.Length; i++)
            {
                char current = rawInput[i];

                if (escaping)
                {
                    builder.Append(current);
                    escaping = false;
                    continue;
                }

                if (current == '\\')
                {
                    escaping = true;
                    continue;
                }

                if (current == quoteChar)
                {
                    return builder.ToString();
                }

                builder.Append(current);
            }

            return builder.ToString();
        }

        private void EnsureSetupDialog()
        {
            if (capi == null)
            {
                return;
            }

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();

            if (setupDialog == null)
            {
                setupDialog = new HandbookSetupDialog(capi, config, RunDefaultCategoriesCommand, HandbookCategoryPatches.OpenGuide);
                return;
            }

            setupDialog.UpdateFromConfig(config);
        }

        private void RunDefaultCategoriesCommand()
        {
            if (capi == null) return;
            OnCategoryModDefaultCommand(null);
        }

        private TextCommandResult OnCategoryModDefaultCommand(TextCommandCallingArgs args)
        {
            if (capi == null)
            {
                return TextCommandResult.Error("Client API unavailable");
            }

            HandbookCategoriesConfig config = capi.LoadModConfig<HandbookCategoriesConfig>(HandbookCategoriesConfig.ConfigFileName)
                ?? HandbookCategoriesConfig.CreateDefault();

            List<HandbookCategoryConfigEntry> defaultCategories = HandbookCategoryManager.CreateDefaultCategoriesForUserLanguage();

            if (defaultCategories == null || defaultCategories.Count == 0)
            {
                return TextCommandResult.Error("No default categories are available to restore.");
            }

            config.Categories?.Clear();
            config.Categories = defaultCategories;
            config.EnableCustomCategories = true;

            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            HandbookCategoryManager.ReloadConfiguration();
            RebuildHandbookTabs();

            string restoreSummary = $"Restored {defaultCategories.Count} default categor{(defaultCategories.Count == 1 ? "y" : "ies")}. Handbook tabs refreshed.";
            return TextCommandResult.Success(data: restoreSummary);
        }

        private TextCommandResult OnSetupBookCommand(TextCommandCallingArgs args)
        {
            if (capi == null)
            {
                return TextCommandResult.Error("Client API unavailable");
            }

            OpenFeaturePanel();
            return TextCommandResult.Success("Opened the Enhanced Handbook panel");
        }

        /// <summary>Opens the Enhanced Handbook panel, or brings it back to front if it is already open.</summary>
        internal void OpenFeaturePanel()
        {
            if (capi == null)
            {
                return;
            }

            EnsureSetupDialog();

            if (setupDialog == null)
            {
                return;
            }

            if (setupDialog.IsOpened())
            {
                setupDialog.Focus();
                return;
            }

            setupDialog.TryOpen();
        }

        private static List<CommandToken> TokenizeArguments(string input)
        {
            List<CommandToken> tokens = new();

            if (string.IsNullOrWhiteSpace(input))
            {
                return tokens;
            }

            StringBuilder builder = new();
            bool inQuotes = false;
            char quoteChar = '\0';
            bool currentRequiresTitleMatch = false;

            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];

                if (inQuotes)
                {
                    if (ch == '\\' && i + 1 < input.Length)
                    {
                        i++;
                        builder.Append(input[i]);
                        continue;
                    }

                    if (ch == quoteChar)
                    {
                        if (builder.Length == 0)
                        {
                            currentRequiresTitleMatch = false;
                            continue;
                        }

                        inQuotes = false;

                        int endQuoteIndex = i + 1;
                        while (endQuoteIndex < input.Length && input[endQuoteIndex] == quoteChar)
                        {
                            endQuoteIndex++;
                        }

                        if (endQuoteIndex >= input.Length || char.IsWhiteSpace(input[endQuoteIndex]))
                        {
                            i = endQuoteIndex - 1;
                        }

                        continue;
                    }

                    builder.Append(ch);
                }
                else
                {
                    if (IsQuoteCharacter(ch))
                    {
                        if (builder.Length == 0 || (builder.Length == 1 && (builder[0] == '-' || builder[0] == '!')))
                        {
                            inQuotes = true;
                            quoteChar = ch;
                            currentRequiresTitleMatch = false;

                            if (i + 1 < input.Length && input[i + 1] == ch)
                            {
                                currentRequiresTitleMatch = true;
                                i++;
                            }

                            continue;
                        }

                        builder.Append(ch);
                        continue;
                    }

                    if (char.IsWhiteSpace(ch))
                    {
                        AddToken(builder, tokens, ref currentRequiresTitleMatch);
                        continue;
                    }

                    builder.Append(ch);
                }
            }

            AddToken(builder, tokens, ref currentRequiresTitleMatch);

            return tokens;
        }

        private static void AddToken(StringBuilder builder, List<CommandToken> tokens, ref bool requiresTitleMatch)
        {
            if (builder.Length == 0)
            {
                requiresTitleMatch = false;
                return;
            }

            tokens.Add(new CommandToken(builder.ToString(), requiresTitleMatch));
            builder.Clear();
            requiresTitleMatch = false;
        }

        private static bool IsQuoteCharacter(char ch)
        {
            for (int i = 0; i < QuoteCharacters.Length; i++)
            {
                if (QuoteCharacters[i] == ch)
                {
                    return true;
                }
            }

            return false;
        }

        private static string BuildCategoryCommand(HandbookCategoryConfigEntry category)
        {
            List<string> parts = new()
            {
                ".categorymod",
                FormatCommandToken(category?.Name, isForbidden: false)
            };

            if (category?.MatchWords != null)
            {
                foreach (string word in category.MatchWords)
                {
                    string formatted = FormatCommandToken(word, isForbidden: false);
                    if (!string.IsNullOrWhiteSpace(formatted))
                    {
                        parts.Add(formatted);
                    }
                }
            }

            if (category?.MatchTitleWords != null)
            {
                foreach (string word in category.MatchTitleWords)
                {
                    string formatted = FormatCommandToken(word, isForbidden: false, requiresTitleMatch: true);
                    if (!string.IsNullOrWhiteSpace(formatted))
                    {
                        parts.Add(formatted);
                    }
                }
            }

            if (category?.ForbiddenWords != null)
            {
                foreach (string word in category.ForbiddenWords)
                {
                    string formatted = FormatCommandToken(word, isForbidden: true);
                    if (!string.IsNullOrWhiteSpace(formatted))
                    {
                        parts.Add(formatted);
                    }
                }
            }

            if (category?.ForbiddenTitleWords != null)
            {
                foreach (string word in category.ForbiddenTitleWords)
                {
                    string formatted = FormatCommandToken(word, isForbidden: true, requiresTitleMatch: true);
                    if (!string.IsNullOrWhiteSpace(formatted))
                    {
                        parts.Add(formatted);
                    }
                }
            }

            return string.Join(" ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        private static string FormatCommandToken(string value, bool isForbidden, bool requiresTitleMatch = false)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            string trimmed = value.Trim();
            string prefix = isForbidden ? "-" : string.Empty;

            if (requiresTitleMatch)
            {
                string escapedTitle = trimmed.Replace("\\", "\\\\").Replace("\"", "\\\"");
                return prefix + "\"\"" + escapedTitle + "\"\"";
            }

            bool needsQuotes = trimmed.Any(char.IsWhiteSpace);

            if (!needsQuotes)
            {
                return prefix + trimmed;
            }

            bool containsDouble = trimmed.Contains("\"");
            bool containsSingle = trimmed.Contains("'");

            char quoteChar = containsDouble && !containsSingle ? '\'' : '"';

            string escaped = trimmed.Replace("\\", "\\\\");
            if (quoteChar == '\'')
            {
                escaped = escaped.Replace("'", "\\'");
            }
            else
            {
                escaped = escaped.Replace("\"", "\\\"");
            }

            return prefix + quoteChar + escaped + quoteChar;
        }

        private static string FormatWordForMessage(string word, bool requiresTitleMatch)
        {
            if (string.IsNullOrWhiteSpace(word))
            {
                return string.Empty;
            }

            string trimmed = word.Trim();
            return requiresTitleMatch ? $"\"\"{trimmed}\"\"" : trimmed;
        }

        private void RebuildHandbookTabs()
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

                List<GuiDialogSurvivalHandbook> openDialogs = capi.Gui.OpenedGuis
                    .OfType<GuiDialogSurvivalHandbook>()
                    .ToList();

                if (openDialogs.Count == 0)
                {
                    return;
                }

                foreach (GuiDialogSurvivalHandbook dialog in openDialogs)
                {
                    HandbookCategoryPatches.RebuildTabs(dialog);
                }
            }, "handbookcategories-rebuildtabs");
        }
    }

    internal static class GuiComposerLookup
    {
        /// <summary>
        /// Like the game's GetButton, GetToggleButton and so on, but null instead of an
        /// InvalidCastException when another mod put a different kind of element under the key.
        /// </summary>
        internal static T FindElement<T>(this GuiComposer composer, string key) where T : GuiElement
        {
            return composer?.GetElement(key) as T;
        }
    }

    internal static class HandbookCategoryPatches
    {
        private const string SearchHelpButtonKey = "handbookcategories-search-help";
        private const string RecipesOnlyHoverKey = "handbookcategories-recipes-only-hover";
        private const string OriginalSearchHoverKey = "handbookcategories-original-search-hover";
        private const string CreateCategoryHoverKey = "handbookcategories-create-category-hover";

        private const string CustomizeButtonKey = "enhancedhandbook-customize-button";

        private const string CustomizeHoverKey = "enhancedhandbook-customize-hover";
        private const double SearchHelpSpacing = 6.0;

        private const string GuidePageCode = "handbookcategories-guide";
        private const string GuidePageTitleTranslationKey = "enhancedhandbook:guide-title";
        private const string GuidePageTextTranslationKey = "enhancedhandbook:guide-text";

        private const string SharedHandbookDialogName = "handbook-shared";
        private static readonly string[] HandbookDialogNames =
        {
            "handbook-overview",
            "handbook-detail"
        };

        private static Vec2i sharedHandbookDialogPosition;
        private static (int X, int Y)? lastSyncedDialogPosition;
        private static string lastSyncedDialogName;

        private static readonly System.Reflection.FieldInfo AllPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "allHandbookPages");
        private static readonly System.Reflection.FieldInfo ShownPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "shownHandbookPages");
        private static readonly System.Reflection.FieldInfo OverviewGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "overviewGui");
        private static readonly System.Reflection.FieldInfo DetailGuiField = AccessTools.Field(typeof(GuiDialogHandbook), "detailViewGui");
        private static readonly System.Reflection.FieldInfo BrowseHistoryField = AccessTools.Field(typeof(GuiDialogHandbook), "browseHistory");
        private static readonly System.Reflection.FieldInfo CurrentSearchTextField = AccessTools.Field(typeof(GuiDialogHandbook), "currentSearchText");
        private static readonly System.Reflection.FieldInfo LoadingPagesField = AccessTools.Field(typeof(GuiDialogHandbook), "loadingPagesAsync");
        private static readonly System.Reflection.FieldInfo ListHeightField = AccessTools.Field(typeof(GuiDialogHandbook), "listHeight");
        private static readonly System.Reflection.FieldInfo CategoryCodesField = AccessTools.Field(typeof(GuiDialogHandbook), "categoryCodes");
        private static readonly System.Reflection.FieldInfo VerticalTabsField = AccessTools.Field(typeof(GuiElementVerticalTabs), "tabs");
        private static readonly System.Reflection.FieldInfo PageNumberByPageCodeField = AccessTools.Field(typeof(GuiDialogHandbook), "pageNumberByPageCode");

        public static void AfterPagesLoaded(GuiDialogHandbook __instance)
        {
            if (__instance is not GuiDialogSurvivalHandbook || !HandbookCategoryManager.IsReady)
            {
                return;
            }

            if (AllPagesField?.GetValue(__instance) is not List<GuiHandbookPage> pages)
            {
                return;
            }

            ICoreClientAPI capi = HandbookCategoryManager.ClientApi;
            if (capi == null)
            {
                return;
            }

            // LoadPages_Async runs on a thread pool thread in VS 1.22.
            // Dispatch all category work to the main thread to avoid concurrent
            // modification of shared static state, and to refresh the UI if the
            // handbook is already open when loading finishes.
            capi.Event.EnqueueMainThreadTask(() =>
            {
                EnsureGuidePage(__instance, pages);
                HandbookCategoryManager.MarkCategoriesDirty();
                HandbookCategoryManager.RebuildCategories(pages);

                // Always rebuild tabs for the dialog that just loaded pages, even if it is
                // not currently open.  In VS 1.22 LoadPages_Async runs on a background thread,
                // so by the time this task executes the dialog may not be in OpenedGuis yet.
                // Without this the stale overviewGui (built before pages were available) would
                // be shown the first time the player opens the handbook, causing the
                // "Everything (Grouped)" tab to be missing.
                if (__instance is GuiDialogSurvivalHandbook primaryDialog)
                {
                    RebuildTabs(primaryDialog);
                }

                // Also refresh any other open handbook dialogs (e.g. if there are multiple
                // instances open, which can happen when the config is reloaded at runtime).
                if (capi?.Gui?.OpenedGuis != null)
                {
                    foreach (GuiDialogSurvivalHandbook dialog in capi.Gui.OpenedGuis
                        .OfType<GuiDialogSurvivalHandbook>()
                        .Where(d => !ReferenceEquals(d, __instance))
                        .ToList())
                    {
                        RebuildTabs(dialog);
                    }
                }
            }, "handbookcategories-afterpagesloaded");
        }

        /// <summary>Titles the window "Handbook" instead of "Survival Handbook".</summary>
        public static void DialogTitlePostfix(ref string __result)
        {
            __result = HandbookFeatures.Text("handbook-title", "Handbook");
        }

        /// <summary>
        /// Labels the overview's close button "Close", like the one on item pages. Swapping the
        /// language key before the button is built lets it size itself to the shorter text.
        /// </summary>
        public static IEnumerable<CodeInstruction> ShortCloseLabelTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldstr && instruction.operand is string text && text == HandbookCategoryManager.VanillaCloseButtonLangKey)
                {
                    instruction.operand = HandbookCategoryManager.CloseButtonLangKey;
                }

                yield return instruction;
            }
        }

        public static void InitOverviewGuiPostfix(GuiDialogHandbook __instance)
        {
            if (__instance == null)
            {
                return;
            }

            if (OverviewGuiField?.GetValue(__instance) is not GuiComposer overviewGui)
            {
                return;
            }

            // Another mod may have changed, moved or removed the elements these steps build on. A step
            // that can't cope is skipped (and logged once), so the handbook still opens.
            RunOverviewStep(overviewGui, "dialog position", () => EnsureHandbookDialogPosition(overviewGui));
            RunOverviewStep(overviewGui, "Recipes Only button", () => EnsureRecipesOnlyToggle(__instance, overviewGui));
            RunOverviewStep(overviewGui, "Craftable button", () => EnsureCraftableToggle(__instance, overviewGui));
            RunOverviewStep(overviewGui, "title bar layout", () => LayoutTitleBarButtons(__instance, overviewGui));
            RunOverviewStep(overviewGui, "Category button", () =>
            {
                if (HandbookCategoryManager.CustomCategoriesEnabled)
                {
                    EnsureCreateButton(__instance, overviewGui);
                }
                else
                {
                    HandbookCategoryManager.ForgetCreateButton();
                }
            });
            RunOverviewStep(overviewGui, "Customize button", () => EnsureCustomizeButton(overviewGui));
            RunOverviewStep(overviewGui, "drag and drop", () =>
            {
                if (HandbookCategoryManager.DragAndDropEnabled)
                {
                    HandbookPageDragManager.RegisterOverview(__instance, overviewGui);
                }
            });
        }

        private static readonly HashSet<string> failedOverviewSteps = new();

        private static void RunOverviewStep(GuiComposer overviewGui, string name, Action step)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                if (failedOverviewSteps.Add(name))
                {
                    HandbookCategoryManager.ClientApi?.Logger?.Error(
                        "[Enhanced Handbook] Could not set up the handbook's {0}, probably because another mod changes the same part. The handbook works without it: {1}", name, ex);
                }

                try
                {
                    if (!overviewGui.Composed)
                    {
                        overviewGui.ReCompose();
                    }
                }
                catch (Exception)
                {
                    // Already logged above.
                }
            }
        }

        public static void InitDetailGuiPostfix(GuiDialogHandbook __instance)
        {
            if (__instance == null)
            {
                return;
            }

            if (DetailGuiField?.GetValue(__instance) is GuiComposer detailGui)
            {
                EnsureHandbookDialogPosition(detailGui);

                if (HandbookCategoryManager.DragAndDropEnabled)
                {
                    HandbookPageDragManager.RegisterDetail(__instance, detailGui);
                }
            }
        }

        public static void RenderFlatListPostfix(GuiElementFlatList __instance, float deltaTime, ICoreClientAPI ___api)
        {
            if (__instance == null || ___api == null)
            {
                return;
            }

            HandbookCategoryManager.RenderFlatListHighlights(__instance, ___api);
        }

        public static bool OnMouseUpOnElementPrefix(GuiElementFlatList __instance, ICoreClientAPI api, MouseEvent args)
        {
            if (!HandbookCategoryManager.DragAndDropEnabled)
            {
                return true;
            }

            if (args == null)
            {
                return true;
            }

            if (HandbookPageDragManager.TryHandleMouseUpOnList(__instance))
            {
                args.Handled = true;
                return false;
            }

            return true;
        }

        public static void OnMouseDownOnElementPostfix(GuiElementFlatList __instance, MouseEvent args)
        {
            if (!HandbookCategoryManager.DragAndDropEnabled)
            {
                return;
            }

            HandbookPageDragManager.HandleMouseDownOnList(__instance, args);
        }

        public static bool OnLeftClickListElementPrefix(GuiDialogHandbook __instance, int index)
        {
            if (HandbookCategoryManager.ListInteractionsEnabled)
            {
                if (HandbookCategoryManager.IsCreateCategoryPromptOpen())
                {
                    return false;
                }

                if (HandbookPageDragManager.TryHandleShiftCtrlClick(__instance, index))
                {
                    return false;
                }

                if (HandbookPageDragManager.TryHandleCtrlClick(__instance, index))
                {
                    return false;
                }

                if (HandbookPageDragManager.TryHandleShiftClick(__instance, index))
                {
                    return false;
                }

                if (HandbookPageDragManager.TryConsumeGroupPageRelease(__instance))
                {
                    return false;
                }

                if (HandbookCategoryManager.TryHandleGroupPageClick(__instance, index))
                {
                    return false;
                }

                bool allowNavigation = !HandbookPageDragManager.TryConsumeClickSuppression();
                if (allowNavigation)
                {
                    HandbookCategoryManager.RecordBeforeListItemOpen(__instance, index);
                }

                return allowNavigation;
            }

            HandbookCategoryManager.RecordBeforeListItemOpen(__instance, index);
            return true;
        }

        public static void OpenDetailPageForPrefix(GuiDialogHandbook __instance, string pageCode)
        {
            HandbookCategoryManager.RecordBeforeOpenDetailPage(__instance, pageCode);
        }

        public static void SearchPrefix(GuiDialogHandbook __instance, string text)
        {
            HandbookCategoryManager.RecordBeforeSearch(__instance, text);
        }

        public static void SearchPostfix(GuiDialogHandbook __instance)
        {
            HandbookCategoryManager.FinalizeSearchNavigation(__instance);
        }

        public static void OnTabClickedPrefix(GuiDialogHandbook __instance)
        {
            HandbookCategoryManager.ClearNavigationHistory(__instance);
        }

        public static bool OnButtonOverviewPrefix(GuiDialogHandbook __instance, ref bool __result)
        {
            HandbookCategoryManager.HandleOverviewButton(__instance);
            __result = true;
            return false;
        }

        public static bool OnButtonBackPrefix(GuiDialogHandbook __instance, ref bool __result)
        {
            if (HandbookCategoryManager.TryHandleBackNavigation(__instance))
            {
                __result = true;
                return false;
            }

            return true;
        }

        public static IEnumerable<CodeInstruction> OnRenderGuiTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            if (instructions == null)
            {
                yield break;
            }

            LocalBuilder baseEnabledLocal = generator?.DeclareLocal(typeof(bool));
            // Enabled is declared on GuiElementControl (not overridden on GuiElementTextButton),
            // so the IL callvirt operand in GuiDialogHandbook.OnRenderGUI is GuiElementControl::set_Enabled.
            MethodInfo setEnabled = AccessTools.PropertySetter(typeof(GuiElementControl), nameof(GuiElementControl.Enabled));
            MethodInfo shouldEnable = AccessTools.Method(typeof(HandbookCategoryManager), nameof(HandbookCategoryManager.ShouldEnableBackButton));
            bool patched = false;

            foreach (CodeInstruction instruction in instructions)
            {
                if (setEnabled != null && instruction.Calls(setEnabled))
                {
                    if (baseEnabledLocal != null && shouldEnable != null)
                    {
                        patched = true;
                        yield return new CodeInstruction(OpCodes.Stloc, baseEnabledLocal);
                        yield return new CodeInstruction(OpCodes.Ldarg_0);
                        yield return new CodeInstruction(OpCodes.Ldloc, baseEnabledLocal);
                        yield return new CodeInstruction(OpCodes.Call, shouldEnable);
                    }

                    yield return instruction;
                    continue;
                }

                yield return instruction;
            }

            if (!patched)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Warning(
                    "[Enhanced Handbook] OnRenderGuiTranspiler could not locate GuiElementControl.set_Enabled in GuiDialogHandbook.OnRenderGUI; the Back button may appear disabled while navigating groups.");
            }
        }

        public static void OnRenderGuiPostfix(GuiDialogHandbook __instance)
        {
            if (__instance == null)
            {
                return;
            }

            HandbookCategoryManager.UpdateBackButtonState(__instance);

            UpdateSharedHandbookDialogPosition(__instance);
        }

        public static bool OnNewScrollbarvalueDetailPagePrefix(GuiDialogHandbook __instance)
        {
            if (__instance == null)
            {
                return false;
            }

            // If reflection is unavailable (field renamed by a game update), behave as unpatched.
            if (BrowseHistoryField?.GetValue(__instance) is not Stack<BrowseHistoryElement> history)
            {
                return true;
            }

            if (history.Count > 0 && history.Peek()?.Page != null)
            {
                return true;
            }

            // A stale detail composer received a scroll event after the browse history was
            // cleared/popped in the same frame (vanilla "Overview"/back navigation, or the
            // mod's group back navigation). The vanilla handler would crash on
            // Stack.Peek(). Skip it and do nothing else: recomposing here would re-enter
            // GUI composition from inside input dispatch, and OnRenderGUI already switches
            // back to the overview composer on the next frame.
            LogDetailScrollGuardTripped();
            return false;
        }

        private static bool detailScrollGuardLogged;

        private static void LogDetailScrollGuardTripped()
        {
            if (detailScrollGuardLogged)
            {
                return;
            }

            detailScrollGuardLogged = true;
            HandbookCategoryManager.ClientApi?.Logger?.Notification(
                "[Handbook Categories] Suppressed a detail-page scroll event that arrived with an empty browse history (stale detail composer). This is harmless; the UI recovers on the next frame.");
        }

        /// <summary>Loads the config files again if the player edited them while the handbook was closed.</summary>
        public static void OnGuiOpenedReloadPrefix()
        {
            try
            {
                HandbookCategoryManager.ReloadIfConfigFilesEdited();
            }
            catch (Exception ex)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Error("[Enhanced Handbook] Reloading edited config files failed: {0}", ex);
            }

            try
            {
                HandbookCraftable.OnHandbookOpened();
            }
            catch (Exception ex)
            {
                HandbookCategoryManager.ClientApi?.Logger?.Error("[Enhanced Handbook] Craftable filter refresh failed: {0}", ex);
            }
        }

        /// <summary>Re-runs the list filter of every open handbook, keeping its tab, search text and scroll target.</summary>
        internal static void RefilterOpenHandbooks()
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api?.Gui?.OpenedGuis == null)
            {
                return;
            }

            foreach (GuiDialogHandbook dialog in api.Gui.OpenedGuis.OfType<GuiDialogHandbook>().ToList())
            {
                try
                {
                    dialog.FilterItems();
                }
                catch (Exception ex)
                {
                    api.Logger?.Error("[Enhanced Handbook] Re-filtering the handbook failed: {0}", ex);
                }
            }
        }

        public static void OnGuiClosedPostfix(GuiDialogHandbook __instance)
        {
            HandbookCategoryManager.ClearNavigationHistory(__instance);
            UpdateSharedHandbookDialogPosition(__instance);
        }

        private static void UpdateSharedHandbookDialogPosition(GuiDialogHandbook instance)
        {
            if (instance == null)
            {
                return;
            }

            if (OverviewGuiField?.GetValue(instance) is GuiComposer overview && TryUpdateSharedHandbookDialogPosition(overview))
            {
                return;
            }

            if (DetailGuiField?.GetValue(instance) is GuiComposer detail)
            {
                TryUpdateSharedHandbookDialogPosition(detail);
            }
        }

        private static bool TryUpdateSharedHandbookDialogPosition(GuiComposer composer)
        {
            if (composer?.Api?.Gui == null)
            {
                return false;
            }

            Vec2i position = composer.Api.Gui.GetDialogPosition(composer.DialogName);

            if (position == null)
            {
                return false;
            }

            sharedHandbookDialogPosition = position;

            // Runs every frame while the handbook is open; only write the positions when the
            // dialog has actually moved (or a different composer is reporting).
            if (lastSyncedDialogPosition.HasValue
                && lastSyncedDialogPosition.Value.X == position.X
                && lastSyncedDialogPosition.Value.Y == position.Y
                && string.Equals(lastSyncedDialogName, composer.DialogName, StringComparison.Ordinal))
            {
                return true;
            }

            SyncHandbookDialogPosition(composer.Api.Gui, position, composer.DialogName);
            lastSyncedDialogPosition = (position.X, position.Y);
            lastSyncedDialogName = composer.DialogName;

            return true;
        }

        private static void SyncHandbookDialogPosition(IGuiAPI gui, Vec2i position, string sourceDialogName = null)
        {
            if (gui == null || position == null)
            {
                return;
            }

            gui.SetDialogPosition(SharedHandbookDialogName, position);

            foreach (string name in HandbookDialogNames)
            {
                gui.SetDialogPosition(name, position);
            }

            if (!string.IsNullOrEmpty(sourceDialogName)
                && !SharedHandbookDialogName.Equals(sourceDialogName, StringComparison.Ordinal)
                && !HandbookDialogNames.Contains(sourceDialogName))
            {
                gui.SetDialogPosition(sourceDialogName, position);
            }
        }

        private static ElementBounds GetSearchHelpBounds(GuiComposer overviewGui)
        {
            GuiElementTextButton helpButton = overviewGui?.GetButton(SearchHelpButtonKey);
            return helpButton?.Bounds;
        }

        private static ElementBounds ResolveOverviewParentBounds(GuiComposer overviewGui, params ElementBounds[] preferredBounds)
        {
            if (preferredBounds != null)
            {
                foreach (ElementBounds bounds in preferredBounds)
                {
                    if (bounds?.ParentBounds != null)
                    {
                        return bounds.ParentBounds;
                    }
                }
            }

            // Fall back to the composer's root bounds: that is the coordinate space
            // elements added after Compose() are parented to (same as "searchField").
            // Never fall back to Bounds.ParentBounds - that is the window space and
            // would anchor the element to the screen instead of the dialog.
            LogParentBoundsFallbackUsed();
            return overviewGui?.Bounds
                ?? HandbookCategoryManager.ClientApi?.Gui?.WindowBounds;
        }

        private static bool parentBoundsFallbackLogged;

        private static void LogParentBoundsFallbackUsed()
        {
            if (parentBoundsFallbackLogged)
            {
                return;
            }

            parentBoundsFallbackLogged = true;
            HandbookCategoryManager.ClientApi?.Logger?.Warning(
                "[Handbook Categories] Had to resolve a fallback parent for handbook overview element bounds (no sibling with a parent was available). If UI elements appear misplaced, please report this together with the mod list.");
        }

        private static void EnsureOverviewParentBounds(GuiComposer overviewGui, ElementBounds bounds, params ElementBounds[] preferredBounds)
        {
            if (bounds == null || bounds.ParentBounds != null)
            {
                return;
            }

            ElementBounds resolvedParent = ResolveOverviewParentBounds(overviewGui, preferredBounds);
            if (resolvedParent != null)
            {
                bounds.ParentBounds = resolvedParent;
            }
        }

        private static bool EnsureGuidePage(GuiDialogHandbook dialog, List<GuiHandbookPage> pages)
        {
            if (dialog == null || pages == null)
            {
                return false;
            }

            if (pages.Any(page => page != null && page.PageCode == GuidePageCode))
            {
                return false;
            }

            ICoreClientAPI api = HandbookCategoryManager.ClientApi;

            if (api == null)
            {
                return false;
            }

            var guidePage = new GuiHandbookTextPage
            {
                pageCode = GuidePageCode,
                Title = GuidePageTitleTranslationKey,
                Text = GuidePageTextTranslationKey,
                categoryCode = "guide"
            };

            guidePage.Init(api);

            guidePage.PageNumber = pages.Count;
            pages.Add(guidePage);

            if (PageNumberByPageCodeField?.GetValue(dialog) is Dictionary<string, int> lookup)
            {
                lookup[GuidePageCode] = guidePage.PageNumber;
            }

            return true;
        }

        /// <summary>
        /// Opens the "Enhanced Handbook" tips page, opening the handbook first if needed.
        /// </summary>
        internal static void OpenGuide()
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            GuiDialogSurvivalHandbook handbook = api?.Gui?.LoadedGuis?.OfType<GuiDialogSurvivalHandbook>().FirstOrDefault();
            if (handbook == null)
            {
                return;
            }

            if (!handbook.IsOpened())
            {
                handbook.TryOpen();
            }

            OpenGuidePage(handbook);
        }

        private static bool OpenGuidePage(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return false;
            }

            if (AllPagesField?.GetValue(dialog) is List<GuiHandbookPage> pages)
            {
                EnsureGuidePage(dialog, pages);
            }

            return dialog.OpenDetailPageFor(GuidePageCode);
        }

        private static bool filterFailureLogged;

        public static bool FilterItemsPrefix(GuiDialogHandbook __instance)
        {
            try
            {
                return FilterItemsPrefixCore(__instance);
            }
            catch (Exception ex)
            {
                // A failure in our filter must never break the handbook. Fall back to the
                // vanilla filter for this call and log the first failure only.
                // (Approach adapted from BetterHandbook by garward, MIT License.)
                if (!filterFailureLogged)
                {
                    filterFailureLogged = true;
                    HandbookCategoryManager.ClientApi?.Logger?.Error(
                        "[Enhanced Handbook] Category filtering failed; falling back to the vanilla handbook filter. Further failures will not be logged: {0}",
                        ex);
                }

                return true;
            }
        }

        private static bool FilterItemsPrefixCore(GuiDialogHandbook __instance)
        {
            if (ShownPagesField?.GetValue(__instance) is not List<IFlatListItem> shownPages)
            {
                return true;
            }

            var overviewGui = OverviewGuiField?.GetValue(__instance) as GuiComposer;
            var currentSearch = CurrentSearchTextField?.GetValue(__instance) as string;
            var loading = LoadingPagesField != null && (bool)LoadingPagesField.GetValue(__instance);
            double listHeight = ListHeightField != null ? (double)ListHeightField.GetValue(__instance) : 500d;

            HandbookCategoryManager.UpdateSearchUi(overviewGui, currentSearch, __instance);

            bool hasManagedPages = HandbookCategoryManager.TryGetCategoryPages(__instance.currentCatgoryCode, out List<GuiHandbookPage> managedPages);

            // @mod and uses:item work in every search mode. They narrow the pages first; the rest of
            // the text goes to the normal search.
            System.Func<GuiHandbookPage, bool> lookupFilter = HandbookLookup.CreatePageFilter(currentSearch, out string searchWithoutLookup);
            if (lookupFilter != null)
            {
                currentSearch = searchWithoutLookup;
            }

            // The vanilla filter knows nothing about the Craftable filter, so keep it in our hands while that is on.
            if (HandbookCategoryManager.OriginalSearchEnabled && !hasManagedPages && lookupFilter == null && !HandbookCraftable.Active)
            {
                return true;
            }

            IEnumerable<GuiHandbookPage> candidatePages = null;
            List<GuiHandbookPage> filteredPages = null;

            if (hasManagedPages)
            {
                candidatePages = managedPages;
            }
            else if (AllPagesField?.GetValue(__instance) is List<GuiHandbookPage> allPages)
            {
                if (__instance.currentCatgoryCode == null)
                {
                    candidatePages = allPages;
                }
                else
                {
                    string currentCode = __instance.currentCatgoryCode;
                    filteredPages = allPages
                        .Where(page => page != null && page.CategoryCode == currentCode)
                        .ToList();

                    if (filteredPages.Count == 0)
                    {
                        return true;
                    }

                    candidatePages = filteredPages;
                }
            }

            if (candidatePages == null)
            {
                return true;
            }

            if (AttributeRenderingLibraryCompat.IsActive)
            {
                candidatePages = candidatePages.Where(page => !AttributeRenderingLibraryCompat.IsExcludedFromHandbook(page)).ToList();
            }

            if (lookupFilter != null)
            {
                candidatePages = candidatePages.Where(lookupFilter).ToList();
            }

            HandbookCategoryManager.ApplyCategoryFilter(__instance.currentCatgoryCode, candidatePages, shownPages, overviewGui, currentSearch, loading, listHeight, lookupFilter != null);

            HandbookCategoryManager.SynchronizeActiveGroupWithCurrentCategory(__instance);
            HandbookCategoryManager.UpdateBackButtonState(__instance);

            return false;
        }

        private static bool EnsureButtonTooltip(GuiComposer overviewGui, string hoverKey, string tooltipText, ElementBounds targetBounds)
        {
            if (overviewGui == null || targetBounds == null || string.IsNullOrWhiteSpace(tooltipText))
            {
                return false;
            }

            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api == null)
            {
                return false;
            }

            EnsureOverviewParentBounds(overviewGui, targetBounds);
            ElementBounds hoverBounds = targetBounds.FlatCopy();
            EnsureOverviewParentBounds(overviewGui, hoverBounds, targetBounds);
            GuiElementHoverText hoverText = overviewGui.FindElement<GuiElementHoverText>(hoverKey);

            if (hoverText == null)
            {
                hoverText = new GuiElementHoverText(api, tooltipText, CairoFont.WhiteSmallText(), 480, hoverBounds);
                hoverText.SetAutoWidth(true);
                overviewGui.AddInteractiveElement(hoverText, hoverKey);
                return true;
            }

            hoverText.Bounds = hoverBounds;
            hoverText.SetNewText(tooltipText);
            return false;
        }

        private static void EnsureRecipesOnlyToggle(GuiDialogHandbook dialog, GuiComposer overviewGui)
        {
            if (overviewGui == null)
            {
                return;
            }

            ICoreClientAPI api = HandbookCategoryManager.ClientApi;

            if (api == null)
            {
                return;
            }

            const double fallbackSpacing = 18.0;
            const double fallbackMinWidth = 160.0;
            const double pauseButtonSpacing = 10.0;
            const double toggleSpacing = 10.0;
            const double pauseButtonDefaultWidth = 100.0;
            const double pauseButtonDefaultHeight = 22.0;
            const double pauseButtonDefaultX = 360.0;
            const double pauseButtonDefaultY = 5.0;

            GuiElementToggleButton pauseButton = overviewGui.FindElement<GuiElementToggleButton>("pausegame");
            GuiElementTextInput searchInput = overviewGui.FindElement<GuiElementTextInput>("searchField");

            ElementBounds searchHelpBounds = GetSearchHelpBounds(overviewGui);

            bool shouldShowOriginalToggle = HandbookCategoryManager.ShouldShowOriginalSearchToggle;
            ElementBounds originalSearchBounds = null;
            ElementBounds recipesOnlyBounds = null;

            GuiElementToggleButton originalSearchToggle = overviewGui.FindElement<GuiElementToggleButton>(HandbookCategoryManager.OriginalSearchToggleKey);
            GuiElementToggleButton recipesToggle = overviewGui.FindElement<GuiElementToggleButton>(HandbookCategoryManager.RecipesOnlyToggleKey);

            if (pauseButton?.Bounds != null)
            {
                double width = pauseButton.Bounds.fixedWidth;
                double height = pauseButton.Bounds.fixedHeight;

                recipesOnlyBounds = pauseButton.Bounds.CopyOffsetedSibling(-(width + pauseButtonSpacing), 0.0);
                recipesOnlyBounds.fixedWidth = width;
                recipesOnlyBounds.fixedHeight = height;

                if (shouldShowOriginalToggle)
                {
                    originalSearchBounds = recipesOnlyBounds.CopyOffsetedSibling(-(width + toggleSpacing), 0.0);
                    originalSearchBounds.fixedWidth = width;
                    originalSearchBounds.fixedHeight = height;
                }
            }

            if (recipesOnlyBounds == null)
            {
                double width = originalSearchToggle?.Bounds?.fixedWidth ?? recipesToggle?.Bounds?.fixedWidth ?? pauseButtonDefaultWidth;
                if (width <= 0.0)
                {
                    width = pauseButtonDefaultWidth;
                }

                double height = originalSearchToggle?.Bounds?.fixedHeight ?? recipesToggle?.Bounds?.fixedHeight ?? pauseButtonDefaultHeight;
                if (height <= 0.0)
                {
                    height = searchInput?.Bounds?.fixedHeight ?? pauseButtonDefaultHeight;
                }

                ElementBounds baseBounds = ElementBounds.Fixed(pauseButtonDefaultX, pauseButtonDefaultY, width, height);
                recipesOnlyBounds = baseBounds;

                if (shouldShowOriginalToggle)
                {
                    originalSearchBounds = baseBounds.CopyOffsetedSibling(-(width + toggleSpacing), 0.0);
                    originalSearchBounds.fixedWidth = width;
                    originalSearchBounds.fixedHeight = height;
                }
            }

            if (recipesOnlyBounds == null && searchInput?.Bounds != null)
            {
                double height = searchInput.Bounds.fixedHeight;
                double width = recipesToggle?.Bounds?.fixedWidth ?? fallbackMinWidth;
                if (width <= 0.0)
                {
                    width = fallbackMinWidth;
                }

                double helpOffset = searchHelpBounds != null
                    ? searchHelpBounds.fixedWidth + SearchHelpSpacing
                    : 0.0;

                ElementBounds baseBounds = searchInput.Bounds.CopyOffsetedSibling(searchInput.Bounds.fixedWidth + fallbackSpacing + helpOffset, 0.0);
                baseBounds.fixedWidth = width;
                baseBounds.fixedHeight = height;

                if (shouldShowOriginalToggle)
                {
                    originalSearchBounds = baseBounds;
                    recipesOnlyBounds = originalSearchBounds.CopyOffsetedSibling(width + toggleSpacing, 0.0);
                    recipesOnlyBounds.fixedWidth = width;
                    recipesOnlyBounds.fixedHeight = height;
                }
                else
                {
                    recipesOnlyBounds = baseBounds;
                }
            }

            if (recipesOnlyBounds == null)
            {
                return;
            }

            // The Recipes Only button is an opt-in feature. Without it, the optional "Orig. Search"
            // quick toggle takes its place next to the pause button.
            bool shouldShowRecipesToggle = HandbookCategoryManager.ShowRecipesOnlyButton;
            if (!shouldShowRecipesToggle)
            {
                if (!shouldShowOriginalToggle)
                {
                    return;
                }

                originalSearchBounds = recipesOnlyBounds;
            }

            EnsureOverviewParentBounds(overviewGui, recipesOnlyBounds, pauseButton?.Bounds, searchInput?.Bounds, recipesToggle?.Bounds, originalSearchToggle?.Bounds);
            EnsureOverviewParentBounds(overviewGui, originalSearchBounds, pauseButton?.Bounds, searchInput?.Bounds, recipesOnlyBounds, originalSearchToggle?.Bounds);

            if (shouldShowOriginalToggle && originalSearchBounds == null)
            {
                shouldShowOriginalToggle = false;
            }

            CairoFont font = pauseButton?.Font ?? recipesToggle?.Font ?? CairoFont.WhiteDetailText();

            bool recompose = false;

            if (shouldShowOriginalToggle)
            {
                bool desiredOriginalState = HandbookCategoryManager.OriginalSearchEnabled;
                string originalSearchText = HandbookCategoryManager.GetOriginalSearchToggleText();

                if (originalSearchToggle == null)
                {
                    originalSearchToggle = new LeftReleaseToggleButton(api, string.Empty, originalSearchText, font, on => OnOriginalSearchToggled(dialog, on), originalSearchBounds, toggleable: true);
                    originalSearchToggle.SetValue(desiredOriginalState);
                    EnsureOverviewParentBounds(overviewGui, originalSearchToggle.Bounds, originalSearchBounds, recipesOnlyBounds, pauseButton?.Bounds, searchInput?.Bounds);
                    originalSearchToggle.Bounds.CalcWorldBounds();
                    overviewGui.AddInteractiveElement(originalSearchToggle, HandbookCategoryManager.OriginalSearchToggleKey);
                    recompose = true;
                }
                else
                {
                    if (originalSearchBounds != null)
                    {
                        originalSearchToggle.Bounds = originalSearchBounds;
                        EnsureOverviewParentBounds(overviewGui, originalSearchToggle.Bounds, originalSearchBounds, recipesOnlyBounds, pauseButton?.Bounds, searchInput?.Bounds);
                        originalSearchToggle.Bounds.CalcWorldBounds();
                    }

                    if (originalSearchToggle.On != desiredOriginalState)
                    {
                        originalSearchToggle.SetValue(desiredOriginalState);
                    }
                    if (!string.Equals(originalSearchToggle.Text, originalSearchText, StringComparison.Ordinal))
                    {
                        originalSearchToggle.Text = originalSearchText;
                        recompose = true;
                    }
                    originalSearchToggle.Enabled = true;
                }
            }
            else if (originalSearchToggle != null)
            {
                if (originalSearchToggle.On)
                {
                    originalSearchToggle.SetValue(false);
                }

                if (!string.IsNullOrEmpty(originalSearchToggle.Text))
                {
                    originalSearchToggle.Text = string.Empty;
                    recompose = true;
                }

                originalSearchToggle.Enabled = false;
                originalSearchToggle.Bounds.fixedWidth = 0.0;
                originalSearchToggle.Bounds.fixedHeight = 0.0;
                EnsureOverviewParentBounds(overviewGui, originalSearchToggle.Bounds, pauseButton?.Bounds, searchInput?.Bounds, recipesOnlyBounds);
                originalSearchToggle.Bounds.CalcWorldBounds();
            }

            bool desiredRecipesState = HandbookCategoryManager.RecipesOnlyEnabled;
            string recipesOnlyText = HandbookCategoryManager.GetRecipesOnlyToggleText();

            if (!shouldShowRecipesToggle)
            {
                // Not shown: skip creating it.
            }
            else if (recipesToggle == null)
            {
                recipesToggle = new LeftReleaseToggleButton(api, string.Empty, recipesOnlyText, font, on => OnRecipesOnlyToggled(dialog, on), recipesOnlyBounds, toggleable: true);
                recipesToggle.SetValue(desiredRecipesState);
                EnsureOverviewParentBounds(overviewGui, recipesToggle.Bounds, recipesOnlyBounds, pauseButton?.Bounds, searchInput?.Bounds);
                recipesToggle.Bounds.CalcWorldBounds();
                overviewGui.AddInteractiveElement(recipesToggle, HandbookCategoryManager.RecipesOnlyToggleKey);
                recompose = true;
            }
            else
            {
                if (recipesOnlyBounds != null)
                {
                    recipesToggle.Bounds = recipesOnlyBounds;
                    EnsureOverviewParentBounds(overviewGui, recipesToggle.Bounds, recipesOnlyBounds, pauseButton?.Bounds, searchInput?.Bounds);
                    recipesToggle.Bounds.CalcWorldBounds();
                }

                if (recipesToggle.On != desiredRecipesState)
                {
                    recipesToggle.SetValue(desiredRecipesState);
                }
                if (!string.Equals(recipesToggle.Text, recipesOnlyText, StringComparison.Ordinal))
                {
                    recipesToggle.Text = recipesOnlyText;
                    recompose = true;
                }
            }

            if (shouldShowRecipesToggle)
            {
                recompose |= EnsureButtonTooltip(
                    overviewGui,
                    RecipesOnlyHoverKey,
                    HandbookCategoryManager.GetRecipesOnlyTooltipText(),
                    recipesToggle?.Bounds ?? recipesOnlyBounds);
            }

            if (shouldShowOriginalToggle || originalSearchToggle != null)
            {
                ElementBounds originalSearchHoverBounds = originalSearchToggle?.Bounds ?? originalSearchBounds;
                recompose |= EnsureButtonTooltip(
                    overviewGui,
                    OriginalSearchHoverKey,
                    HandbookCategoryManager.GetOriginalSearchTooltipText(),
                    originalSearchHoverBounds);
            }

            if (recompose)
            {
                overviewGui.ReCompose();
                EnsureHandbookDialogPosition(overviewGui);
            }
        }

        /// <summary>
        /// The one permanent addition to the vanilla handbook: a small "Customize" button next to Back
        /// that opens the Enhanced Handbook panel. While the panel lists optional features the player
        /// hasn't looked at yet, the label is gold with a dot, which is the mod's only nudge.
        /// </summary>
        private static void EnsureCustomizeButton(GuiComposer overviewGui)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (overviewGui == null || api == null || overviewGui.FindElement<GuiElementTextButton>(CustomizeButtonKey) != null)
            {
                return;
            }

            GuiElementTextButton backButton = overviewGui.FindElement<GuiElementTextButton>("backButton");
            if (backButton?.Bounds == null)
            {
                return;
            }

            bool hasNew = HandbookCategoryManager.HasUnseenFeatures;
            string text = HandbookFeatures.Text("button-customize", "Customize");
            if (hasNew)
            {
                text += " \u2022";
            }

            CairoFont baseFont = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
            if (hasNew)
            {
                baseFont.Color = (double[])GuiStyle.WarningTextColor.Clone();
            }

            CairoFont hoverFont = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
            hoverFont.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();

            ElementBounds backBounds = backButton.Bounds;
            ElementBounds bounds = backBounds.CopyOffsetedSibling(backBounds.fixedWidth + 2 * backBounds.fixedPaddingX + 10.0, 0.0);
            bounds.fixedWidth = 0.0;
            bounds.fixedHeight = 0.0;
            EnsureOverviewParentBounds(overviewGui, bounds, backBounds);

            GuiElementTextButton button = new(api, text, baseFont, hoverFont, OnCustomizeClicked, bounds, EnumButtonStyle.Normal);
            button.SetOrientation(baseFont.Orientation);
            overviewGui.AddInteractiveElement(button, CustomizeButtonKey);

            // Compose once so the button sizes itself to its text, then cover it with the tooltip.
            overviewGui.ReCompose();

            string tooltip = hasNew
                ? HandbookFeatures.Text("tooltip-customize-new", "Enhanced Handbook has optional features you haven't seen yet.")
                : HandbookFeatures.Text("tooltip-customize", "Switch Enhanced Handbook features on or off.");
            if (EnsureButtonTooltip(overviewGui, CustomizeHoverKey, tooltip, button.Bounds))
            {
                overviewGui.ReCompose();
            }

            EnsureHandbookDialogPosition(overviewGui);
        }

        /// <summary>
        /// The "Craftable" filter button, styled like the other title bar buttons.
        /// <see cref="LayoutTitleBarButtons"/> gives it its place and width.
        /// </summary>
        private static void EnsureCraftableToggle(GuiDialogHandbook dialog, GuiComposer overviewGui)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (overviewGui == null || api == null || !HandbookCraftable.FeatureEnabled)
            {
                return;
            }

            GuiElementToggleButton existing = overviewGui.FindElement<GuiElementToggleButton>(HandbookCraftable.ToggleKey);
            if (existing != null)
            {
                if (existing.On != HandbookCraftable.Active)
                {
                    existing.SetValue(HandbookCraftable.Active);
                }

                return;
            }

            GuiElementToggleButton neighbour = overviewGui.FindElement<GuiElementToggleButton>("pausegame")
                ?? overviewGui.FindElement<GuiElementToggleButton>(HandbookCategoryManager.RecipesOnlyToggleKey)
                ?? overviewGui.FindElement<GuiElementToggleButton>(HandbookCategoryManager.OriginalSearchToggleKey);

            CairoFont font = neighbour?.Font ?? CairoFont.WhiteDetailText();
            string text = HandbookFeatures.Text("toggle-craftable", "Craftable");

            // In multiplayer there may be no other button to line up with; use the pause button's usual place.
            ElementBounds bounds = neighbour?.Bounds?.CopyOffsetedSibling() ?? ElementBounds.Fixed(360.0, 5.0, 100.0, 22.0);
            EnsureOverviewParentBounds(overviewGui, bounds, neighbour?.Bounds, overviewGui.FindElement<GuiElementTextInput>("searchField")?.Bounds);

            var toggle = new LeftReleaseToggleButton(api, string.Empty, text, font, on => OnCraftableToggled(dialog, on), bounds, toggleable: true);
            toggle.SetValue(HandbookCraftable.Active);
            overviewGui.AddInteractiveElement(toggle, HandbookCraftable.ToggleKey);

            EnsureButtonTooltip(
                overviewGui,
                HandbookCraftable.HoverKey,
                HandbookFeatures.Text("tooltip-craftable", "Only show what you can craft right now from your inventory and nearby containers."),
                bounds);
        }

        /// <summary>
        /// Lines up the title bar buttons: Craftable, Orig. Search, Recipes Only, Pause game. Each is
        /// as wide as its text plus the same padding, and the row ends where the pause button ends.
        /// </summary>
        private static void LayoutTitleBarButtons(GuiDialogHandbook dialog, GuiComposer overviewGui)
        {
            const double textPadding = 8.0;
            const double titleSpacing = 10.0;
            // Free space between the pause button and the title bar's menu icon.
            const double maxRightShift = 30.0;

            var buttons = new List<(GuiElementToggleButton Button, string HoverKey)>();
            foreach ((string key, string hoverKey) in new[]
            {
                (HandbookCraftable.ToggleKey, HandbookCraftable.HoverKey),
                (HandbookCategoryManager.OriginalSearchToggleKey, OriginalSearchHoverKey),
                (HandbookCategoryManager.RecipesOnlyToggleKey, RecipesOnlyHoverKey),
                ("pausegame", null)
            })
            {
                GuiElementToggleButton button = overviewGui.FindElement<GuiElementToggleButton>(key);
                if (button?.Bounds != null && !string.IsNullOrEmpty(button.Text))
                {
                    buttons.Add((button, hoverKey));
                }
            }

            if (buttons.Count == 0)
            {
                return;
            }

            ElementBounds last = buttons[^1].Button.Bounds;
            last.CalcWorldBounds();
            double scale = RuntimeEnv.GUIScale > 0 ? RuntimeEnv.GUIScale : 1.0;
            double titleEnd = GuiStyle.ElementToDialogPadding + MeasureTextWidth(CairoFont.WhiteSmallText(), dialog.DialogTitle);

            double[] widths = buttons.Select(entry => MeasureTextWidth(entry.Button.Font, entry.Button.Text) + 2 * textPadding).ToArray();
            // Measured from the dialog's left edge.
            double dialogX = overviewGui.Bounds.absX;
            double[] positions = GetButtonRowPositions(
                widths,
                rightEdge: (last.absX - dialogX + last.OuterWidth) / scale,
                spacing: 10.0,
                minLeft: titleEnd + titleSpacing,
                maxRightShift);

            for (int i = 0; i < buttons.Count; i++)
            {
                ElementBounds bounds = buttons[i].Button.Bounds;
                bounds.fixedWidth = widths[i];
                bounds.CalcWorldBounds();
                // Move by the difference, which works whatever parent or alignment the button has.
                bounds.fixedX += positions[i] - (bounds.absX - dialogX) / scale;
                bounds.CalcWorldBounds();

                GuiElementHoverText hover = buttons[i].HoverKey == null ? null : overviewGui.FindElement<GuiElementHoverText>(buttons[i].HoverKey);
                if (hover?.Bounds != null)
                {
                    hover.Bounds.fixedX = bounds.fixedX;
                    hover.Bounds.fixedWidth = widths[i];
                    hover.Bounds.CalcWorldBounds();
                }
            }

            overviewGui.ReCompose();
            EnsureHandbookDialogPosition(overviewGui);
        }

        /// <summary>
        /// Left positions for a row of buttons ending at <paramref name="rightEdge"/>. A row that would
        /// start before <paramref name="minLeft"/> moves right, by at most <paramref name="maxRightShift"/>.
        /// </summary>
        internal static double[] GetButtonRowPositions(double[] widths, double rightEdge, double spacing, double minLeft, double maxRightShift)
        {
            double left = rightEdge - widths.Sum() - spacing * (widths.Length - 1);
            left += Math.Clamp(minLeft - left, 0.0, maxRightShift);

            var positions = new double[widths.Length];
            for (int i = 0; i < widths.Length; i++)
            {
                positions[i] = left;
                left += widths[i] + spacing;
            }

            return positions;
        }

        private static void OnCraftableToggled(GuiDialogHandbook dialog, bool enabled)
        {
            if (!HandbookCraftable.TrySetFilter(enabled))
            {
                return;
            }

            HandbookCategoryManager.ClientApi?.Gui?.PlaySound("menubutton_press");

            // Off: show everything again at once. On: the last result shows (empty the first time)
            // until the new check finishes a few milliseconds later and RefilterOpenHandbooks updates it.
            if (dialog != null)
            {
                dialog.FilterItems();
            }
        }

        private static bool OnCustomizeClicked()
        {
            Handbook_CategoriesModSystem.Instance?.OpenFeaturePanel();
            return true;
        }

        private static void EnsureCreateButton(GuiDialogHandbook dialog, GuiComposer overviewGui)
        {
            if (overviewGui == null)
            {
                return;
            }

            GuiElementTextButton existingButton = overviewGui.FindElement<GuiElementTextButton>(HandbookCategoryManager.CreateCategoryButtonKey);
            if (existingButton != null)
            {
                EnsureOverviewParentBounds(overviewGui, existingButton.Bounds);
                existingButton.Bounds?.CalcWorldBounds();
                HandbookCategoryManager.RegisterCreateButton(overviewGui, existingButton, dialog);
                if (EnsureCreateButtonTooltip(overviewGui))
                {
                    overviewGui.ReCompose();
                    EnsureHandbookDialogPosition(overviewGui);
                }

                return;
            }

            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api == null)
            {
                return;
            }

            CairoFont baseFont = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
            CairoFont hoverFont = CairoFont.SmallButtonText(EnumButtonStyle.Normal);
            hoverFont.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();
            string buttonText = HandbookCategoryManager.GetCategoryButtonText();

            ElementBounds buttonBounds = BuildCreateButtonBounds(overviewGui);
            if (buttonBounds == null)
            {
                return;
            }

            EnsureOverviewParentBounds(overviewGui, buttonBounds);

            GuiElementTextButton button = new(api, buttonText, baseFont, hoverFont, () => OnCreateButtonClicked(dialog), buttonBounds, EnumButtonStyle.Normal);
            button.SetOrientation(baseFont.Orientation);
            button.Bounds.CalcWorldBounds();

            overviewGui.AddInteractiveElement(button, HandbookCategoryManager.CreateCategoryButtonKey);
            HandbookCategoryManager.RegisterCreateButton(overviewGui, button, dialog);

            // Compose once so the button sizes itself to its text, then cover it with the tooltip.
            overviewGui.ReCompose();
            if (EnsureCreateButtonTooltip(overviewGui))
            {
                overviewGui.ReCompose();
            }

            EnsureHandbookDialogPosition(overviewGui);
        }

        private static bool EnsureCreateButtonTooltip(GuiComposer overviewGui)
        {
            GuiElementTextButton createButton = overviewGui.FindElement<GuiElementTextButton>(HandbookCategoryManager.CreateCategoryButtonKey);
            if (createButton?.Bounds == null)
            {
                return false;
            }

            return EnsureButtonTooltip(
                overviewGui,
                CreateCategoryHoverKey,
                HandbookCategoryManager.GetCreateCategoryTooltipText(),
                createButton.Bounds);
        }

        /// <summary>
        /// Width of a text in unscaled GUI units.
        /// </summary>
        private static double MeasureTextWidth(CairoFont font, string text)
        {
            const double fallbackWidth = 60.0;
            try
            {
                double scale = RuntimeEnv.GUIScale > 0 ? RuntimeEnv.GUIScale : 1.0;
                double width = font.GetTextExtents(text ?? string.Empty).Width / scale;
                return width > 0 ? width : fallbackWidth;
            }
            catch (Exception)
            {
                return fallbackWidth;
            }
        }

        /// <summary>
        /// Starting bounds for the Category button. The width stays 0 because the button grows to fit its
        /// text, which gives it the same padding as the buttons beside it.
        /// </summary>
        private static ElementBounds BuildCreateButtonBounds(GuiComposer overviewGui)
        {
            const double closeButtonSpacing = 10.0;
            const double defaultSpacing = 160.0;

            if (overviewGui?.LastAddedElement is GuiElementTextButton closeButton && closeButton.Bounds != null && closeButton.Bounds.Alignment == EnumDialogArea.RightFixed)
            {
                ElementBounds bounds = closeButton.Bounds.CopyOffsetedSibling(-closeButtonSpacing, 0.0);
                bounds.fixedWidth = 0.0;
                bounds.fixedHeight = closeButton.Bounds.fixedHeight;
                return bounds;
            }

            GuiElementTextButton backButton = overviewGui.FindElement<GuiElementTextButton>("backButton");
            if (backButton != null)
            {
                ElementBounds bounds = backButton.Bounds.CopyOffsetedSibling(backButton.Bounds.fixedWidth + defaultSpacing, 0.0);
                bounds.fixedWidth = 0.0;
                bounds.fixedHeight = backButton.Bounds.fixedHeight;
                return bounds;
            }

            GuiElementToggleButton recipesToggle = overviewGui.FindElement<GuiElementToggleButton>(HandbookCategoryManager.RecipesOnlyToggleKey);
            if (recipesToggle != null && recipesToggle.Bounds != null)
            {
                ElementBounds bounds = recipesToggle.Bounds.CopyOffsetedSibling(recipesToggle.Bounds.fixedWidth + defaultSpacing, 0.0);
                bounds.fixedWidth = 0.0;
                bounds.fixedHeight = recipesToggle.Bounds.fixedHeight;
                return bounds;
            }

            GuiElementTextInput searchInput = overviewGui.FindElement<GuiElementTextInput>("searchField");
            if (searchInput != null)
            {
                ElementBounds bounds = searchInput.Bounds.CopyOffsetedSibling(searchInput.Bounds.fixedWidth + defaultSpacing, 0.0);
                bounds.fixedWidth = 0.0;
                bounds.fixedHeight = searchInput.Bounds.fixedHeight;
                return bounds;
            }

            return null;
        }

        private static bool OnCreateButtonClicked(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return false;
            }

            ShowCategoryMenu(dialog);
            return true;
        }

        /// <summary>
        /// Opens the Category menu: create a new tab, or modify or delete the open one.
        /// </summary>
        private static void ShowCategoryMenu(GuiDialogHandbook dialog)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api?.Gui == null || dialog == null)
            {
                return;
            }

            bool canEdit = HandbookCategoryManager.CanModifyCurrentCategory(dialog);
            string tabName = canEdit ? HandbookCategoryManager.GetTabDisplayName(dialog.currentCatgoryCode) : null;

            CategoryMenuDialog menu = new(
                api,
                tabName,
                canEdit,
                onCreate: () => OnCategoryMenuCreate(dialog),
                onModify: () => ShowRenameCategoryPrompt(dialog),
                onDelete: () => ConfirmDeleteCurrentCategory(dialog));

            HandbookCategoryManager.SetCreateCategoryPromptOpen(true);
            // The menu closes itself before it opens a follow-up prompt, and that prompt sets
            // the flag again, so clearing it here is safe.
            menu.OnClosed += () => HandbookCategoryManager.SetCreateCategoryPromptOpen(false);

            if (!menu.TryOpen())
            {
                HandbookCategoryManager.SetCreateCategoryPromptOpen(false);
            }
        }

        private static void OnCategoryMenuCreate(GuiDialogHandbook dialog)
        {
            string searchText = CurrentSearchTextField?.GetValue(dialog) as string;
            if (string.IsNullOrWhiteSpace(searchText) && OverviewGuiField?.GetValue(dialog) is GuiComposer overview)
            {
                searchText = overview.GetTextInput("searchField")?.GetText();
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                ShowCreateCategoryPrompt(dialog);
                return;
            }

            if (searchText.IndexOf('#') < 0)
            {
                List<string> currentPageCodes = HandbookCategoryManager.CaptureCurrentPageCodes(dialog);
                ShowCreateCategoryPrompt(dialog, searchText, currentPageCodes);
                return;
            }

            // "#name words" in the search box still creates or updates a tab directly.
            if (!HandbookCategoryManager.TryExecuteCategoryCreateCommand(searchText))
            {
                return;
            }

            HandbookCategoryManager.ClientApi?.Gui?.PlaySound("menubutton_press");
            RefreshActiveTab(dialog, clearSearch: true);
        }

        private static void ConfirmDeleteCurrentCategory(GuiDialogHandbook dialog)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api?.Gui == null || !HandbookCategoryManager.CanModifyCurrentCategory(dialog))
            {
                return;
            }

            string tabName = HandbookCategoryManager.GetTabDisplayName(dialog.currentCatgoryCode) ?? dialog.currentCatgoryCode;
            string text = string.Format(HandbookCategoryManager.GetDeleteCategoryConfirmText(), tabName);

            GuiDialogConfirm confirm = new(api, text, confirmed =>
            {
                if (confirmed && HandbookCategoryManager.TryExecuteCategoryDeleteCommand(dialog))
                {
                    api.Gui.PlaySound("menubutton_press");
                }
            });

            HandbookCategoryManager.SetCreateCategoryPromptOpen(true);
            confirm.OnClosed += () => HandbookCategoryManager.SetCreateCategoryPromptOpen(false);
            if (!confirm.TryOpen())
            {
                HandbookCategoryManager.SetCreateCategoryPromptOpen(false);
            }
        }

        private static void ShowCreateCategoryPrompt(GuiDialogHandbook dialog, string searchText = null, List<string> currentPageCodes = null)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api?.Gui == null)
            {
                return;
            }

            List<string> capturedCodes = currentPageCodes != null
                ? new List<string>(currentPageCodes.Where(code => !string.IsNullOrWhiteSpace(code)))
                : new List<string>();
            bool showAddResultsToggle = !string.IsNullOrWhiteSpace(searchText);

            CreateCategoryPromptDialog prompt = new(api, result =>
            {
                string categoryName = result.Name;
                if (string.IsNullOrWhiteSpace(categoryName))
                {
                    return;
                }

                string trimmedName = categoryName.Trim();
                if (string.IsNullOrWhiteSpace(trimmedName))
                {
                    return;
                }

                string unquotedName = trimmedName.Trim('"');
                if (string.IsNullOrWhiteSpace(unquotedName))
                {
                    return;
                }

                string escapedName = unquotedName.Replace("\"", "\\\"");
                string quotedName = $"\"{escapedName}\"";
                string simulatedSearch = $"#{quotedName}";
                if (!HandbookCategoryManager.TryExecuteCategoryCreateCommand(simulatedSearch))
                {
                    return;
                }

                if (result.AddCurrentSearchResults && capturedCodes.Count > 0)
                {
                    string categoryCode = HandbookCategoryManager.GetCategoryCodeFromDisplayName(unquotedName);
                    if (!string.IsNullOrEmpty(categoryCode))
                    {
                        HandbookCategoryManager.TryAddPagesToCategory(categoryCode, capturedCodes);
                    }
                }

                api.Gui.PlaySound("menubutton_press");
                RefreshActiveTab(dialog, clearSearch: true);
            },
            showAddResultsToggle: showAddResultsToggle,
            addResultsDefaultState: showAddResultsToggle);

            HandbookCategoryManager.SetCreateCategoryPromptOpen(true);
            prompt.OnClosed += () => HandbookCategoryManager.SetCreateCategoryPromptOpen(false);

            if (!prompt.TryOpen())
            {
                HandbookCategoryManager.SetCreateCategoryPromptOpen(false);
            }
        }

        private static void ShowRenameCategoryPrompt(GuiDialogHandbook dialog)
        {
            ICoreClientAPI api = HandbookCategoryManager.ClientApi;
            if (api?.Gui == null || dialog == null)
            {
                return;
            }

            string categoryCode = dialog.currentCatgoryCode;
            if (!HandbookCategoryManager.CanModifyCurrentCategory(dialog))
            {
                return;
            }

            // With a search typed, Modify can also add the current results to the tab.
            string searchText = CaptureActiveSearchText(dialog);
            bool showAddResultsToggle = !string.IsNullOrWhiteSpace(searchText) && searchText.IndexOf('#') < 0;
            List<string> capturedCodes = showAddResultsToggle
                ? HandbookCategoryManager.CaptureCurrentPageCodes(dialog)?.Where(code => !string.IsNullOrWhiteSpace(code)).ToList() ?? new List<string>()
                : new List<string>();

            string initialValue = HandbookCategoryManager.GetTabDisplayName(categoryCode);
            if (initialValue == null)
            {
                initialValue = string.Empty;
            }

            CreateCategoryPromptDialog prompt = new(
                api,
                result =>
                {
                    string categoryName = result.Name;
                    if (string.IsNullOrWhiteSpace(categoryName))
                    {
                        return;
                    }

                    string trimmedName = categoryName.Trim();
                    if (string.IsNullOrWhiteSpace(trimmedName))
                    {
                        return;
                    }

                    string unquotedName = trimmedName.Trim('"');
                    if (string.IsNullOrWhiteSpace(unquotedName))
                    {
                        return;
                    }

                    bool renamed = HandbookCategoryManager.TryRenameCategory(categoryCode, unquotedName, out string newCategoryCode);
                    string targetCode = renamed && !string.IsNullOrEmpty(newCategoryCode) ? newCategoryCode : categoryCode;

                    bool addedResults = false;
                    if (result.AddCurrentSearchResults && capturedCodes.Count > 0)
                    {
                        addedResults = HandbookCategoryManager.TryAddPagesToCategory(targetCode, capturedCodes);
                    }

                    if (!renamed && !addedResults)
                    {
                        return;
                    }

                    api.Gui.PlaySound("menubutton_press");
                    dialog.currentCatgoryCode = targetCode;
                    if (addedResults)
                    {
                        RefreshActiveTab(dialog, clearSearch: true);
                    }
                },
                HandbookCategoryManager.GetModifyCategoryPromptTitle(),
                HandbookCategoryManager.GetCreateCategoryPromptMessage(),
                HandbookCategoryManager.GetCreateCategoryPromptPlaceholder(),
                HandbookCategoryManager.GetCreateCategoryPromptOkText(),
                HandbookCategoryManager.GetCreateCategoryPromptCancelText(),
                "handbookcategories-renameprompt",
                initialValue,
                showAddResultsToggle: showAddResultsToggle,
                addResultsDefaultState: false);

            HandbookCategoryManager.SetCreateCategoryPromptOpen(true);
            prompt.OnClosed += () => HandbookCategoryManager.SetCreateCategoryPromptOpen(false);

            if (!prompt.TryOpen())
            {
                HandbookCategoryManager.SetCreateCategoryPromptOpen(false);
            }
        }

        private static void OnRecipesOnlyToggled(GuiDialogHandbook dialog, bool enabled)
        {
            string searchText = CaptureActiveSearchText(dialog);
            bool stateChanged = HandbookCategoryManager.TrySetRecipesOnly(enabled);

            RefreshActiveTab(dialog, clearSearch: false, searchTextToRestore: searchText);

            if (stateChanged)
            {
                HandbookCategoryManager.RequestTabsRebuild();
            }
        }

        private static void OnOriginalSearchToggled(GuiDialogHandbook dialog, bool enabled)
        {
            string searchText = CaptureActiveSearchText(dialog);
            bool stateChanged = HandbookCategoryManager.TrySetOriginalSearch(enabled);

            RefreshActiveTab(dialog, clearSearch: false, searchTextToRestore: searchText);

            if (stateChanged)
            {
                HandbookCategoryManager.ClientApi?.Gui?.PlaySound("menubutton_press");
            }
        }

        private static void RefreshActiveTab(GuiDialogHandbook dialog, bool clearSearch, string searchTextToRestore = null)
        {
            if (dialog == null)
            {
                return;
            }

            string textToRestore = clearSearch ? null : searchTextToRestore;
            bool shouldRestoreSearch = textToRestore != null;

            GuiComposer overview = OverviewGuiField?.GetValue(dialog) as GuiComposer;

            if (clearSearch)
            {
                CurrentSearchTextField?.SetValue(dialog, null);

                if (overview?.GetTextInput("searchField") is GuiElementTextInput searchInput)
                {
                    searchInput.SetValue(string.Empty);
                }
                else
                {
                    dialog.FilterItems();
                }
            }
            else if (shouldRestoreSearch)
            {
                CurrentSearchTextField?.SetValue(dialog, textToRestore);
            }

            if (overview?.GetVerticalTab("verticalTabs") is GuiElementVerticalTabs tabsElement)
            {
                int tabCount = GetTabCount(tabsElement);
                if (tabCount > 0)
                {
                    int activeIndex = tabsElement.ActiveElement;
                    if (activeIndex < 0 || activeIndex >= tabCount)
                    {
                        activeIndex = Math.Clamp(activeIndex, 0, tabCount - 1);
                    }

                    tabsElement.SetValue(activeIndex, true);

                    if (!clearSearch && shouldRestoreSearch)
                    {
                        RestoreSearchInputText(dialog, textToRestore);
                    }

                    return;
                }
            }

            dialog.selectTab(dialog.currentCatgoryCode);

            if (!clearSearch && shouldRestoreSearch)
            {
                RestoreSearchInputText(dialog, textToRestore);
            }
        }

        private static int GetTabCount(GuiElementVerticalTabs tabsElement)
        {
            if (VerticalTabsField?.GetValue(tabsElement) is GuiTab[] tabs && tabs != null)
            {
                return tabs.Length;
            }

            return 0;
        }

        public static void RebuildTabs(GuiDialogSurvivalHandbook instance)
        {
            if (instance == null)
            {
                return;
            }

            string searchText = CaptureActiveSearchText(instance);

            // Remember whether the player is looking at a group's contents. Rebuilding the
            // overview resets currentCatgoryCode to a real tab, which used to drop the player
            // out of the group's navigation and left the Back button doing nothing.
            string activeGroupCode = HandbookCategoryManager.IsGroupHiddenCategory(instance.currentCatgoryCode)
                ? instance.currentCatgoryCode
                : null;

            if (AllPagesField?.GetValue(instance) is List<GuiHandbookPage> pages)
            {
                HandbookCategoryManager.RebuildCategories(pages);
            }

            if (OverviewGuiField?.GetValue(instance) is GuiComposer overview)
            {
                overview.Dispose();
                OverviewGuiField.SetValue(instance, null);
            }

            if (DetailGuiField?.GetValue(instance) is GuiComposer detail)
            {
                detail.Dispose();
                DetailGuiField.SetValue(instance, null);
            }

            ClearInvalidBrowseHistory(instance);

            instance.ReloadPage();

            if (OverviewGuiField?.GetValue(instance) is not GuiComposer)
            {
                instance.initOverviewGui();
            }

            RefreshActiveTab(instance, clearSearch: false, searchTextToRestore: searchText);

            if (activeGroupCode != null)
            {
                HandbookCategoryManager.RestoreGroupView(instance, activeGroupCode);
            }
        }

        private static void ClearInvalidBrowseHistory(GuiDialogHandbook dialog)
        {
            if (dialog == null || BrowseHistoryField == null)
            {
                return;
            }

            try
            {
                if (BrowseHistoryField.GetValue(dialog) is Stack<BrowseHistoryElement> history && history.Count > 0)
                {
                    BrowseHistoryElement top = history.Peek();
                    if (top == null || top.Page == null)
                    {
                        history.Clear();
                    }
                }
            }
            catch
            {
                // Reflection failures shouldn't block the rebuild.
            }
        }

        private static string CaptureActiveSearchText(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return null;
            }

            string searchText = null;

            if (OverviewGuiField?.GetValue(dialog) is GuiComposer overview)
            {
                GuiElementTextInput searchInput = overview.GetTextInput("searchField");

                if (searchInput != null)
                {
                    searchText = searchInput.GetText();
                }
            }

            if (searchText == null)
            {
                searchText = CurrentSearchTextField?.GetValue(dialog) as string;
            }

            CurrentSearchTextField?.SetValue(dialog, searchText);

            return searchText;
        }

        private static void RestoreSearchInputText(GuiDialogHandbook dialog, string textToRestore)
        {
            if (dialog == null || textToRestore == null)
            {
                return;
            }

            if (OverviewGuiField?.GetValue(dialog) is GuiComposer overview)
            {
                GuiElementTextInput searchInput = overview.GetTextInput("searchField");

                if (searchInput != null)
                {
                    string currentText = searchInput.GetText();

                    if (!string.Equals(currentText, textToRestore, StringComparison.Ordinal))
                    {
                        searchInput.SetValue(textToRestore);
                        currentText = textToRestore;
                    }

                    searchInput.SetCaretPos(currentText?.Length ?? 0);
                    overview.FocusElement(searchInput.TabIndex);
                }
            }
        }

        public static void GenTabsPostfix(GuiDialogSurvivalHandbook __instance, ref GuiTab[] __result, ref int curTab)
        {
            if (__instance != null && AllPagesField?.GetValue(__instance) is List<GuiHandbookPage> pages && pages.Count > 0)
            {
                HandbookCategoryManager.RebuildCategories(pages);
            }

            if (!HandbookCategoryManager.HasCategories)
            {
                return;
            }

            // Read this before anything below resets currentCatgoryCode to a real tab: when a
            // group is open, its hidden code is what tells us which tab to highlight.
            string openGroupCode = HandbookCategoryManager.IsGroupHiddenCategory(__instance?.currentCatgoryCode)
                ? __instance.currentCatgoryCode
                : null;

            var tabs = (__result ?? Array.Empty<GuiTab>()).ToList();
            bool updated = false;

            if (!HandbookCategoryManager.ShouldDisplayVanillaTab("tutorial"))
            {
                updated |= RemoveVanillaTab(__instance, tabs, ref curTab, "tutorial");
            }

            if (!HandbookCategoryManager.ShouldDisplayVanillaTab("stack"))
            {
                updated |= RemoveVanillaTab(__instance, tabs, ref curTab, "stack");
                updated |= RemoveVanillaTab(__instance, tabs, ref curTab, "blocksitems");
            }

            if (!HandbookCategoryManager.ShouldDisplayVanillaTab("guide"))
            {
                updated |= RemoveVanillaTab(__instance, tabs, ref curTab, "guide");
                updated |= RemoveVanillaTab(__instance, tabs, ref curTab, "guides");
            }

            var existing = new HashSet<string>(tabs.OfType<HandbookTab>().Select(tab => tab.CategoryCode));
            string everythingGroupsCategoryCode = HandbookCategoryManager.GetEverythingGroupsCategoryCode();
            bool insertedEverythingGroupedTab = false;

            if (HandbookCategoryManager.ShouldDisplayEverythingGroupsCategory
                && !string.IsNullOrEmpty(everythingGroupsCategoryCode)
                && !existing.Contains(everythingGroupsCategoryCode))
            {
                int everythingIndex = tabs.FindIndex(tab => tab is HandbookTab handbookTab
                    && handbookTab.CategoryCode == null);

                if (everythingIndex >= 0)
                {
                    double[] backgroundColor = HandbookCategoryManager.GetTabBackgroundColor(everythingGroupsCategoryCode);

                    var groupedTab = new ColoredHandbookTab
                    {
                        DataInt = everythingIndex + 1,
                        CategoryCode = everythingGroupsCategoryCode,
                        Name = HandbookCategoryManager.GetTabDisplayName(everythingGroupsCategoryCode),
                        PaddingTop = tabs.Count == 0 ? 0.0 : 0.0,
                        BackgroundColor = backgroundColor
                    };

                    tabs.Insert(everythingIndex + 1, groupedTab);
                    updated = true;
                    existing.Add(everythingGroupsCategoryCode);
                    insertedEverythingGroupedTab = true;

                    if (__instance.currentCatgoryCode == everythingGroupsCategoryCode)
                    {
                        curTab = everythingIndex + 1;
                    }
                }
            }

            foreach (string categoryCode in HandbookCategoryManager.OrderedCategoryCodes)
            {
                if (insertedEverythingGroupedTab
                    && string.Equals(categoryCode, everythingGroupsCategoryCode, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!existing.Add(categoryCode))
                {
                    continue;
                }

                double[] backgroundColor = HandbookCategoryManager.GetTabBackgroundColor(categoryCode);

                var tab = new ColoredHandbookTab
                {
                    DataInt = tabs.Count,
                    CategoryCode = categoryCode,
                    Name = HandbookCategoryManager.GetTabDisplayName(categoryCode),
                    PaddingTop = tabs.Count == 0 ? 0.0 : 0.0,
                    BackgroundColor = backgroundColor

                };

                tabs.Add(tab);
                updated = true;

                if (__instance.currentCatgoryCode == categoryCode)
                {
                    curTab = tabs.Count - 1;
                }
            }

            if (updated)
            {
                ReindexTabs(tabs);
                EnsureValidSelection(__instance, tabs, ref curTab);
                __result = tabs.ToArray();
            }

            SelectGroupParentTab(__instance, openGroupCode, tabs, ref curTab);
        }

        /// <summary>
        /// While a group's contents are shown, currentCatgoryCode is the group's hidden code,
        /// which has no tab. Highlight the tab the group lives in instead of falling back to
        /// the first/"Everything" tab.
        /// </summary>
        private static void SelectGroupParentTab(GuiDialogSurvivalHandbook instance, string openGroupCode, List<GuiTab> tabs, ref int curTab)
        {
            if (instance == null || tabs == null || tabs.Count == 0)
            {
                return;
            }

            if (!HandbookCategoryManager.TryGetGroupReturnCategory(instance, openGroupCode, out string parentCategory))
            {
                return;
            }

            for (int i = 0; i < tabs.Count; i++)
            {
                if (tabs[i] is HandbookTab tab && string.Equals(tab.CategoryCode, parentCategory, StringComparison.OrdinalIgnoreCase))
                {
                    curTab = i;
                    return;
                }
            }
        }

        public static bool ComposeVerticalTabsPrefix(GuiElementVerticalTabs __instance, Cairo.Context ctxStatic, Cairo.ImageSurface surfaceStatic)
        {
            return !GuiElementVerticalTabsWithBackgrounds.TryCompose(__instance);
        }

        private static bool RemoveVanillaTab(GuiDialogSurvivalHandbook instance, List<GuiTab> tabs, ref int curTab, string categoryCode)
        {
            if (instance == null || tabs == null || tabs.Count == 0 || string.IsNullOrEmpty(categoryCode))
            {
                return false;
            }

            for (int i = 0; i < tabs.Count; i++)
            {
                if (tabs[i] is not HandbookTab tab)
                {
                    continue;
                }

                if (!categoryCode.Equals(tab.CategoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                tabs.RemoveAt(i);

                if (CategoryCodesField?.GetValue(instance) is List<string> codes && codes.Count > 0)
                {
                    codes.RemoveAll(code => code != null && categoryCode.Equals(code, StringComparison.OrdinalIgnoreCase));
                }

                if (instance.currentCatgoryCode != null && categoryCode.Equals(instance.currentCatgoryCode, StringComparison.OrdinalIgnoreCase))
                {
                    instance.currentCatgoryCode = null;
                }

                if (curTab > i)
                {
                    curTab--;
                }
                else if (curTab >= tabs.Count)
                {
                    curTab = Math.Max(0, tabs.Count - 1);
                }

                return true;
            }

            return false;
        }

        private static void ReindexTabs(List<GuiTab> tabs)
        {
            if (tabs == null)
            {
                return;
            }

            for (int i = 0; i < tabs.Count; i++)
            {
                tabs[i].DataInt = i;
            }
        }

        private static void EnsureValidSelection(GuiDialogSurvivalHandbook instance, List<GuiTab> tabs, ref int curTab)
        {
            if (instance == null)
            {
                return;
            }

            if (tabs == null || tabs.Count == 0)
            {
                curTab = 0;
                instance.currentCatgoryCode = null;
                return;
            }

            if (curTab < 0)
            {
                curTab = 0;
            }
            else if (curTab >= tabs.Count)
            {
                curTab = tabs.Count - 1;
            }

            if (curTab < 0 || curTab >= tabs.Count)
            {
                instance.currentCatgoryCode = null;
                return;
            }

            if (tabs[curTab] is HandbookTab tab)
            {
                instance.currentCatgoryCode = tab.CategoryCode;
            }
        }

        private static void EnsureHandbookDialogPosition(GuiComposer composer)
        {
            if (composer?.Api?.Gui == null)
            {
                return;
            }

            string dialogName = composer.DialogName;

            if (!HandbookDialogNames.Contains(dialogName) && !SharedHandbookDialogName.Equals(dialogName, StringComparison.Ordinal))
            {
                return;
            }

            Vec2i position = sharedHandbookDialogPosition
                ?? composer.Api.Gui.GetDialogPosition(SharedHandbookDialogName)
                ?? HandbookDialogNames
                    .Select(name => composer.Api.Gui.GetDialogPosition(name))
                    .FirstOrDefault(pos => pos != null)
                ?? new Vec2i(
                    (int)(composer.Bounds.absX / RuntimeEnv.GUIScale),
                    (int)(composer.Bounds.absY / RuntimeEnv.GUIScale));

            sharedHandbookDialogPosition = position;

            composer.DialogName = SharedHandbookDialogName;

            if (position != null)
            {
                SyncHandbookDialogPosition(composer.Api.Gui, position);
            }
        }
    }
}
