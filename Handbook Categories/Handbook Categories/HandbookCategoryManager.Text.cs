using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Enhanced_Handbook
{
    internal static partial class HandbookCategoryManager
    {
        internal static string GetCreateCategoryButtonText()
        {
            return Lang.Get(CreateCategoryButtonTranslationKey);
        }

        internal static string GetUpdateCategoryButtonText()
        {
            return Lang.Get(UpdateCategoryButtonTranslationKey);
        }

        internal static string GetDeleteCategoryButtonText()
        {
            return Lang.Get(DeleteCategoryButtonTranslationKey);
        }

        internal static string GetRenameCategoryButtonText()
        {
            return Lang.Get(RenameCategoryButtonTranslationKey);
        }

        internal static string GetCreateCategoryPromptTitle()
        {
            return Lang.Get(CreateCategoryPromptTitleTranslationKey);
        }

        internal static string GetRenameCategoryPromptTitle()
        {
            return Lang.Get(RenameCategoryPromptTitleTranslationKey);
        }

        internal static string GetCreateCategoryPromptMessage()
        {
            return Lang.Get(CreateCategoryPromptMessageTranslationKey);
        }

        internal static string GetCreateCategoryPromptPlaceholder()
        {
            return Lang.Get(CreateCategoryPromptPlaceholderTranslationKey);
        }

        internal static string GetCreateCategoryPromptOkText()
        {
            return Lang.Get(CreateCategoryPromptOkTranslationKey);
        }

        internal static string GetCreateCategoryPromptCancelText()
        {
            return Lang.Get(CreateCategoryPromptCancelTranslationKey);
        }

        internal static string GetAddSearchResultsToggleText()
        {
            string text = Lang.GetMatchingIfExists(AddSearchResultsToggleTranslationKey);
            return string.IsNullOrWhiteSpace(text) ? "Add current search results" : text;
        }

        internal static string GetCategoryNameTooLongMessage()
        {
            return $"[Handbook Categories] Category names are limited to {MaxCategoryNameLength} characters.";
        }

        internal static string GetRecipesOnlyToggleText()
        {
            return Lang.Get(RecipesOnlyToggleTranslationKey);
        }

        internal static string GetOriginalSearchToggleText()
        {
            return Lang.Get(OriginalSearchToggleTranslationKey);
        }

        internal static string GetRecipesOnlyTooltipText()
        {
            string text = Lang.GetMatchingIfExists(RecipesOnlyTooltipTranslationKey);
            return string.IsNullOrWhiteSpace(text)
                ? "Only show pages where the item can be crafted in the grid"
                : text;
        }

        internal static string GetOriginalSearchTooltipText()
        {
            string text = Lang.GetMatchingIfExists(OriginalSearchTooltipTranslationKey);
            return string.IsNullOrWhiteSpace(text)
                ? "Disable all Enhanced Handbook search functions"
                : text;
        }

        internal static string GetSetupDialogTitle()
        {
            string text = Lang.GetMatchingIfExists(SetupDialogTitleTranslationKey);
            return string.IsNullOrWhiteSpace(text) ? "Enhanced Handbook Setup" : text;
        }

        internal static string GetSetupDialogOkText()
        {
            string text = Lang.GetMatchingIfExists(SetupDialogOkTranslationKey);
            return string.IsNullOrWhiteSpace(text) ? "Ok" : text;
        }

        internal static string GetCreateCategoryTooltipText()
        {
            string text = Lang.GetMatchingIfExists(CreateCategoryTooltipTranslationKey);
            return string.IsNullOrWhiteSpace(text)
                ? "Hold CTRL to delete the currently selected category\nHold SHIFT to rename the currently selected category"
                : text;
        }

        internal static string GetSearchPrefixTooltip()
        {
            string translated = Lang.GetMatchingIfExists(SearchPrefixTooltipTranslationKey);
            if (!string.IsNullOrWhiteSpace(translated))
            {
                return translated;
            }

            return "+term: Require this word\n" +
                "!term: Exclude matches containing the word\n" +
                "=code: Exact handbook page code\n" +
                "%code: Match handbook page code or name (%% for exact)\n" +
                "?term: Match page description words, similar to orig. search\n" +
                "#name: Create or Update a category by adding terms separated by spaces";
        }
    }
}
