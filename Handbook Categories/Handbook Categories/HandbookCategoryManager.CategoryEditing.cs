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
        internal static void UpdateSearchUi(GuiComposer overviewGui, string currentSearchText, GuiDialogHandbook dialog)
        {
            if (overviewGui == null)
            {
                return;
            }

            SearchQuery searchQuery = PrepareSearchTerms(currentSearchText);
            UpdateSearchCategoryContext(searchQuery);
            UpdateCreateButton(overviewGui, searchQuery, dialog);
        }

        private static void UpdateSearchCategoryContext(SearchQuery searchQuery)
        {
            searchTargetsExistingCategory = ShouldTargetExistingCategory(searchQuery);
        }

        private static bool ShouldTargetExistingCategory(SearchQuery searchQuery)
        {
            if (!searchQuery.HasCategoryName)
            {
                return false;
            }

            return DoesCategoryExist(searchQuery.CategoryName);
        }

        internal static bool TryExecuteCategoryCreateCommand(string searchText)
        {
            if (capi == null)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(searchText))
            {
                capi.ShowChatMessage("[Handbook Categories] Type some keywords and include #CategoryName before clicking Create Category.");
                return false;
            }

            bool hashFound = TryExtractCategorySegments(searchText, out string rawCategoryName, out string beforeHash, out string afterCategory);
            string categoryName = NormalizeCategoryName(rawCategoryName);
            if (!hashFound)
            {
                capi.ShowChatMessage("[Handbook Categories] Add #CategoryName to your search to choose the category you want to create.");
                return false;
            }

            if (categoryName == null)
            {
                capi.ShowChatMessage("[Handbook Categories] Unable to read the category name after #. Please try again.");
                return false;
            }

            if (categoryName.Length > MaxCategoryNameLength)
            {
                capi.ShowChatMessage(GetCategoryNameTooLongMessage());
                return false;
            }

            string remainder = CombineCategorySegments(beforeHash, afterCategory);
            string trimmedRemainder = remainder?.Trim();
            bool hasKeywords = !string.IsNullOrEmpty(trimmedRemainder);

            string formattedCategoryName = FormatCategoryNameForCommand(categoryName);
            if (string.IsNullOrWhiteSpace(formattedCategoryName))
            {
                capi.ShowChatMessage("[Handbook Categories] Unable to format the category name. Please try again.");
                return false;
            }

            string command = hasKeywords
                ? $".categorymod {formattedCategoryName} {trimmedRemainder}"
                : $".categorymod {formattedCategoryName}";

            capi.TriggerChatMessage(command);
            return true;
        }

        internal static string GetCategoryCodeFromDisplayName(string categoryName)
        {
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return null;
            }

            string sanitized = Sanitize(categoryName);
            if (string.IsNullOrEmpty(sanitized))
            {
                return null;
            }

            return string.Concat(CategoryCodePrefix, sanitized);
        }

        private static bool DoesCategoryExist(string categoryName)
        {
            string categoryCode = GetCategoryCodeFromDisplayName(categoryName);
            if (string.IsNullOrEmpty(categoryCode))
            {
                return false;
            }

            if (displayNameByCategory.ContainsKey(categoryCode))
            {
                return true;
            }

            return TryGetCategoryConfig(categoryCode, out _, out _);
        }

        private static void UpdateCreateButton(GuiComposer overviewGui, SearchQuery searchQuery, GuiDialogHandbook dialog)
        {
            if (overviewGui == null)
            {
                return;
            }

            GuiElementTextButton createButton = overviewGui.GetButton(CreateCategoryButtonKey);
            if (createButton == null)
            {
                return;
            }

            RegisterCreateButton(overviewGui, createButton, dialog);
        }

        internal static void RegisterCreateButton(GuiComposer overviewGui, GuiElementTextButton button, GuiDialogHandbook dialog = null)
        {
            if (overviewGui == null || button == null)
            {
                return;
            }

            if (!overviewGui.Composed)
            {
                return;
            }

            trackedCreateButtonComposer = overviewGui;
            trackedCreateButton = button;
            if (dialog != null)
            {
                trackedHandbookDialog = dialog;
            }

            EnsureCreateButtonLayout(overviewGui, button);
            UpdateCreateButtonTextInternal(overviewGui, button);
            ApplyCreateButtonEnabledState(button);
        }

        /// <summary>Stops tracking the Create Category button when the Custom tabs feature is off.</summary>
        internal static void ForgetCreateButton()
        {
            trackedCreateButtonComposer = null;
            trackedCreateButton = null;
            trackedCloseButton = null;
            trackedHandbookDialog = null;
        }

        internal static void SetCreateCategoryPromptOpen(bool isOpen)
        {
            if (createCategoryPromptOpen == isOpen)
            {
                return;
            }

            createCategoryPromptOpen = isOpen;
            ApplyCreateButtonEnabledState(trackedCreateButton);
        }

        internal static bool IsCreateCategoryPromptOpen()
        {
            return createCategoryPromptOpen;
        }

        internal static bool TryExecuteCategoryDeleteCommand(GuiDialogHandbook dialog)
        {
            if (dialog == null || capi == null)
            {
                return false;
            }

            if (!IsControlKeyHeld() || IsShiftKeyHeld())
            {
                return false;
            }

            string categoryCode = dialog.currentCatgoryCode;
            string tabName = GetTabDisplayName(categoryCode)?.Trim();
            if (string.IsNullOrWhiteSpace(tabName))
            {
                tabName = categoryCode?.Trim();
            }

            if (string.IsNullOrWhiteSpace(tabName))
            {
                return false;
            }

            string commandArgument = FormatChatArgument(tabName);
            string command = $".categorymoddelete {commandArgument}";
            capi.TriggerChatMessage(command);
            return true;
        }

        internal static bool ShouldHandleRename(GuiDialogHandbook dialog)
        {
            if (dialog == null)
            {
                return false;
            }

            if (!IsShiftKeyHeld() || IsControlKeyHeld())
            {
                return false;
            }

            return IsModCategoryCode(dialog.currentCatgoryCode);
        }

        internal static bool TryRenameCategory(string categoryCode, string newDisplayName, out string newCategoryCode)
        {
            newCategoryCode = null;

            if (capi == null)
            {
                return false;
            }

            if (!IsModCategoryCode(categoryCode))
            {
                return false;
            }

            string normalizedName = NormalizeCategoryName(newDisplayName);
            if (normalizedName == null)
            {
                capi.ShowChatMessage("[Handbook Categories] Please enter a valid category name.");
                return false;
            }

            if (normalizedName.Length > MaxCategoryNameLength)
            {
                capi.ShowChatMessage(GetCategoryNameTooLongMessage());
                return false;
            }

            if (!TryGetCategoryConfig(categoryCode, out HandbookCategoriesConfig config, out HandbookCategoryConfigEntry category))
            {
                capi.ShowChatMessage("[Handbook Categories] Unable to locate the selected category.");
                return false;
            }

            string sanitizedNew = Sanitize(normalizedName);
            if (string.IsNullOrEmpty(sanitizedNew))
            {
                capi.ShowChatMessage("[Handbook Categories] Please choose a different category name.");
                return false;
            }

            string sanitizedExisting = Sanitize(category.Name);

            if (config?.Categories != null)
            {
                foreach (HandbookCategoryConfigEntry entry in config.Categories)
                {
                    if (entry == null || ReferenceEquals(entry, category))
                    {
                        continue;
                    }

                    string otherSanitized = Sanitize(entry.Name);
                    if (!string.IsNullOrEmpty(otherSanitized) && string.Equals(otherSanitized, sanitizedNew, StringComparison.Ordinal))
                    {
                        capi.ShowChatMessage($"[Handbook Categories] A category named \"{normalizedName}\" already exists.");
                        return false;
                    }
                }
            }

            bool nameChanged = !string.Equals(category.Name, normalizedName, StringComparison.Ordinal);
            bool codeChanged = !string.Equals(sanitizedExisting, sanitizedNew, StringComparison.Ordinal);

            if (!nameChanged && !codeChanged)
            {
                return false;
            }

            category.Name = normalizedName;
            capi.StoreModConfig(config, HandbookCategoriesConfig.ConfigFileName);
            MoveGroupsToRenamedCategory(categoryCode, normalizedName);
            ReloadConfiguration();
            RequestTabsRebuild();

            newCategoryCode = codeChanged ? $"{CategoryCodePrefix}{sanitizedNew}" : categoryCode;
            return true;
        }

        private static string FormatChatArgument(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
            return $"\"{escaped}\"";
        }

        private static void MonitorCreateButtonState(float deltaTime)
        {
            // This runs 20 times a second for the whole session. While the handbook is closed
            // there is no button to update, so skip the layout and text checks entirely.
            if (trackedHandbookDialog != null && !trackedHandbookDialog.IsOpened())
            {
                return;
            }

            GuiComposer composer = trackedCreateButtonComposer;
            if (composer == null || !composer.Composed)
            {
                trackedCreateButtonComposer = null;
                trackedCreateButton = null;
                trackedCloseButton = null;
                trackedHandbookDialog = null;
                return;
            }

            GuiElementTextButton button = composer.GetButton(CreateCategoryButtonKey);
            if (button == null)
            {
                trackedCreateButtonComposer = null;
                trackedCreateButton = null;
                trackedCloseButton = null;
                trackedHandbookDialog = null;
                return;
            }

            trackedCreateButton = button;


            if (!TryEnsureButtonBounds(composer, button))
            {
                trackedCreateButtonComposer = null;
                trackedCreateButton = null;
                trackedCloseButton = null;
                trackedHandbookDialog = null;

                return;
            }

            UpdateCreateButtonTextInternal(composer, button);
            ApplyCreateButtonEnabledState(button);
        }

        private static bool TryEnsureButtonBounds(GuiComposer composer, GuiElementTextButton button)
        {
            if (composer == null || button == null)
            {
                return false;
            }

            ElementBounds bounds = button.Bounds;
            if (bounds == null)
            {
                return false;
            }

            if (bounds.RequiresRecalculation)
            {
                bounds.CalcWorldBounds();
            }

            return EnsureCreateButtonLayout(composer, button);
        }

        private static void UpdateCreateButtonTextInternal(GuiComposer composer, GuiElementTextButton button)
        {
            if (composer == null || button == null || !composer.Composed)
            {
                return;
            }

            string desiredText;
            if (ShouldShowDeleteText(button))
            {
                desiredText = GetDeleteCategoryButtonText();
            }
            else if (ShouldShowRenameText(button))
            {
                desiredText = GetRenameCategoryButtonText();
            }
            else if (ShouldShowUpdateText())
            {
                desiredText = GetUpdateCategoryButtonText();
            }
            else
            {
                desiredText = GetCreateCategoryButtonText();
            }

            if (!string.Equals(button.Text, desiredText, StringComparison.Ordinal))
            {
                button.Text = desiredText;
                RecomposeTextButton(button);

                EnsureCreateButtonLayout(composer, button);

            }
        }

        private static void ApplyCreateButtonEnabledState(GuiElementTextButton button)
        {
            if (button == null)
            {
                return;
            }

            bool shouldEnable = !createCategoryPromptOpen;
            if (button.Enabled != shouldEnable)
            {
                button.Enabled = shouldEnable;
            }
        }

        private static void RecomposeTextButton(GuiElementTextButton button)
        {
            if (button == null)
            {
                return;
            }

            using var surface = new ImageSurface(Format.Argb32, 1, 1);
            using var ctx = new Context(surface);

            button.BeforeCalcBounds();
            button.ComposeElements(ctx, surface);

            ElementBounds bounds = button.Bounds;
            if (bounds?.ParentBounds != null)
            {
                bounds.MarkDirtyRecursive();

                if (bounds.RequiresRecalculation)
                {
                    bounds.CalcWorldBounds();
                }
            }
        }

        private static bool ShouldShowDeleteText(GuiElementTextButton _)
        {
            if (!IsControlKeyHeld() || IsShiftKeyHeld())
            {
                return false;
            }

            string categoryCode = trackedHandbookDialog?.currentCatgoryCode;
            return IsModCategoryCode(categoryCode);
        }

        private static bool ShouldShowRenameText(GuiElementTextButton _)
        {
            if (!IsShiftKeyHeld() || IsControlKeyHeld())
            {
                return false;
            }

            string categoryCode = trackedHandbookDialog?.currentCatgoryCode;
            return IsModCategoryCode(categoryCode);
        }

        private static bool ShouldShowUpdateText()
        {
            return searchTargetsExistingCategory;
        }

        private static bool IsControlKeyHeld()
        {
            // Handbook dialogs consume modifier key events. KeyboardKeyState deliberately
            // excludes keys handled by a dialog in 1.22.6, so category actions must use
            // the raw state (the same source used by vanilla GUI controls).
            bool[] keys = capi?.Input?.KeyboardKeyStateRaw;
            if (keys == null)
            {
                return false;
            }

            int leftIndex = (int)GlKeys.ControlLeft;
            int rightIndex = (int)GlKeys.ControlRight;

            bool leftDown = leftIndex >= 0 && leftIndex < keys.Length && keys[leftIndex];
            bool rightDown = rightIndex >= 0 && rightIndex < keys.Length && keys[rightIndex];

            return leftDown || rightDown;
        }

        private static bool IsShiftKeyHeld()
        {
            bool[] keys = capi?.Input?.KeyboardKeyStateRaw;
            if (keys == null)
            {
                return false;
            }

            int leftIndex = (int)GlKeys.ShiftLeft;
            int rightIndex = (int)GlKeys.ShiftRight;

            bool leftDown = leftIndex >= 0 && leftIndex < keys.Length && keys[leftIndex];
            bool rightDown = rightIndex >= 0 && rightIndex < keys.Length && keys[rightIndex];

            return leftDown || rightDown;
        }

        private static bool TryExtractCategorySegments(string searchText, out string categoryName, out string beforeHash, out string afterCategory)
        {
            categoryName = null;
            beforeHash = string.Empty;
            afterCategory = string.Empty;

            if (string.IsNullOrEmpty(searchText))
            {
                return false;
            }

            // "#name" creates or updates a category, which is part of the Custom tabs feature.
            int hashIndex = customCategoriesEnabled ? searchText.IndexOf('#') : -1;
            if (hashIndex < 0)
            {
                beforeHash = searchText;
                return false;
            }

            beforeHash = searchText.Substring(0, hashIndex);

            int categoryStart = hashIndex + 1;
            if (categoryStart >= searchText.Length)
            {
                afterCategory = string.Empty;
                return true;
            }

            int categoryEnd = categoryStart;
            while (categoryEnd < searchText.Length && !char.IsWhiteSpace(searchText[categoryEnd]))
            {
                categoryEnd++;
            }

            categoryName = searchText.Substring(categoryStart, categoryEnd - categoryStart);
            afterCategory = categoryEnd < searchText.Length ? searchText.Substring(categoryEnd) : string.Empty;
            return true;
        }

        private static string CombineCategorySegments(string beforeHash, string afterCategory)
        {
            string first = string.IsNullOrWhiteSpace(beforeHash) ? string.Empty : beforeHash.Trim();
            string second = string.IsNullOrWhiteSpace(afterCategory) ? string.Empty : afterCategory.Trim();

            if (first.Length == 0)
            {
                return second;
            }

            if (second.Length == 0)
            {
                return first;
            }

            return string.Concat(first, " ", second);
        }

        private static string NormalizeCategoryName(string categoryName)
        {
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return null;
            }

            string trimmed = categoryName.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            bool wasQuoted = false;
            if (trimmed.Length >= 2)
            {
                char first = trimmed[0];
                char last = trimmed[^1];
                if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
                {
                    trimmed = trimmed.Substring(1, trimmed.Length - 2).Trim();
                    wasQuoted = true;
                }
            }

            if (trimmed.Length == 0)
            {
                return null;
            }

            if (wasQuoted)
            {
                trimmed = UnescapeQuotedCategoryName(trimmed);
            }

            return trimmed.Length == 0 ? null : trimmed;
        }

        private static string UnescapeQuotedCategoryName(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            StringBuilder builder = new(value.Length);
            bool escaping = false;

            foreach (char ch in value)
            {
                if (escaping)
                {
                    builder.Append(ch);
                    escaping = false;
                }
                else if (ch == '\\')
                {
                    escaping = true;
                }
                else
                {
                    builder.Append(ch);
                }
            }

            if (escaping)
            {
                builder.Append('\\');
            }

            return builder.ToString();
        }

        private static string TrimCategoryNameToMaximum(string categoryName, out bool wasTrimmed)
        {
            wasTrimmed = false;
            if (string.IsNullOrEmpty(categoryName))
            {
                return categoryName;
            }

            string trimmed = categoryName.Trim();
            if (trimmed.Length <= MaxCategoryNameLength)
            {
                return trimmed;
            }

            wasTrimmed = true;
            return trimmed.Substring(0, MaxCategoryNameLength);
        }

        private static string FormatCategoryNameForCommand(string categoryName)
        {
            if (string.IsNullOrWhiteSpace(categoryName))
            {
                return null;
            }

            string trimmed = categoryName.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            string escaped = trimmed.Replace("\\", "\\\\");
            bool needsQuotes = trimmed.Any(char.IsWhiteSpace);

            if (!needsQuotes)
            {
                return escaped;
            }

            bool containsDoubleQuote = trimmed.Contains('\"');
            bool containsSingleQuote = trimmed.Contains('\'');
            char quoteChar = containsDoubleQuote && !containsSingleQuote ? '\'' : '\"';

            if (quoteChar == '\'')
            {
                escaped = escaped.Replace("'", "\\'");
            }
            else
            {
                escaped = escaped.Replace("\"", "\\\"");
            }

            return string.Concat(quoteChar, escaped, quoteChar);
        }

        private static bool EnsureCreateButtonLayout(GuiComposer composer, GuiElementTextButton button)
        {
            if (composer == null || button == null)
            {
                return false;
            }

            ElementBounds bounds = button.Bounds;
            if (bounds == null)
            {
                return false;
            }

            GuiElementTextButton closeButton = GetCloseButton(composer);
            ElementBounds closeBounds = closeButton?.Bounds;
            if (closeBounds == null)
            {
                return false;
            }

            if (closeBounds.RequiresRecalculation)
            {
                closeBounds.CalcWorldBounds();
            }

            bool changed = false;

            if (closeBounds.ParentBounds != null && !ReferenceEquals(bounds.ParentBounds, closeBounds.ParentBounds))
            {
                bounds.ParentBounds = closeBounds.ParentBounds;
                changed = true;
            }

            if (bounds.Alignment != closeBounds.Alignment)
            {
                bounds.Alignment = closeBounds.Alignment;
                changed = true;
            }

            if (ValuesDiffer(bounds.fixedOffsetX, closeBounds.fixedOffsetX))
            {
                bounds.fixedOffsetX = closeBounds.fixedOffsetX;
                changed = true;
            }

            if (ValuesDiffer(bounds.fixedOffsetY, closeBounds.fixedOffsetY))
            {
                bounds.fixedOffsetY = closeBounds.fixedOffsetY;
                changed = true;
            }

            if (ValuesDiffer(bounds.fixedY, closeBounds.fixedY))
            {
                bounds.fixedY = closeBounds.fixedY;
                changed = true;
            }

            if (ValuesDiffer(bounds.fixedPaddingX, closeBounds.fixedPaddingX))
            {
                bounds.fixedPaddingX = closeBounds.fixedPaddingX;
                changed = true;
            }

            if (ValuesDiffer(bounds.fixedPaddingY, closeBounds.fixedPaddingY))
            {
                bounds.fixedPaddingY = closeBounds.fixedPaddingY;
                changed = true;
            }

            double targetWidth = closeBounds.fixedWidth > 0.0 ? closeBounds.fixedWidth : bounds.fixedWidth;
            if (targetWidth < CreateButtonMinimumWidth)
            {
                targetWidth = CreateButtonMinimumWidth;
            }

            if (ValuesDiffer(bounds.fixedWidth, targetWidth))
            {
                bounds.fixedWidth = targetWidth;
                changed = true;
            }

            if (closeBounds.fixedHeight > 0.0 && ValuesDiffer(bounds.fixedHeight, closeBounds.fixedHeight))
            {
                bounds.fixedHeight = closeBounds.fixedHeight;
                changed = true;
            }

            double previousX = bounds.fixedX;
            double createPadding = Math.Max(0.0, bounds.fixedPaddingX);
            double closePadding = Math.Max(0.0, closeBounds.fixedPaddingX);
            double spacing = CreateButtonCloseSpacing + createPadding + closePadding;
            bounds.FixedLeftOf(closeBounds, spacing);
            if (ValuesDiffer(previousX, bounds.fixedX))
            {
                changed = true;
            }

            if (bounds.RequiresRecalculation || changed)
            {
                bounds.MarkDirtyRecursive();
                bounds.CalcWorldBounds();
            }

            return true;
        }

        private static bool ValuesDiffer(double left, double right)
        {
            return Math.Abs(left - right) > 0.001;
        }

        private static GuiElementTextButton GetCloseButton(GuiComposer composer)
        {
            if (composer == null)
            {
                return null;
            }

            if (trackedCloseButton?.Bounds?.ParentBounds == composer.Bounds)
            {
                return trackedCloseButton;
            }

            GuiElementTextButton closeButton = TryFindCloseButton(composer);
            if (closeButton != null)
            {
                trackedCloseButton = closeButton;
                return closeButton;
            }

            return trackedCloseButton;
        }

        private static GuiElementTextButton TryFindCloseButton(GuiComposer composer)
        {
            if (composer == null)
            {
                return null;
            }

            string closeText = Lang.Get("Close Handbook")?.Trim();
            GuiElementTextButton candidate = composer.LastAddedElement as GuiElementTextButton;
            if (IsCloseButtonCandidate(candidate, closeText))
            {
                return candidate;
            }

            if (composerInteractiveElementsField?.GetValue(composer) is Dictionary<string, GuiElement> interactiveElements)
            {
                GuiElementTextButton fallback = null;
                double fallbackX = double.MinValue;

                foreach (GuiElement element in interactiveElements.Values)
                {
                    if (element is GuiElementTextButton button)
                    {
                        if (button == trackedCreateButton)
                        {
                            continue;
                        }

                        if (IsCloseButtonCandidate(button, closeText))
                        {
                            return button;
                        }

                        ElementBounds elementBounds = button.Bounds;
                        if (elementBounds?.Alignment == EnumDialogArea.RightFixed)
                        {
                            double candidateX = elementBounds.fixedX;
                            if (candidateX > fallbackX)
                            {
                                fallbackX = candidateX;
                                fallback = button;
                            }
                        }
                    }
                }

                if (fallback != null)
                {
                    return fallback;
                }
            }

            return null;
        }

        private static bool IsCloseButtonCandidate(GuiElementTextButton button, string closeText)
        {
            if (button == null || button == trackedCreateButton)
            {
                return false;
            }

            ElementBounds bounds = button.Bounds;
            if (bounds == null || bounds.Alignment != EnumDialogArea.RightFixed)
            {
                return false;
            }

            string text = button.Text?.Trim();
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(closeText))
            {
                return false;
            }

            return string.Equals(text, closeText, StringComparison.Ordinal);
        }

        private static double GetListHeight(GuiDialogHandbook dialog)
        {
            if (dialog == null || ListHeightField == null)
            {
                return 0.0;
            }

            try
            {
                object value = ListHeightField.GetValue(dialog);
                if (value is double doubleValue)
                {
                    return doubleValue;
                }

                if (value is float floatValue)
                {
                    return floatValue;
                }
            }
            catch
            {
                // Ignore reflection errors and fall back to zero.
            }

            return 0.0;
        }

        private static void UpdateScrollArea(GuiComposer overviewGui, double listHeight)
        {
            if (overviewGui == null)
            {
                return;
            }

            GuiElementFlatList flatList = overviewGui.GetFlatList("stacklist");
            if (flatList == null)
            {
                return;
            }

            flatList.CalcTotalHeight();
            overviewGui.GetScrollbar("scrollbar")?.SetHeights((float)listHeight, (float)flatList.insideBounds.fixedHeight);
        }
    }
}
