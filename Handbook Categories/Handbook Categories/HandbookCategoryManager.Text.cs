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

        /// <summary>Label of the handbook's "Category" button, which opens the category menu.</summary>
        internal static string GetCategoryButtonText()
        {
            return LangOr("enhancedhandbook:button-category", "Category");
        }

        internal static string GetCategoryMenuTitle()
        {
            return LangOr("enhancedhandbook:dialog-category-menu-title", "Category");
        }

        internal static string GetCategoryMenuCreateText()
        {
            return LangOr("enhancedhandbook:menu-category-create", "Create a new one");
        }

        internal static string GetCategoryMenuModifyText()
        {
            return LangOr("enhancedhandbook:menu-category-modify", "Modify current one");
        }

        internal static string GetCategoryMenuDeleteText()
        {
            return LangOr("enhancedhandbook:menu-category-delete", "Delete current one");
        }

        internal static string GetCategoryMenuCurrentTabText()
        {
            return LangOr("enhancedhandbook:menu-category-current", "Current tab: {0}");
        }

        internal static string GetCategoryMenuNoEditableTabText()
        {
            return LangOr("enhancedhandbook:menu-category-not-editable", "Open one of your own tabs to modify or delete it.");
        }

        internal static string GetDeleteCategoryConfirmText()
        {
            return LangOr("enhancedhandbook:dialog-delete-category-confirm", "Delete the tab \"{0}\"? The items stay in the handbook.");
        }

        internal static string GetModifyCategoryPromptTitle()
        {
            return LangOr("enhancedhandbook:dialog-modify-category-title", "Modify the current category");
        }

        private static string LangOr(string key, string fallback)
        {
            string text = Lang.GetMatchingIfExists(key);
            return string.IsNullOrWhiteSpace(text) ? fallback : text;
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
                ? "Create a new category, or modify or delete the open one"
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
                "@mod: Everything from a mod (name or id)\n" +
                "uses:item: Everything made with this item (U key)\n" +
                "#name: Create or Update a category by adding terms separated by spaces";
        }
    }
}
