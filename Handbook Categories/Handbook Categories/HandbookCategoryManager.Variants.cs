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
        private readonly struct StoneVariantInfo
        {
            internal StoneVariantInfo(string value, string normalizedValue)
            {
                Value = value;
                NormalizedValue = normalizedValue;
            }

            internal string Value { get; }

            internal string NormalizedValue { get; }

            internal bool HasValue => !string.IsNullOrEmpty(NormalizedValue) || !string.IsNullOrEmpty(Value);
        }

        private readonly struct CeramicVariantInfo
        {
            internal CeramicVariantInfo(string rawValue, string canonicalValue, string normalizedValue, string displayName)
            {
                RawValue = rawValue;
                CanonicalValue = canonicalValue;
                NormalizedValue = normalizedValue;
                DisplayName = displayName;
            }

            internal string RawValue { get; }

            internal string CanonicalValue { get; }

            internal string NormalizedValue { get; }

            internal string DisplayName { get; }

            internal bool HasValue => !string.IsNullOrEmpty(NormalizedValue);
        }

        private readonly struct StonePageReportEntry
        {
            internal StonePageReportEntry(string stoneCode, string stoneDisplayName, string pageTitle, string itemCode, string pageCode)
            {
                StoneCode = stoneCode;
                StoneDisplayName = stoneDisplayName;
                PageTitle = pageTitle;
                ItemCode = itemCode;
                PageCode = pageCode;
            }

            internal string StoneCode { get; }

            internal string StoneDisplayName { get; }

            internal string PageTitle { get; }

            internal string ItemCode { get; }

            internal string PageCode { get; }
        }

        private readonly struct WoodVariantInfo
        {
            internal WoodVariantInfo(string variantKey, string variantValue, string normalizedValue)
            {
                VariantKey = variantKey;
                VariantValue = variantValue;
                NormalizedValue = normalizedValue;
            }

            internal string VariantKey { get; }

            internal string VariantValue { get; }

            internal string NormalizedValue { get; }

            internal bool HasValue => !string.IsNullOrEmpty(NormalizedValue);
        }

        private readonly struct WoodPageReportEntry
        {
            internal WoodPageReportEntry(string woodCode, string pageTitle, string itemCode, string pageCode)
            {
                WoodCode = woodCode;
                PageTitle = pageTitle;
                ItemCode = itemCode;
                PageCode = pageCode;
            }

            internal string WoodCode { get; }

            internal string PageTitle { get; }

            internal string ItemCode { get; }

            internal string PageCode { get; }
        }

        private sealed class WoodVariantGroupBuilder
        {
            private readonly HashSet<GuiHandbookPage> uniqueMembers = new();

            internal WoodVariantGroupBuilder(string displayName, string normalizedName, string sanitizedName)
            {
                DisplayName = displayName;
                NormalizedName = normalizedName;
                SanitizedName = sanitizedName;
            }

            internal string DisplayName { get; private set; }

            internal string NormalizedName { get; }

            internal string SanitizedName { get; private set; }

            internal List<GuiHandbookItemStackPage> Members { get; } = new();

            internal int SortHint { get; private set; } = int.MaxValue;

            internal void UpdateDisplayName(string displayName)
            {
                if (!string.IsNullOrEmpty(displayName))
                {
                    DisplayName = displayName;
                }
            }

            internal void UpdateSanitizedName(string sanitizedName)
            {
                if (!string.IsNullOrEmpty(sanitizedName))
                {
                    SanitizedName = sanitizedName;
                }
            }

            internal bool TryAddMember(GuiHandbookItemStackPage page)
            {
                if (page == null)
                {
                    return false;
                }

                if (!uniqueMembers.Add(page))
                {
                    return false;
                }

                Members.Add(page);

                if (page.PageNumber < SortHint)
                {
                    SortHint = page.PageNumber;
                }

                return true;
            }
        }

        private sealed class StoneVariantGroupBuilder
        {
            private readonly HashSet<GuiHandbookPage> uniqueMembers = new();

            internal StoneVariantGroupBuilder(string displayName, string normalizedName, string sanitizedName)
            {
                DisplayName = displayName;
                NormalizedName = normalizedName;
                SanitizedName = sanitizedName;
            }

            internal string DisplayName { get; private set; }

            internal string NormalizedName { get; }

            internal string SanitizedName { get; private set; }

            internal List<GuiHandbookItemStackPage> Members { get; } = new();

            internal int SortHint { get; private set; } = int.MaxValue;

            internal void UpdateDisplayName(string displayName)
            {
                if (!string.IsNullOrEmpty(displayName))
                {
                    DisplayName = displayName;
                }
            }

            internal void UpdateSanitizedName(string sanitizedName)
            {
                if (!string.IsNullOrEmpty(sanitizedName))
                {
                    SanitizedName = sanitizedName;
                }
            }

            internal bool TryAddMember(GuiHandbookItemStackPage page)
            {
                if (page == null)
                {
                    return false;
                }

                if (!uniqueMembers.Add(page))
                {
                    return false;
                }

                Members.Add(page);

                if (page.PageNumber < SortHint)
                {
                    SortHint = page.PageNumber;
                }

                return true;
            }
        }

        private sealed class CeramicVariantGroupBuilder
        {
            private readonly HashSet<GuiHandbookPage> uniqueMembers = new();

            internal CeramicVariantGroupBuilder(string displayName, string normalizedName, string sanitizedName)
            {
                DisplayName = displayName;
                NormalizedName = normalizedName;
                SanitizedName = sanitizedName;
            }

            internal string DisplayName { get; private set; }

            internal string NormalizedName { get; }

            internal string SanitizedName { get; private set; }

            internal List<GuiHandbookItemStackPage> Members { get; } = new();

            internal int SortHint { get; private set; } = int.MaxValue;

            internal void UpdateDisplayName(string displayName)
            {
                if (!string.IsNullOrEmpty(displayName))
                {
                    DisplayName = displayName;
                }
            }

            internal void UpdateSanitizedName(string sanitizedName)
            {
                if (!string.IsNullOrEmpty(sanitizedName))
                {
                    SanitizedName = sanitizedName;
                }
            }

            internal bool TryAddMember(GuiHandbookItemStackPage page)
            {
                if (page == null)
                {
                    return false;
                }

                if (!uniqueMembers.Add(page))
                {
                    return false;
                }

                Members.Add(page);

                if (page.PageNumber < SortHint)
                {
                    SortHint = page.PageNumber;
                }

                return true;
            }
        }

        private sealed class VariantGroupCreationInfo
        {
            internal VariantGroupCreationInfo(
                string displayName,
                string sanitizedName,
                List<GuiHandbookItemStackPage> members,
                int sortHint,
                string hiddenCodePrefix,
                string pageCodePrefix,
                string stableKey = null)
            {
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? DefaultGroupName : displayName;
                SanitizedName = string.IsNullOrWhiteSpace(sanitizedName) ? DefaultGroupName.ToLowerInvariant() : sanitizedName;
                Members = members ?? new List<GuiHandbookItemStackPage>();
                SortHint = sortHint;
                HiddenCodePrefix = hiddenCodePrefix;
                PageCodePrefix = pageCodePrefix;
                StableKey = stableKey;
            }

            internal string DisplayName { get; }

            internal string SanitizedName { get; }

            internal List<GuiHandbookItemStackPage> Members { get; }

            internal int SortHint { get; }

            internal string HiddenCodePrefix { get; }

            internal string PageCodePrefix { get; }

            internal string StableKey { get; }
        }

        private static void UpdateWoodVariantPageVisibility(IEnumerable<GuiHandbookPage> pages)
        {
            EnsureWoodVariantsLoaded();
            EnsureStoneVariantsLoaded();
            EnsureCeramicVariantsLoaded();

            woodVariantGroupsByKey.Clear();
            woodVariantGroupAliases.Clear();
            stoneVariantGroupsByKey.Clear();
            stoneVariantGroupAliases.Clear();
            ceramicVariantGroupsByKey.Clear();
            ceramicVariantGroupAliases.Clear();

            if (pages != null)
            {
                foreach (GuiHandbookPage page in pages)
                {
                    if (page is not GuiHandbookItemStackPage stackPage || page.IsDuplicate)
                    {
                        continue;
                    }

                    CollectStoneVariantEntry(stackPage);
                    CollectCeramicVariantEntry(stackPage);

                    if (!TryGetWoodVariantInfo(stackPage.Stack, out WoodVariantInfo info) || !info.HasValue)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(info.NormalizedValue) && !woodVariantDisplayNameByCode.ContainsKey(info.NormalizedValue))
                    {
                        woodVariantDisplayNameByCode[info.NormalizedValue] = BuildWoodVariantDisplayName(info.VariantValue);
                    }

                    string itemCode = GetItemCodeForStack(stackPage.Stack);
                    string pageCode = GetEffectivePageCode(stackPage);
                    if (ShouldIgnoreWoodVariantEntry(itemCode, pageCode))
                    {
                        continue;
                    }

                    string pageTitle = GetWoodVariantReportTitle(stackPage);

                    RegisterWoodVariantGroupCandidate(stackPage, info, pageTitle);
                }
            }
        }

        private static void CollectStoneVariantEntry(GuiHandbookItemStackPage page)
        {
            if (page?.Stack == null)
            {
                return;
            }

            if (IsToolCollectible(page.Stack))
            {
                return;
            }

            if (!TryGetStoneVariantInfo(page.Stack, out StoneVariantInfo info) || !info.HasValue)
            {
                return;
            }

            string normalized = info.NormalizedValue;
            if (string.IsNullOrEmpty(normalized) && !string.IsNullOrEmpty(info.Value))
            {
                normalized = NormalizeStoneName(info.Value);
            }

            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            if (!stoneVariantDisplayNameByCode.ContainsKey(normalized))
            {
                string displayName = BuildStoneVariantDisplayName(info.Value) ?? BuildStoneVariantDisplayName(normalized);
                if (!string.IsNullOrEmpty(displayName))
                {
                    stoneVariantDisplayNameByCode[normalized] = displayName;
                }
            }

            string itemCode = GetItemCodeForStack(page.Stack);
            string pageCode = GetEffectivePageCode(page);
            if (ShouldIgnoreStoneVariantEntry(itemCode, pageCode))
            {
                return;
            }

            string pageTitle = GetWoodVariantReportTitle(page);
            string display = GetStoneVariantDisplayName(normalized);

            RegisterStoneVariantGroupCandidate(page, info, pageTitle, display);
        }

        private static void CollectCeramicVariantEntry(GuiHandbookItemStackPage page)
        {
            if (page?.Stack == null)
            {
                return;
            }

            if (!TryGetCeramicVariantInfo(page.Stack, out CeramicVariantInfo info) || !info.HasValue)
            {
                return;
            }

            string itemCode = GetItemCodeForStack(page.Stack);
            string pageCode = GetEffectivePageCode(page);
            if (ShouldIgnoreCeramicVariantEntry(itemCode, pageCode))
            {
                return;
            }

            string pageTitle = GetWoodVariantReportTitle(page);
            RegisterCeramicVariantGroupCandidate(page, info, pageTitle);
        }

        private static bool ShouldIgnoreWoodVariantEntry(string itemCode, string pageCode)
        {
            if (HasIgnoredWoodVariantPrefix(itemCode))
            {
                return true;
            }

            if (HasIgnoredWoodVariantPrefix(pageCode))
            {
                return true;
            }

            string normalizedPageCode = NormalizePageCode(pageCode);
            if (!string.IsNullOrEmpty(normalizedPageCode))
            {
                string codename = ExtractCodenameFromPageCode(normalizedPageCode);
                if (HasIgnoredWoodVariantPrefix(codename))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasIgnoredWoodVariantPrefix(string value)
        {
            return HasIgnoredVariantPrefix(value, woodVariantIgnoredPrefixes);
        }

        private static bool ShouldIgnoreStoneVariantEntry(string itemCode, string pageCode)
        {
            if (HasIgnoredStoneVariantPrefix(itemCode))
            {
                return true;
            }

            if (HasIgnoredStoneVariantPrefix(pageCode))
            {
                return true;
            }

            string normalizedPageCode = NormalizePageCode(pageCode);
            if (!string.IsNullOrEmpty(normalizedPageCode))
            {
                string codename = ExtractCodenameFromPageCode(normalizedPageCode);
                if (HasIgnoredStoneVariantPrefix(codename))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasIgnoredStoneVariantPrefix(string value)
        {
            return HasIgnoredVariantPrefix(value, stoneVariantIgnoredPrefixes);
        }

        private static bool ShouldIgnoreCeramicVariantEntry(string itemCode, string pageCode)
        {
            if (HasIgnoredCeramicVariantPrefix(itemCode))
            {
                return true;
            }

            if (HasIgnoredCeramicVariantPrefix(pageCode))
            {
                return true;
            }

            string normalizedPageCode = NormalizePageCode(pageCode);
            if (!string.IsNullOrEmpty(normalizedPageCode))
            {
                string codename = ExtractCodenameFromPageCode(normalizedPageCode);
                if (HasIgnoredCeramicVariantPrefix(codename))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasIgnoredCeramicVariantPrefix(string value)
        {
            return HasIgnoredVariantPrefix(value, ceramicVariantIgnoredPrefixes);
        }

        private static bool IsToolCollectible(ItemStack stack)
        {
            CollectibleObject collectible = stack?.Collectible;
            if (collectible == null)
            {
                return false;
            }

            EnumTool? tool = collectible.Tool;
            return tool.HasValue;
        }

        private static bool HasIgnoredVariantPrefix(string value, string[] prefixes)
        {
            if (string.IsNullOrWhiteSpace(value) || prefixes == null || prefixes.Length == 0)
            {
                return false;
            }

            string trimmed = value.Trim();

            if (StartsWithIgnoredPrefix(trimmed, prefixes))
            {
                return true;
            }

            int colonIndex = trimmed.IndexOf(':');
            if (colonIndex >= 0 && colonIndex < trimmed.Length - 1)
            {
                string withoutDomain = trimmed.Substring(colonIndex + 1).TrimStart();
                if (StartsWithIgnoredPrefix(withoutDomain, prefixes))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool StartsWithIgnoredPrefix(string value, string[] prefixes)
        {
            if (string.IsNullOrEmpty(value) || prefixes == null)
            {
                return false;
            }

            foreach (string prefix in prefixes)
            {
                if (!string.IsNullOrEmpty(prefix) && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RegisterWoodVariantGroupCandidate(
            GuiHandbookItemStackPage page,
            WoodVariantInfo info,
            string pageTitle)
        {
            if (page == null || !info.HasValue)
            {
                return;
            }

            string woodDisplayName = null;
            if (!string.IsNullOrEmpty(info.NormalizedValue))
            {
                woodVariantDisplayNameByCode.TryGetValue(info.NormalizedValue, out woodDisplayName);
            }

            woodDisplayName ??= BuildWoodVariantDisplayName(info.VariantValue);

            string baseTitle = ExtractVariantGroupBaseName(pageTitle, woodDisplayName, woodVariantTrailingDescriptors, IsWoodVariantValue);
            if (string.IsNullOrWhiteSpace(baseTitle))
            {
                return;
            }

            string aliasKey = GetVariantGroupAlias(page);
            string normalizedName = NormalizeTitle(baseTitle);

            if (!string.IsNullOrEmpty(aliasKey)
                && woodVariantGroupAliases.TryGetValue(aliasKey, out string existingGroupKey)
                && !string.IsNullOrEmpty(existingGroupKey))
            {
                normalizedName = existingGroupKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                normalizedName = aliasKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                return;
            }

            string displayName = FormatWoodGroupDisplayName(baseTitle);
            if (string.IsNullOrEmpty(displayName))
            {
                return;
            }

            string sanitized = Sanitize(displayName);
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = Sanitize(baseTitle);
            }

            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "woodvariant";
            }

            if (!woodVariantGroupsByKey.TryGetValue(normalizedName, out WoodVariantGroupBuilder builder))
            {
                builder = new WoodVariantGroupBuilder(displayName, normalizedName, sanitized);
                woodVariantGroupsByKey[normalizedName] = builder;
            }
            else
            {
                builder.UpdateDisplayName(displayName);
                builder.UpdateSanitizedName(sanitized);
            }

            builder.TryAddMember(page);

            if (!string.IsNullOrEmpty(aliasKey))
            {
                woodVariantGroupAliases[aliasKey] = builder.NormalizedName;
            }
        }

        private static void RegisterStoneVariantGroupCandidate(
            GuiHandbookItemStackPage page,
            StoneVariantInfo info,
            string pageTitle,
            string stoneDisplayName)
        {
            if (page == null || !info.HasValue)
            {
                return;
            }

            string displayName = stoneDisplayName;
            if (string.IsNullOrWhiteSpace(displayName))
            {
                if (!string.IsNullOrEmpty(info.NormalizedValue))
                {
                    displayName = GetStoneVariantDisplayName(info.NormalizedValue);
                }
                else if (!string.IsNullOrEmpty(info.Value))
                {
                    displayName = BuildStoneVariantDisplayName(info.Value);
                }
            }

            string baseTitle = ExtractVariantGroupBaseName(pageTitle, displayName, stoneVariantTrailingDescriptors, IsStoneVariantValue);
            if (string.IsNullOrWhiteSpace(baseTitle))
            {
                return;
            }

            string aliasKey = GetVariantGroupAlias(page);
            string normalizedName = NormalizeTitle(baseTitle);

            if (!string.IsNullOrEmpty(aliasKey)
                && stoneVariantGroupAliases.TryGetValue(aliasKey, out string existingGroupKey)
                && !string.IsNullOrEmpty(existingGroupKey))
            {
                normalizedName = existingGroupKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                normalizedName = aliasKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                return;
            }

            string formattedDisplayName = FormatStoneGroupDisplayName(baseTitle);
            if (string.IsNullOrEmpty(formattedDisplayName))
            {
                return;
            }

            string sanitized = Sanitize(formattedDisplayName);
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = Sanitize(baseTitle);
            }

            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "stonevariant";
            }

            if (!stoneVariantGroupsByKey.TryGetValue(normalizedName, out StoneVariantGroupBuilder builder))
            {
                builder = new StoneVariantGroupBuilder(formattedDisplayName, normalizedName, sanitized);
                stoneVariantGroupsByKey[normalizedName] = builder;
            }
            else
            {
                builder.UpdateDisplayName(formattedDisplayName);
                builder.UpdateSanitizedName(sanitized);
            }

            builder.TryAddMember(page);

            if (!string.IsNullOrEmpty(aliasKey))
            {
                stoneVariantGroupAliases[aliasKey] = builder.NormalizedName;
            }
        }

        private static void RegisterCeramicVariantGroupCandidate(
            GuiHandbookItemStackPage page,
            CeramicVariantInfo info,
            string pageTitle)
        {
            if (page == null || !info.HasValue)
            {
                return;
            }

            string variantDisplayName = string.IsNullOrWhiteSpace(info.DisplayName)
                ? GetCeramicVariantDisplayName(info.NormalizedValue)
                : info.DisplayName;

            string baseTitle = ExtractVariantGroupBaseName(pageTitle, variantDisplayName, ceramicVariantTrailingDescriptors, IsCeramicVariantValue);
            if (string.IsNullOrWhiteSpace(baseTitle))
            {
                baseTitle = pageTitle;
            }

            if (string.IsNullOrWhiteSpace(baseTitle))
            {
                return;
            }

            string aliasKey = GetVariantGroupAlias(page);
            string normalizedName = NormalizeTitle(baseTitle);

            if (!string.IsNullOrEmpty(aliasKey)
                && ceramicVariantGroupAliases.TryGetValue(aliasKey, out string existingGroupKey)
                && !string.IsNullOrEmpty(existingGroupKey))
            {
                normalizedName = existingGroupKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                normalizedName = aliasKey;
            }

            if (string.IsNullOrEmpty(normalizedName))
            {
                return;
            }

            string formattedDisplayName = FormatCeramicGroupDisplayName(baseTitle);
            if (string.IsNullOrEmpty(formattedDisplayName))
            {
                return;
            }

            string sanitized = Sanitize(formattedDisplayName);
            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = Sanitize(baseTitle);
            }

            if (string.IsNullOrEmpty(sanitized))
            {
                sanitized = "ceramicvariant";
            }

            if (!ceramicVariantGroupsByKey.TryGetValue(normalizedName, out CeramicVariantGroupBuilder builder))
            {
                builder = new CeramicVariantGroupBuilder(formattedDisplayName, normalizedName, sanitized);
                ceramicVariantGroupsByKey[normalizedName] = builder;
            }
            else
            {
                builder.UpdateDisplayName(formattedDisplayName);
                builder.UpdateSanitizedName(sanitized);
            }

            builder.TryAddMember(page);

            if (!string.IsNullOrEmpty(aliasKey))
            {
                ceramicVariantGroupAliases[aliasKey] = builder.NormalizedName;
            }
        }

        private static string GetVariantGroupAlias(GuiHandbookItemStackPage page)
        {
            if (page == null)
            {
                return string.Empty;
            }

            string alias = GetVariantGroupAlias(page.Stack);
            if (!string.IsNullOrEmpty(alias))
            {
                return alias;
            }

            string effectivePageCode = GetEffectivePageCode(page);
            string normalizedPageCode = NormalizePageCode(effectivePageCode);
            if (!string.IsNullOrEmpty(normalizedPageCode))
            {
                alias = GetVariantGroupAliasFromCode(normalizedPageCode);
                if (!string.IsNullOrEmpty(alias))
                {
                    return alias;
                }

                string codename = ExtractCodenameFromPageCode(normalizedPageCode);
                alias = GetVariantGroupAliasFromCode(codename);
                if (!string.IsNullOrEmpty(alias))
                {
                    return alias;
                }
            }

            return string.Empty;
        }

        private static string GetVariantGroupAlias(ItemStack stack)
        {
            CollectibleObject collectible = stack?.Collectible;
            AssetLocation code = collectible?.Code;
            if (code == null)
            {
                return string.Empty;
            }

            string path = code.Path;
            if (!string.IsNullOrWhiteSpace(path))
            {
                string alias = NormalizeVariantAlias(path);
                if (!string.IsNullOrEmpty(alias))
                {
                    return alias;
                }
            }

            return GetVariantGroupAliasFromCode(code.ToString());
        }

        private static string GetVariantGroupAliasFromCode(string code)
        {
            string path = ExtractVariantPathComponent(code);
            return NormalizeVariantAlias(path);
        }

        private static string ExtractVariantPathComponent(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string trimmed = value.Trim();
            int colonIndex = trimmed.IndexOf(':');
            if (colonIndex >= 0)
            {
                trimmed = colonIndex < trimmed.Length - 1
                    ? trimmed[(colonIndex + 1)..]
                    : string.Empty;
            }

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return string.Empty;
            }

            int attributeIndex = trimmed.IndexOf("-{", StringComparison.Ordinal);
            if (attributeIndex > 0)
            {
                trimmed = trimmed.Substring(0, attributeIndex);
            }

            return trimmed.Trim();
        }

        private static string NormalizeVariantAlias(string alias)
        {
            if (string.IsNullOrWhiteSpace(alias))
            {
                return string.Empty;
            }

            string prepared = ExtractVariantPathComponent(alias);
            string valueToUse = string.IsNullOrEmpty(prepared) ? alias : prepared;

            string trimmed = valueToUse.Trim().ToLowerInvariant();
            if (trimmed.Length == 0)
            {
                return string.Empty;
            }

            bool removed;
            do
            {
                removed = false;

                foreach (string prefix in variantAliasPrefixesToStrip)
                {
                    if (string.IsNullOrEmpty(prefix))
                    {
                        continue;
                    }

                    if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        string candidate = trimmed.Substring(prefix.Length).Trim();
                        if (!string.IsNullOrWhiteSpace(candidate))
                        {
                            trimmed = candidate;
                            removed = true;
                        }
                    }
                }
            }
            while (removed);

            return trimmed;
        }

        private static string ExtractVariantGroupBaseName(
            string pageTitle,
            string variantDisplayName,
            string[] trailingDescriptors = null,
            System.Func<string, bool> isVariantValue = null)
        {
            string trimmedTitle = string.IsNullOrWhiteSpace(pageTitle) ? string.Empty : pageTitle.Trim();
            if (string.IsNullOrEmpty(trimmedTitle))
            {
                return string.Empty;
            }

            string trimmedVariant = string.IsNullOrWhiteSpace(variantDisplayName) ? string.Empty : variantDisplayName.Trim();
            if (string.IsNullOrEmpty(trimmedVariant))
            {
                return FinalizeVariantGroupBaseName(trimmedTitle, trailingDescriptors, false, isVariantValue);
            }

            if (trimmedTitle.EndsWith(trimmedVariant, StringComparison.OrdinalIgnoreCase))
            {
                int removalStartIndex = trimmedTitle.Length - trimmedVariant.Length;
                string candidate = RemoveVariantAndConnectedWord(trimmedTitle, removalStartIndex, trimmedVariant.Length);
                string finalized = FinalizeVariantGroupBaseName(candidate, trailingDescriptors, true, isVariantValue);
                if (!string.IsNullOrEmpty(finalized))
                {
                    return finalized;
                }
            }

            int index = trimmedTitle.LastIndexOf(trimmedVariant, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                int endIndex = index + trimmedVariant.Length;
                bool leftSeparator = index == 0
                    || char.IsWhiteSpace(trimmedTitle[index - 1])
                    || trimmedTitle[index - 1] == '-'
                    || trimmedTitle[index - 1] == '('
                    || trimmedTitle[index - 1] == '['
                    || trimmedTitle[index - 1] == '{';
                bool rightSeparator = endIndex >= trimmedTitle.Length
                    || char.IsWhiteSpace(trimmedTitle[endIndex])
                    || trimmedTitle[endIndex] == ')'
                    || trimmedTitle[endIndex] == ']'
                    || trimmedTitle[endIndex] == '}'
                    || trimmedTitle[endIndex] == '-';

                if (leftSeparator && rightSeparator)
                {
                    string candidate = RemoveVariantAndConnectedWord(trimmedTitle, index, trimmedVariant.Length);
                    string finalized = FinalizeVariantGroupBaseName(candidate, trailingDescriptors, true, isVariantValue);
                    if (!string.IsNullOrEmpty(finalized))
                    {
                        return finalized;
                    }
                }
            }

            string normalizedVariant = NormalizeMaterialName(trimmedVariant);
            if (!string.IsNullOrEmpty(normalizedVariant))
            {
                string normalizedTitle = NormalizeMaterialNameWithIndexMap(trimmedTitle, out List<int> normalizedIndexMap);
                if (!string.IsNullOrEmpty(normalizedTitle)
                    && normalizedIndexMap != null
                    && normalizedIndexMap.Count >= normalizedTitle.Length + 1)
                {
                    int normalizedIndex = normalizedTitle.LastIndexOf(normalizedVariant, StringComparison.OrdinalIgnoreCase);
                    if (normalizedIndex >= 0 && normalizedIndex < normalizedIndexMap.Count - 1)
                    {
                        int normalizedEnd = normalizedIndex + normalizedVariant.Length;
                        if (normalizedEnd <= normalizedTitle.Length && normalizedEnd < normalizedIndexMap.Count)
                        {
                            int startIndex = normalizedIndexMap[normalizedIndex];
                            int endIndex = normalizedIndexMap[normalizedEnd];
                            if (startIndex >= 0 && endIndex >= startIndex && endIndex <= trimmedTitle.Length)
                            {
                                string candidate = RemoveVariantAndConnectedWord(trimmedTitle, startIndex, endIndex - startIndex);
                                string finalized = FinalizeVariantGroupBaseName(candidate, trailingDescriptors, true, isVariantValue);
                                if (!string.IsNullOrEmpty(finalized))
                                {
                                    return finalized;
                                }
                            }
                        }
                    }
                }
            }

            return FinalizeVariantGroupBaseName(trimmedTitle, trailingDescriptors, false, isVariantValue);
        }

        private static string FinalizeVariantGroupBaseName(
            string baseName,
            string[] trailingDescriptors,
            bool variantRemoved,
            System.Func<string, bool> isVariantValue)
        {
            string trimmed = string.IsNullOrWhiteSpace(baseName) ? string.Empty : TrimTrailingSeparators(baseName).Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return string.Empty;
            }

            string withoutTrailing = RemoveTrailingVariantDescriptors(trimmed, trailingDescriptors, variantRemoved, isVariantValue);
            if (string.IsNullOrWhiteSpace(withoutTrailing))
            {
                withoutTrailing = trimmed;
            }

            return CollapseSpaces(withoutTrailing);
        }

        private static string RemoveTrailingVariantDescriptors(
            string value,
            string[] descriptors,
            bool variantRemoved,
            System.Func<string, bool> isVariantValue)
        {
            if (string.IsNullOrWhiteSpace(value) || descriptors == null || descriptors.Length == 0)
            {
                return value;
            }

            string working = value;
            bool removed;

            do
            {
                removed = false;
                string trimmedWorking = TrimTrailingSeparators(working).TrimEnd();

                foreach (string descriptor in descriptors)
                {
                    if (string.IsNullOrWhiteSpace(descriptor))
                    {
                        continue;
                    }

                    string trimmedDescriptor = descriptor.Trim();
                    if (trimmedDescriptor.Length == 0 || trimmedDescriptor.Length > trimmedWorking.Length)
                    {
                        continue;
                    }

                    if (!trimmedWorking.EndsWith(trimmedDescriptor, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int descriptorStart = trimmedWorking.Length - trimmedDescriptor.Length;
                    if (descriptorStart <= 0)
                    {
                        continue;
                    }

                    char preceding = trimmedWorking[descriptorStart - 1];
                    if (!char.IsWhiteSpace(preceding) && !IsHyphen(preceding) && !IsOpeningBracket(preceding))
                    {
                        continue;
                    }

                    if (!variantRemoved && isVariantValue != null)
                    {
                        string precedingWord = ExtractTrailingWord(trimmedWorking, descriptorStart);
                        if (string.IsNullOrEmpty(precedingWord) || !isVariantValue(precedingWord))
                        {
                            continue;
                        }
                    }
                    else if (!variantRemoved && isVariantValue == null)
                    {
                        continue;
                    }

                    int removalStart = descriptorStart;
                    while (removalStart > 0 && char.IsWhiteSpace(trimmedWorking[removalStart - 1]))
                    {
                        removalStart--;
                    }

                    if (removalStart > 0 && IsHyphen(trimmedWorking[removalStart - 1]))
                    {
                        removalStart--;
                        while (removalStart > 0 && char.IsWhiteSpace(trimmedWorking[removalStart - 1]))
                        {
                            removalStart--;
                        }
                    }

                    string candidate = removalStart <= 0 ? string.Empty : trimmedWorking.Substring(0, removalStart);
                    string trimmedCandidate = TrimTrailingSeparators(candidate).Trim();
                    if (!string.IsNullOrEmpty(trimmedCandidate))
                    {
                        working = trimmedCandidate;
                        removed = true;
                    }

                    break;
                }

                if (!removed)
                {
                    working = TrimTrailingSeparators(working).Trim();
                }
            }
            while (removed);

            return working;
        }

        private static string ExtractTrailingWord(string value, int endIndex)
        {
            if (string.IsNullOrEmpty(value) || endIndex <= 0)
            {
                return string.Empty;
            }

            int index = endIndex - 1;
            while (index >= 0 && (char.IsWhiteSpace(value[index]) || IsClosingBracket(value[index]) || value[index] == ','))
            {
                index--;
            }

            if (index < 0)
            {
                return string.Empty;
            }

            int wordEnd = index + 1;

            while (index >= 0)
            {
                char ch = value[index];
                if (char.IsWhiteSpace(ch) || IsHyphen(ch) || IsOpeningBracket(ch) || IsClosingBracket(ch) || ch == ',')
                {
                    break;
                }

                index--;
            }

            int wordStart = index + 1;
            if (wordStart >= wordEnd)
            {
                return string.Empty;
            }

            string word = value.Substring(wordStart, wordEnd - wordStart);
            return string.IsNullOrWhiteSpace(word) ? string.Empty : word.Trim();
        }

        private static string TrimTrailingSeparators(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            int end = value.Length;
            while (end > 0)
            {
                char ch = value[end - 1];
                if (!char.IsWhiteSpace(ch) && ch != '-' && ch != '–' && ch != '—' && ch != '(' && ch != '[' && ch != '{')
                {
                    break;
                }

                end--;
            }

            return end <= 0 ? string.Empty : value.Substring(0, end);
        }

        private static string RemoveVariantAndConnectedWord(string source, int startIndex, int length)
        {
            if (string.IsNullOrEmpty(source) || length <= 0)
            {
                return source;
            }

            int originalStart = Math.Max(0, Math.Min(startIndex, source.Length));
            int originalEnd = Math.Max(originalStart, Math.Min(source.Length, startIndex + length));

            int adjustedStart = originalStart;
            int adjustedEnd = originalEnd;

            if (adjustedStart > 0 && IsHyphen(source[adjustedStart - 1]))
            {
                int wordStart = adjustedStart - 1;
                while (wordStart > 0)
                {
                    char preceding = source[wordStart - 1];
                    if (char.IsWhiteSpace(preceding) || IsOpeningBracket(preceding) || IsHyphen(preceding))
                    {
                        break;
                    }

                    wordStart--;
                }

                adjustedStart = wordStart;
            }

            if (adjustedEnd < source.Length && IsHyphen(source[adjustedEnd]))
            {
                int wordEnd = adjustedEnd + 1;
                while (wordEnd < source.Length)
                {
                    char following = source[wordEnd];
                    if (char.IsWhiteSpace(following) || IsClosingBracket(following) || IsHyphen(following))
                    {
                        break;
                    }

                    wordEnd++;
                }

                adjustedEnd = wordEnd;
            }

            if (adjustedEnd <= adjustedStart)
            {
                return source;
            }

            return source.Remove(adjustedStart, adjustedEnd - adjustedStart);
        }

        private static bool IsHyphen(char ch)
        {
            return ch == '-' || ch == '–' || ch == '—';
        }

        private static bool IsOpeningBracket(char ch)
        {
            return ch == '(' || ch == '[' || ch == '{';
        }

        private static bool IsClosingBracket(char ch)
        {
            return ch == ')' || ch == ']' || ch == '}';
        }

        private static string CollapseSpaces(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            StringBuilder builder = new(value.Length);
            bool previousWasSpace = false;

            foreach (char ch in value)
            {
                if (char.IsWhiteSpace(ch))
                {
                    if (!previousWasSpace)
                    {
                        builder.Append(' ');
                        previousWasSpace = true;
                    }
                }
                else
                {
                    builder.Append(ch);
                    previousWasSpace = false;
                }
            }

            return builder.ToString().Trim();
        }

        private static string FormatWoodGroupDisplayName(string baseName)
        {
            string collapsed = CollapseSpaces(baseName);
            if (string.IsNullOrEmpty(collapsed))
            {
                return string.Empty;
            }

            if (char.IsLetter(collapsed[0]))
            {
                if (collapsed.Length == 1)
                {
                    return collapsed.ToUpperInvariant();
                }

                char first = char.ToUpper(collapsed[0], CultureInfo.InvariantCulture);
                return first + collapsed.Substring(1);
            }

            return collapsed;
        }

        private static string FormatStoneGroupDisplayName(string baseName)
        {
            string collapsed = CollapseSpaces(baseName);
            if (string.IsNullOrEmpty(collapsed))
            {
                return string.Empty;
            }

            string trimmed = collapsed.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return string.Empty;
            }

            if (trimmed.Length == 1)
            {
                return trimmed.ToUpperInvariant();
            }

            char first = trimmed[0];
            char upper = char.ToUpper(first, CultureInfo.InvariantCulture);
            return upper + trimmed.Substring(1);
        }

        private static string FormatCeramicGroupDisplayName(string baseName)
        {
            string collapsed = CollapseSpaces(baseName);
            if (string.IsNullOrEmpty(collapsed))
            {
                return string.Empty;
            }

            string trimmed = collapsed.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return string.Empty;
            }

            string replaced;
            if (trimmed.StartsWith("Ceramic", StringComparison.OrdinalIgnoreCase))
            {
                replaced = trimmed;
            }
            else if (trimmed.StartsWith("Clay", StringComparison.OrdinalIgnoreCase))
            {
                replaced = string.Concat("Ceramic", trimmed.AsSpan(4));
            }
            else
            {
                replaced = string.Concat("Ceramic ", trimmed);
            }

            string lower = replaced.ToLowerInvariant();
            if (lower.Length == 0)
            {
                return string.Empty;
            }

            if (lower.Length == 1)
            {
                return lower.ToUpperInvariant();
            }

            char first = char.ToUpper(lower[0], CultureInfo.InvariantCulture);
            return first + lower[1..];
        }

        private static bool TryGetWoodVariantInfo(ItemStack stack, out WoodVariantInfo info)
        {
            if (stack?.Collectible == null)
            {
                info = default;
                return false;
            }

            EnsureWoodVariantsLoaded();

            CollectibleObject collectible = stack.Collectible;
            HashSet<string> attributeWoodVariants = LoadWoodVariantGroupNames(collectible);
            RelaxedReadOnlyDictionary<string, string> variants = collectible.Variant;

            if (variants != null)
            {
                string explicitWood = variants["wood"];
                if (!string.IsNullOrEmpty(explicitWood))
                {
                    RememberWoodVariantDisplayName(explicitWood);
                    info = new WoodVariantInfo("wood", explicitWood, NormalizeWoodName(explicitWood));
                    return info.HasValue;
                }

                string typeVariant = variants["type"];
                if (!string.IsNullOrEmpty(typeVariant))
                {
                    string normalizedType = NormalizeWoodName(typeVariant);
                    bool matchesWoodGroup = ContainsWoodVariant(attributeWoodVariants, normalizedType);

                    if (IsWoodVariantValue(typeVariant) || matchesWoodGroup)
                    {
                        RememberWoodVariantDisplayName(typeVariant);
                        info = new WoodVariantInfo("type", typeVariant, normalizedType);
                        return info.HasValue;
                    }
                }

                foreach (KeyValuePair<string, string> entry in variants)
                {
                    string key = entry.Key;
                    string value = entry.Value;
                    if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
                    {
                        continue;
                    }

                    string normalized = NormalizeWoodName(value);
                    bool keyIndicatesWood = key.IndexOf("wood", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (keyIndicatesWood || ContainsWoodVariant(attributeWoodVariants, normalized) || IsWoodVariantValue(value))
                    {
                        RememberWoodVariantDisplayName(value);
                        info = new WoodVariantInfo(key, value, normalized);
                        return info.HasValue;
                    }
                }
            }

            string codePath = collectible.Code?.Path;
            string woodFromCode = FindWoodNameInCode(codePath);
            if (!string.IsNullOrEmpty(woodFromCode))
            {
                RegisterKnownWoodName(woodFromCode);
                info = new WoodVariantInfo(null, woodFromCode, NormalizeWoodName(woodFromCode));
                return info.HasValue;
            }

            string pageCode = GuiHandbookItemStackPage.PageCodeForStack(stack);
            woodFromCode = FindWoodNameInCode(pageCode);
            if (!string.IsNullOrEmpty(woodFromCode))
            {
                RegisterKnownWoodName(woodFromCode);
                info = new WoodVariantInfo(null, woodFromCode, NormalizeWoodName(woodFromCode));
                return info.HasValue;
            }

            info = default;
            return false;
        }

        private static HashSet<string> LoadWoodVariantGroupNames(CollectibleObject collectible)
        {
            JsonObject attributes = collectible?.Attributes;
            if (attributes == null)
            {
                return null;
            }

            JsonObject variantGroupsObject;
            try
            {
                variantGroupsObject = attributes["variantGroups"];
            }
            catch
            {
                return null;
            }

            if (variantGroupsObject == null || variantGroupsObject.Token == null || !variantGroupsObject.Token.HasValues)
            {
                return null;
            }

            Dictionary<string, string[]> variantGroups;
            try
            {
                variantGroups = variantGroupsObject.AsObject<Dictionary<string, string[]>>();
            }
            catch
            {
                return null;
            }

            if (variantGroups == null || variantGroups.Count == 0)
            {
                return null;
            }

            HashSet<string> woodVariants = null;

            foreach (KeyValuePair<string, string[]> group in variantGroups)
            {
                if (!IsWoodVariantGroupKey(group.Key))
                {
                    continue;
                }

                string[] values = group.Value;
                if (values == null || values.Length == 0)
                {
                    continue;
                }

                woodVariants ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string value in values)
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    RememberWoodVariantDisplayName(value);

                    string normalized = NormalizeWoodName(value);
                    if (!string.IsNullOrEmpty(normalized))
                    {
                        woodVariants.Add(normalized);
                    }
                }
            }

            return woodVariants;
        }

        private static bool ContainsWoodVariant(HashSet<string> attributeWoodVariants, string normalizedVariant)
        {
            return attributeWoodVariants != null
                && !string.IsNullOrEmpty(normalizedVariant)
                && attributeWoodVariants.Contains(normalizedVariant);
        }

        private static bool IsWoodVariantGroupKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            return key.IndexOf("wood", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf("timber", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string FindWoodNameInCode(string code)
        {
            if (string.IsNullOrEmpty(code) || knownWoodVariantNames.Count == 0)
            {
                return null;
            }

            foreach (string wood in knownWoodVariantNames)
            {
                if (CodeContainsWoodToken(code, wood))
                {
                    return wood;
                }
            }

            return null;
        }

        private static bool CodeContainsWoodToken(string value, string wood)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(wood))
            {
                return false;
            }

            foreach (string token in EnumerateCodeTokens(value))
            {
                if (token.Equals(wood, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<string> EnumerateCodeTokens(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                yield break;
            }

            int start = -1;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (start == -1)
                    {
                        start = i;
                    }

                    continue;
                }

                if (start != -1)
                {
                    yield return value.Substring(start, i - start);
                    start = -1;
                }
            }

            if (start != -1)
            {
                yield return value.Substring(start);
            }
        }

        private static void EnsureWoodVariantsLoaded()
        {
            if (woodVariantsLoaded)
            {
                return;
            }

            woodVariantsLoaded = true;

            if (capi?.Assets == null)
            {
                capi?.Logger?.Warning("[Handbook Categories] DIAG: EnsureWoodVariantsLoaded - capi.Assets is null, wood names NOT loaded");
                RegisterFallbackWoodVariants();
                return;
            }

            try
            {
                IAsset asset = capi.Assets.TryGet(WoodWorldPropertyCode);
                if (asset == null)
                {
                    capi.Logger?.Warning("[Handbook Categories] DIAG: EnsureWoodVariantsLoaded - asset {0} not found", WoodWorldPropertyCode);
                    RegisterFallbackWoodVariants();
                    return;
                }

                StandardWorldProperty property = asset.ToObject<StandardWorldProperty>();
                if (property?.Variants == null)
                {
                    capi.Logger?.Warning("[Handbook Categories] DIAG: EnsureWoodVariantsLoaded - property or variants is null");
                    RegisterFallbackWoodVariants();
                    return;
                }

                foreach (WorldPropertyVariant variant in property.Variants)
                {
                    string name = variant?.Code?.Path;
                    if (!string.IsNullOrEmpty(name))
                    {
                        RegisterKnownWoodName(name);
                    }
                }

                capi.Logger?.Debug("[Handbook Categories] DIAG: EnsureWoodVariantsLoaded - loaded {0} wood names: {1}", knownWoodVariantNames.Count, string.Join(", ", knownWoodVariantNames));
            }
            catch (Exception ex)
            {
                capi?.Logger?.Warning("[Handbook Categories] Failed to load wood world property {0}: {1}", WoodWorldPropertyCode, ex);
            }
            finally
            {
                RegisterFallbackWoodVariants();
            }
        }

        private static void RegisterFallbackWoodVariants()
        {
            if (woodVariantFallbacks == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> entry in woodVariantFallbacks)
            {
                string code = entry.Key;
                string displayName = entry.Value;

                if (string.IsNullOrEmpty(code))
                {
                    continue;
                }

                string normalized = NormalizeWoodName(code);
                if (string.IsNullOrEmpty(normalized))
                {
                    continue;
                }

                knownWoodVariantNames.Add(normalized);

                if (!string.IsNullOrEmpty(displayName))
                {
                    woodVariantDisplayNameByCode[normalized] = displayName;
                }
            }
        }

        private static void RegisterKnownWoodName(string woodName)
        {
            string normalized = NormalizeWoodName(woodName);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            bool added = knownWoodVariantNames.Add(normalized);
            string displayName = BuildWoodVariantDisplayName(woodName);

            if (!string.IsNullOrEmpty(displayName))
            {
                if (!woodVariantDisplayNameByCode.TryGetValue(normalized, out string existing) || !IsMoreReadableName(existing, displayName))
                {
                    woodVariantDisplayNameByCode[normalized] = displayName;
                }
            }
            else if (added && !woodVariantDisplayNameByCode.ContainsKey(normalized))
            {
                woodVariantDisplayNameByCode[normalized] = BuildWoodVariantDisplayName(normalized);
            }
        }

        private static void RememberWoodVariantDisplayName(string woodName)
        {
            string normalized = NormalizeWoodName(woodName);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            string displayName = BuildWoodVariantDisplayName(woodName);
            if (!string.IsNullOrEmpty(displayName)
                && (!woodVariantDisplayNameByCode.TryGetValue(normalized, out string existing)
                    || !IsMoreReadableName(existing, displayName)))
            {
                woodVariantDisplayNameByCode[normalized] = displayName;
            }
        }

        private static string NormalizeWoodName(string woodName)
        {
            return NormalizeMaterialName(woodName);
        }

        private static string BuildWoodVariantDisplayName(string woodName)
        {
            if (string.IsNullOrWhiteSpace(woodName))
            {
                return null;
            }

            string trimmed = woodName.Trim();
            string spaced = trimmed.Replace('_', ' ').Replace('-', ' ');
            string lower = spaced.ToLowerInvariant();
            string titleCase = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower);

            return string.IsNullOrWhiteSpace(titleCase) ? trimmed : titleCase;
        }

        private static bool IsWoodVariantValue(string value)
        {
            string normalized = NormalizeWoodName(value);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (knownWoodVariantNames.Count == 0)
            {
                return true;
            }

            return knownWoodVariantNames.Contains(normalized);
        }

        private static void EnsureStoneVariantsLoaded()
        {
            if (stoneVariantsLoaded)
            {
                return;
            }

            stoneVariantsLoaded = true;

            if (capi?.Assets == null)
            {
                RegisterFallbackStoneVariants();
                return;
            }

            try
            {
                IAsset asset = capi.Assets.TryGet(StoneWorldPropertyCode);
                if (asset == null)
                {
                    RegisterFallbackStoneVariants();
                    return;
                }

                StandardWorldProperty property = asset.ToObject<StandardWorldProperty>();
                if (property?.Variants == null)
                {
                    RegisterFallbackStoneVariants();
                    return;
                }

                foreach (WorldPropertyVariant variant in property.Variants)
                {
                    string name = variant?.Code?.Path;
                    if (!string.IsNullOrEmpty(name))
                    {
                        RegisterKnownStoneName(name);
                    }
                }
            }
            catch (Exception ex)
            {
                capi?.Logger?.Warning("[Handbook Categories] Failed to load stone world property {0}: {1}", StoneWorldPropertyCode, ex);
            }
            finally
            {
                RegisterFallbackStoneVariants();
            }
        }

        private static void RegisterFallbackStoneVariants()
        {
            if (compoundStoneVariantFallbacks == null)
            {
                return;
            }

            foreach (KeyValuePair<string, string> entry in compoundStoneVariantFallbacks)
            {
                string code = entry.Key;
                string displayName = entry.Value;

                if (string.IsNullOrEmpty(code))
                {
                    continue;
                }

                string normalized = NormalizeStoneName(code);
                if (string.IsNullOrEmpty(normalized))
                {
                    continue;
                }

                knownStoneVariantNames.Add(normalized);

                if (!string.IsNullOrEmpty(displayName))
                {
                    stoneVariantDisplayNameByCode[normalized] = displayName;
                }
            }
        }

        private static void RegisterKnownStoneName(string stoneName)
        {
            string normalized = NormalizeStoneName(stoneName);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            bool added = knownStoneVariantNames.Add(normalized);
            string displayName = BuildStoneVariantDisplayName(stoneName);

            if (!string.IsNullOrEmpty(displayName))
            {
                if (!stoneVariantDisplayNameByCode.TryGetValue(normalized, out string existing) || !IsMoreReadableName(existing, displayName))
                {
                    stoneVariantDisplayNameByCode[normalized] = displayName;
                }
            }
            else if (added && !stoneVariantDisplayNameByCode.ContainsKey(normalized))
            {
                stoneVariantDisplayNameByCode[normalized] = BuildStoneVariantDisplayName(normalized);
            }
        }

        private static bool IsMoreReadableName(string existingName, string newName)
        {
            if (string.IsNullOrEmpty(existingName))
            {
                return false;
            }

            if (string.IsNullOrEmpty(newName))
            {
                return true;
            }

            bool existingHasSeparators = existingName.Contains(' ') || existingName.Contains('-') || existingName.Contains('_');
            bool newHasSeparators = newName.Contains(' ') || newName.Contains('-') || newName.Contains('_');

            return existingHasSeparators && !newHasSeparators;
        }

        private static void EnsureCeramicVariantsLoaded()
        {
            if (ceramicVariantsLoaded)
            {
                return;
            }

            ceramicVariantsLoaded = true;

            foreach (string value in ceramicVariantColorMap.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string normalized = NormalizeCeramicName(value);
                if (string.IsNullOrEmpty(normalized))
                {
                    continue;
                }

                if (!ceramicVariantDisplayNameByCode.ContainsKey(normalized))
                {
                    ceramicVariantDisplayNameByCode[normalized] = BuildCeramicVariantDisplayName(value);
                }
            }
        }

        private static string NormalizeStoneName(string stoneName)
        {
            return NormalizeMaterialName(stoneName);
        }

        private static string NormalizeCeramicName(string ceramicName)
        {
            return NormalizeMaterialName(ceramicName);
        }

        private static string NormalizeMaterialName(string materialName)
        {
            return NormalizeMaterialNameWithIndexMap(materialName, out _);
        }

        private static string NormalizeMaterialNameWithIndexMap(string materialName, out List<int> normalizedIndexMap)
        {
            normalizedIndexMap = null;
            if (string.IsNullOrWhiteSpace(materialName))
            {
                return null;
            }

            string trimmed = materialName.Trim();
            if (trimmed.Length == 0)
            {
                normalizedIndexMap = new List<int> { 0 };
                return null;
            }

            string lower = trimmed.ToLowerInvariant();
            StringBuilder builder = new(lower.Length);
            normalizedIndexMap = new List<int>(lower.Length + 1);

            for (int i = 0; i < lower.Length; i++)
            {
                char ch = lower[i];
                if (char.IsWhiteSpace(ch) || ch == '-' || ch == '_')
                {
                    continue;
                }

                builder.Append(ch);
                normalizedIndexMap.Add(i);
            }

            normalizedIndexMap.Add(lower.Length);

            return builder.Length == 0 ? null : builder.ToString();
        }

        private static string BuildStoneVariantDisplayName(string stoneName)
        {
            if (string.IsNullOrWhiteSpace(stoneName))
            {
                return null;
            }

            string trimmed = stoneName.Trim();
            string spaced = trimmed.Replace('_', ' ').Replace('-', ' ');
            string lower = spaced.ToLowerInvariant();
            string titleCase = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower);

            return string.IsNullOrWhiteSpace(titleCase) ? trimmed : titleCase;
        }

        private static string BuildCeramicVariantDisplayName(string ceramicName)
        {
            if (string.IsNullOrWhiteSpace(ceramicName))
            {
                return null;
            }

            string trimmed = ceramicName.Trim();
            string spaced = trimmed.Replace('_', ' ').Replace('-', ' ');
            string lower = spaced.ToLowerInvariant();
            string titleCase = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower);

            return string.IsNullOrWhiteSpace(titleCase) ? trimmed : titleCase;
        }

        private static string GetStoneVariantDisplayName(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            if (stoneVariantDisplayNameByCode.TryGetValue(normalized, out string display) && !string.IsNullOrEmpty(display))
            {
                return display;
            }

            string fallback = BuildStoneVariantDisplayName(normalized);
            return string.IsNullOrEmpty(fallback) ? normalized : fallback;
        }

        private static string GetCeramicVariantDisplayName(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return string.Empty;
            }

            if (ceramicVariantDisplayNameByCode.TryGetValue(normalized, out string display) && !string.IsNullOrEmpty(display))
            {
                return display;
            }

            string fallback = BuildCeramicVariantDisplayName(normalized);
            if (!string.IsNullOrEmpty(fallback))
            {
                ceramicVariantDisplayNameByCode[normalized] = fallback;
                return fallback;
            }

            return normalized;
        }

        private static bool IsCeramicVariantValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (TryMapCeramicColor(value, out _))
            {
                return true;
            }

            string normalized = NormalizeCeramicName(value);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (ceramicVariantDisplayNameByCode.Count == 0)
            {
                return true;
            }

            return ceramicVariantDisplayNameByCode.ContainsKey(normalized);
        }

        private static bool IsStoneVariantValue(string value)
        {
            string normalized = NormalizeStoneName(value);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            if (knownStoneVariantNames.Count == 0)
            {
                return true;
            }

            return knownStoneVariantNames.Contains(normalized);
        }

        private static string GetCanonicalStoneVariantValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            string normalized = NormalizeStoneName(value);
            if (string.IsNullOrEmpty(normalized) || knownStoneVariantNames.Count == 0)
            {
                return value;
            }

            if (knownStoneVariantNames.Contains(normalized))
            {
                return normalized;
            }

            return TryGetKnownStoneVariantFromCompound(value, out string stone) ? stone : value;
        }

        private static bool TryGetKnownStoneVariantFromCompound(string value, out string stone)
        {
            stone = null;

            string normalized = NormalizeStoneName(value);
            if (string.IsNullOrEmpty(normalized) || knownStoneVariantNames.Count == 0)
            {
                return false;
            }

            foreach (string prefix in stoneVariantCompoundPrefixesToStrip)
            {
                string normalizedPrefix = NormalizeStoneName(prefix);
                if (string.IsNullOrEmpty(normalizedPrefix)
                    || normalized.Length <= normalizedPrefix.Length
                    || !normalized.StartsWith(normalizedPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string candidate = normalized.Substring(normalizedPrefix.Length);
                if (knownStoneVariantNames.Contains(candidate))
                {
                    stone = candidate;
                    return true;
                }
            }

            return false;
        }

        private static void ResetWoodVariantCache()
        {
            knownWoodVariantNames.Clear();
            woodVariantDisplayNameByCode.Clear();
            woodVariantGroupsByKey.Clear();
            woodVariantGroupAliases.Clear();
            woodVariantsLoaded = false;
        }

        private static void ResetStoneVariantCache()
        {
            knownStoneVariantNames.Clear();
            stoneVariantDisplayNameByCode.Clear();
            stoneVariantGroupsByKey.Clear();
            stoneVariantGroupAliases.Clear();
            stoneVariantsLoaded = false;
        }

        private static void ResetCeramicVariantCache()
        {
            ceramicVariantDisplayNameByCode.Clear();
            ceramicVariantGroupsByKey.Clear();
            ceramicVariantGroupAliases.Clear();
            ceramicVariantsLoaded = false;
        }

        private static bool TryGetStoneVariantInfo(ItemStack stack, out StoneVariantInfo info)
        {
            if (stack?.Collectible == null)
            {
                info = default;
                return false;
            }

            EnsureStoneVariantsLoaded();

            CollectibleObject collectible = stack.Collectible;

            string candidate = TryGetStoneVariantFromVariants(collectible.Variant);
            if (TryCreateStoneVariantInfo(candidate, out info))
            {
                return true;
            }

            if (collectible is Block block)
            {
                candidate = TryGetStoneVariantFromBlock(block, new HashSet<int>());
                if (TryCreateStoneVariantInfo(candidate, out info))
                {
                    return true;
                }
            }

            candidate = FindStoneNameInCode(collectible.Code?.Path);
            if (TryCreateStoneVariantInfo(candidate, out info))
            {
                return true;
            }

            string pageCode = GuiHandbookItemStackPage.PageCodeForStack(stack);
            candidate = FindStoneNameInCode(pageCode);
            if (TryCreateStoneVariantInfo(candidate, out info))
            {
                return true;
            }

            info = default;
            return false;
        }

        private static bool TryGetCeramicVariantInfo(ItemStack stack, out CeramicVariantInfo info)
        {
            info = default;

            if (stack?.Collectible is not Block block)
            {
                return false;
            }

            if (block.BlockMaterial != EnumBlockMaterial.Ceramic)
            {
                return false;
            }

            string candidate = TryGetCeramicVariantFromVariants(block.Variant);
            if (TryCreateCeramicVariantInfo(candidate, out info))
            {
                return true;
            }

            candidate = FindCeramicVariantInCode(block.Code?.Path);
            if (TryCreateCeramicVariantInfo(candidate, out info))
            {
                return true;
            }

            string pageCode = GuiHandbookItemStackPage.PageCodeForStack(stack);
            candidate = FindCeramicVariantInCode(pageCode);
            if (TryCreateCeramicVariantInfo(candidate, out info))
            {
                return true;
            }

            return false;
        }

        private static bool TryCreateStoneVariantInfo(string value, out StoneVariantInfo info)
        {
            if (string.IsNullOrEmpty(value))
            {
                info = default;
                return false;
            }

            string canonicalValue = GetCanonicalStoneVariantValue(value);
            RegisterKnownStoneName(canonicalValue);
            string normalized = NormalizeStoneName(canonicalValue);
            info = new StoneVariantInfo(canonicalValue, normalized);
            return info.HasValue;
        }

        private static string TryGetStoneVariantFromVariants(RelaxedReadOnlyDictionary<string, string> variants)
        {
            if (variants == null)
            {
                return null;
            }

            string value = GetVariantValue(variants, "rock");
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }

            value = GetVariantValue(variants, "rocktype");
            if (!string.IsNullOrEmpty(value))
            {
                return value;
            }

            foreach (KeyValuePair<string, string> entry in variants)
            {
                string key = entry.Key;
                string variantValue = entry.Value;

                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(variantValue))
                {
                    continue;
                }

                if (IsStoneKey(key) || IsStoneVariantValue(variantValue))
                {
                    return variantValue;
                }
            }

            return null;
        }

        private static string TryGetCeramicVariantFromVariants(RelaxedReadOnlyDictionary<string, string> variants)
        {
            if (variants == null)
            {
                return null;
            }

            foreach (KeyValuePair<string, string> entry in variants)
            {
                string variantValue = entry.Value;
                if (TryMapCeramicColor(variantValue, out string canonical))
                {
                    return canonical;
                }
            }

            return null;
        }

        private static string TryGetStoneVariantFromBlock(Block block, HashSet<int> visited)
        {
            if (block == null)
            {
                return null;
            }

            visited ??= new HashSet<int>();
            if (!visited.Add(block.BlockId))
            {
                return null;
            }

            string candidate = TryGetStoneVariantFromVariants(block.Variant);
            if (!string.IsNullOrEmpty(candidate))
            {
                return candidate;
            }

            candidate = FindStoneNameInCode(block.Code?.Path);
            if (!string.IsNullOrEmpty(candidate))
            {
                return candidate;
            }

            return null;
        }

        private static string FindCeramicVariantInCode(string code)
        {
            if (string.IsNullOrEmpty(code))
            {
                return null;
            }

            foreach (string token in EnumerateCodeTokens(code))
            {
                if (TryMapCeramicColor(token, out string canonical))
                {
                    return canonical;
                }
            }

            return null;
        }

        private static bool TryCreateCeramicVariantInfo(string value, out CeramicVariantInfo info)
        {
            if (!TryMapCeramicColor(value, out string canonical))
            {
                info = default;
                return false;
            }

            string normalized = NormalizeCeramicName(canonical);
            if (string.IsNullOrEmpty(normalized))
            {
                info = default;
                return false;
            }

            string displayName = GetCeramicVariantDisplayName(normalized);
            info = new CeramicVariantInfo(value, canonical, normalized, displayName);
            return info.HasValue;
        }

        private static bool TryMapCeramicColor(string value, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (!ceramicVariantColorMap.TryGetValue(trimmed, out canonical))
            {
                return false;
            }

            return !string.IsNullOrEmpty(canonical);
        }

        private static string FindStoneNameInCode(string code, string displayName = null)
        {
            if (string.IsNullOrEmpty(code) || knownStoneVariantNames.Count == 0)
            {
                return null;
            }

            foreach (string stone in knownStoneVariantNames.OrderByDescending(s => s.Length).ThenBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                if (CodeContainsStoneToken(code, stone))
                {
                    return stone;
                }
            }

            return null;
        }

        private static bool CodeContainsStoneToken(string value, string stone)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(stone))
            {
                return false;
            }

            List<string> tokens = EnumerateCodeTokens(value)
                .Where(token => !string.IsNullOrEmpty(token))
                .Select(token => token.ToLowerInvariant())
                .ToList();

            if (tokens.Count == 0)
            {
                return false;
            }

            string stoneLower = stone.ToLowerInvariant();

            for (int i = 0; i < tokens.Count; i++)
            {
                string token = tokens[i];
                if (token.Equals(stoneLower, StringComparison.Ordinal))
                {
                    return true;
                }

                if (IsCompoundStoneToken(token, stoneLower))
                {
                    return true;
                }

                if (token.Length >= stoneLower.Length)
                {
                    continue;
                }

                StringBuilder combined = new(token);
                for (int j = i + 1; j < tokens.Count && combined.Length < stoneLower.Length; j++)
                {
                    combined.Append(tokens[j]);
                    int length = combined.Length;

                    if (length == stoneLower.Length)
                    {
                        if (string.Equals(combined.ToString(), stoneLower, StringComparison.Ordinal))
                        {
                            return true;
                        }

                        break;
                    }

                    if (length > stoneLower.Length)
                    {
                        break;
                    }
                }
            }

            return false;
        }

        private static bool IsCompoundStoneToken(string token, string stoneLower)
        {
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(stoneLower))
            {
                return false;
            }

            foreach (string prefix in stoneVariantCompoundPrefixesToStrip)
            {
                string normalizedPrefix = NormalizeStoneName(prefix);
                if (!string.IsNullOrEmpty(normalizedPrefix)
                    && string.Equals(token, string.Concat(normalizedPrefix, stoneLower), StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string GetVariantValue(RelaxedReadOnlyDictionary<string, string> variants, string key)
        {
            if (variants == null || string.IsNullOrEmpty(key))
            {
                return null;
            }

            if (variants.TryGetValue(key, out string directValue) && !string.IsNullOrEmpty(directValue))
            {
                return directValue;
            }

            foreach (KeyValuePair<string, string> entry in variants)
            {
                if (!string.IsNullOrEmpty(entry.Key) && entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(entry.Value))
                {
                    return entry.Value;
                }
            }

            return null;
        }

        private static bool IsStoneKey(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            return key.IndexOf("rock", StringComparison.OrdinalIgnoreCase) >= 0
                || key.IndexOf("stone", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetWoodVariantReportTitle(GuiHandbookPage page)
        {
            string title = GetLocalizedPageTitle(page);
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }

            return string.IsNullOrWhiteSpace(page?.PageCode) ? string.Empty : page.PageCode.Trim();
        }

        private static string GetItemCodeForStack(ItemStack stack)
        {
            AssetLocation code = stack?.Collectible?.Code;
            if (code == null)
            {
                return string.Empty;
            }

            string shortCode = code.ToShortString();
            if (!string.IsNullOrWhiteSpace(shortCode))
            {
                return shortCode.Trim();
            }

            string fullCode = code.ToString();
            return string.IsNullOrWhiteSpace(fullCode) ? string.Empty : fullCode.Trim();
        }

        private static string GetEffectivePageCode(GuiHandbookItemStackPage page)
        {
            if (page == null)
            {
                return string.Empty;
            }

            string code = page.PageCode;
            if (!string.IsNullOrWhiteSpace(code))
            {
                return code.Trim();
            }

            ItemStack stack = page.Stack;
            if (stack == null)
            {
                return string.Empty;
            }

            string generated = GuiHandbookItemStackPage.PageCodeForStack(stack);
            return string.IsNullOrWhiteSpace(generated) ? string.Empty : generated.Trim();
        }

        private static string BuildUniqueGroupCode(string prefix, string sanitizedName, HashSet<string> usedCodes)
        {
            string baseCode = string.Concat(prefix, sanitizedName);
            string candidate = baseCode;
            int counter = 1;

            while (!usedCodes.Add(candidate))
            {
                candidate = string.Concat(baseCode, "-", counter.ToString("D2", CultureInfo.InvariantCulture));
                counter++;
            }

            return candidate;
        }

        private static List<VariantGroupCreationInfo> CollectWoodVariantGroupInfos()
        {
            var groups = new List<VariantGroupCreationInfo>();

            foreach (WoodVariantGroupBuilder builder in woodVariantGroupsByKey.Values)
            {
                if (builder == null)
                {
                    continue;
                }

                List<GuiHandbookItemStackPage> members = builder.Members
                    .Where(member => member != null && !member.IsDuplicate)
                    .Distinct()
                    .ToList();

                if (members.Count <= 1)
                {
                    continue;
                }

                members.Sort((a, b) => string.Compare(GetLocalizedPageTitle(a), GetLocalizedPageTitle(b), StringComparison.OrdinalIgnoreCase));

                string sanitized = !string.IsNullOrEmpty(builder.SanitizedName)
                    ? builder.SanitizedName
                    : Sanitize(builder.DisplayName);

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = Sanitize(builder.NormalizedName);
                }

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = "woodvariant";
                }

                groups.Add(new VariantGroupCreationInfo(builder.DisplayName, sanitized, members, builder.SortHint, WoodGroupHiddenCodePrefix, WoodGroupPageCodePrefix));
            }

            return groups;
        }

        private static List<VariantGroupCreationInfo> CollectStoneVariantGroupInfos()
        {
            var groups = new List<VariantGroupCreationInfo>();

            foreach (StoneVariantGroupBuilder builder in stoneVariantGroupsByKey.Values)
            {
                if (builder == null)
                {
                    continue;
                }

                List<GuiHandbookItemStackPage> members = builder.Members
                    .Where(member => member != null && !member.IsDuplicate)
                    .Distinct()
                    .ToList();

                if (members.Count <= 1)
                {
                    continue;
                }

                members.Sort((a, b) => string.Compare(GetLocalizedPageTitle(a), GetLocalizedPageTitle(b), StringComparison.OrdinalIgnoreCase));

                string sanitized = !string.IsNullOrEmpty(builder.SanitizedName)
                    ? builder.SanitizedName
                    : Sanitize(builder.DisplayName);

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = Sanitize(builder.NormalizedName);
                }

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = "stonevariant";
                }

                groups.Add(new VariantGroupCreationInfo(builder.DisplayName, sanitized, members, builder.SortHint, StoneGroupHiddenCodePrefix, StoneGroupPageCodePrefix));
            }

            return groups;
        }

        private static List<VariantGroupCreationInfo> CollectCeramicVariantGroupInfos()
        {
            var groups = new List<VariantGroupCreationInfo>();

            foreach (CeramicVariantGroupBuilder builder in ceramicVariantGroupsByKey.Values)
            {
                if (builder == null)
                {
                    continue;
                }

                List<GuiHandbookItemStackPage> members = builder.Members
                    .Where(member => member != null && !member.IsDuplicate)
                    .Distinct()
                    .ToList();

                if (members.Count <= 1)
                {
                    continue;
                }

                members.Sort((a, b) => string.Compare(GetLocalizedPageTitle(a), GetLocalizedPageTitle(b), StringComparison.OrdinalIgnoreCase));

                string sanitized = !string.IsNullOrEmpty(builder.SanitizedName)
                    ? builder.SanitizedName
                    : Sanitize(builder.DisplayName);

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = Sanitize(builder.NormalizedName);
                }

                if (string.IsNullOrEmpty(sanitized))
                {
                    sanitized = "ceramicvariant";
                }

                groups.Add(new VariantGroupCreationInfo(builder.DisplayName, sanitized, members, builder.SortHint, CeramicGroupHiddenCodePrefix, CeramicGroupPageCodePrefix));
            }

            return groups;
        }

        private static List<GuiHandbookPage> EnsureWoodGroupCategoryExists()
        {
            if (!pagesByCategory.TryGetValue(WoodGroupDisplayCategoryCode, out List<GuiHandbookPage> list) || list == null)
            {
                list = new List<GuiHandbookPage>();
                pagesByCategory[WoodGroupDisplayCategoryCode] = list;
            }
            else
            {
                list.Clear();
            }

            displayNameByCategory[WoodGroupDisplayCategoryCode] = WoodGroupDisplayCategoryName;
            translationKeyByCategory[WoodGroupDisplayCategoryCode] = null;
            tabBackgroundByCategory[WoodGroupDisplayCategoryCode] = HandbookCategoryColors.GetDefaultBackgroundColor();

            if (!orderedCategories.Contains(WoodGroupDisplayCategoryCode))
            {
                orderedCategories.Add(WoodGroupDisplayCategoryCode);
            }

            return list;
        }

        private static void RemoveWoodGroupCategory()
        {
            List<GroupHandbookPage> existingWoodGroups = activeGroupPages
                .Where(group => group != null
                    && string.Equals(group.DisplayCategoryCode, WoodGroupDisplayCategoryCode, StringComparison.Ordinal))
                .ToList();

            foreach (GroupHandbookPage group in existingWoodGroups)
            {
                UnregisterGroupPage(group);
            }

            pagesByCategory.Remove(WoodGroupDisplayCategoryCode);
            displayNameByCategory.Remove(WoodGroupDisplayCategoryCode);
            translationKeyByCategory.Remove(WoodGroupDisplayCategoryCode);
            tabBackgroundByCategory.Remove(WoodGroupDisplayCategoryCode);
            orderedCategories.Remove(WoodGroupDisplayCategoryCode);

            string displayKey = GetGroupDisplayKey(WoodGroupDisplayCategoryCode);
            groupPagesByDisplayCategory.Remove(displayKey);
        }

        private static void CreateWoodVariantGroups()
        {
            RemoveWoodGroupCategory();

            List<VariantGroupCreationInfo> groups = CollectWoodVariantGroupInfos();
            if (groups.Count == 0)
            {
                return;
            }

            List<GuiHandbookPage> displayCategoryPages = EnsureWoodGroupCategoryExists();
            RegisterVariantGroups(groups, WoodGroupDisplayCategoryCode, displayCategoryPages);
        }

        private static List<GuiHandbookPage> EnsureStoneGroupCategoryExists()
        {
            if (!pagesByCategory.TryGetValue(StoneGroupDisplayCategoryCode, out List<GuiHandbookPage> list) || list == null)
            {
                list = new List<GuiHandbookPage>();
                pagesByCategory[StoneGroupDisplayCategoryCode] = list;
            }
            else
            {
                list.Clear();
            }

            displayNameByCategory[StoneGroupDisplayCategoryCode] = StoneGroupDisplayCategoryName;
            translationKeyByCategory[StoneGroupDisplayCategoryCode] = null;
            tabBackgroundByCategory[StoneGroupDisplayCategoryCode] = HandbookCategoryColors.GetDefaultBackgroundColor();

            if (!orderedCategories.Contains(StoneGroupDisplayCategoryCode))
            {
                orderedCategories.Add(StoneGroupDisplayCategoryCode);
            }

            return list;
        }

        private static List<GuiHandbookPage> EnsureCeramicGroupCategoryExists()
        {
            if (!pagesByCategory.TryGetValue(CeramicGroupDisplayCategoryCode, out List<GuiHandbookPage> list) || list == null)
            {
                list = new List<GuiHandbookPage>();
                pagesByCategory[CeramicGroupDisplayCategoryCode] = list;
            }
            else
            {
                list.Clear();
            }

            displayNameByCategory[CeramicGroupDisplayCategoryCode] = CeramicGroupDisplayCategoryName;
            translationKeyByCategory[CeramicGroupDisplayCategoryCode] = null;
            tabBackgroundByCategory[CeramicGroupDisplayCategoryCode] = HandbookCategoryColors.GetDefaultBackgroundColor();

            if (!orderedCategories.Contains(CeramicGroupDisplayCategoryCode))
            {
                orderedCategories.Add(CeramicGroupDisplayCategoryCode);
            }

            return list;
        }

        private static void RemoveStoneGroupCategory()
        {
            List<GroupHandbookPage> existingStoneGroups = activeGroupPages
                .Where(group => group != null
                    && string.Equals(group.DisplayCategoryCode, StoneGroupDisplayCategoryCode, StringComparison.Ordinal))
                .ToList();

            foreach (GroupHandbookPage group in existingStoneGroups)
            {
                UnregisterGroupPage(group);
            }

            pagesByCategory.Remove(StoneGroupDisplayCategoryCode);
            displayNameByCategory.Remove(StoneGroupDisplayCategoryCode);
            translationKeyByCategory.Remove(StoneGroupDisplayCategoryCode);
            tabBackgroundByCategory.Remove(StoneGroupDisplayCategoryCode);
            orderedCategories.Remove(StoneGroupDisplayCategoryCode);

            string displayKey = GetGroupDisplayKey(StoneGroupDisplayCategoryCode);
            groupPagesByDisplayCategory.Remove(displayKey);
        }

        private static void RemoveCeramicGroupCategory()
        {
            List<GroupHandbookPage> existingCeramicGroups = activeGroupPages
                .Where(group => group != null
                    && string.Equals(group.DisplayCategoryCode, CeramicGroupDisplayCategoryCode, StringComparison.Ordinal))
                .ToList();

            foreach (GroupHandbookPage group in existingCeramicGroups)
            {
                UnregisterGroupPage(group);
            }

            pagesByCategory.Remove(CeramicGroupDisplayCategoryCode);
            displayNameByCategory.Remove(CeramicGroupDisplayCategoryCode);
            translationKeyByCategory.Remove(CeramicGroupDisplayCategoryCode);
            tabBackgroundByCategory.Remove(CeramicGroupDisplayCategoryCode);
            orderedCategories.Remove(CeramicGroupDisplayCategoryCode);

            string displayKey = GetGroupDisplayKey(CeramicGroupDisplayCategoryCode);
            groupPagesByDisplayCategory.Remove(displayKey);
        }

        private static List<GroupHandbookPage> RegisterVariantGroups(
            IEnumerable<VariantGroupCreationInfo> groupInfos,
            string displayCategoryCode,
            List<GuiHandbookPage> displayCategoryPages)
        {
            var created = new List<GroupHandbookPage>();

            if (groupInfos == null)
            {
                return created;
            }

            var usedHiddenCodes = new HashSet<string>(groupByHiddenCategoryCode.Keys, StringComparer.OrdinalIgnoreCase);
            var usedPageCodes = new HashSet<string>(activeGroupPages
                .Where(page => page != null && !string.IsNullOrWhiteSpace(page.PageCode))
                .Select(page => page.PageCode),
                StringComparer.OrdinalIgnoreCase);

            foreach (VariantGroupCreationInfo info in groupInfos
                .Where(info => info != null && info.Members != null && info.Members.Count > 0)
                .OrderBy(info => info.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                string sanitized = !string.IsNullOrWhiteSpace(info.StableKey)
                    ? info.StableKey
                    : string.IsNullOrEmpty(info.SanitizedName)
                    ? DefaultGroupName.ToLowerInvariant()
                    : info.SanitizedName;

                string hiddenCode = BuildUniqueGroupCode(info.HiddenCodePrefix, sanitized, usedHiddenCodes);
                string pageCode = BuildUniqueGroupCode(info.PageCodePrefix, sanitized, usedPageCodes);

                var groupPage = new GroupHandbookPage(pageCode, hiddenCode, displayCategoryCode, info.DisplayName, info.Members);
                GuiHandbookPage iconSource = info.Members.FirstOrDefault();
                int sortHint = info.SortHint < int.MaxValue ? info.SortHint : iconSource?.PageNumber ?? int.MaxValue;
                groupPage.PageNumber = info.SortHint < int.MaxValue ? info.SortHint : iconSource?.PageNumber ?? 0;
                groupPage.SetSortOrderHint(sortHint);
                groupPage.AdoptAppearanceFrom(iconSource);

                RegisterGroupPage(groupPage);

                if (displayCategoryPages != null && !displayCategoryPages.Contains(groupPage))
                {
                    displayCategoryPages.Add(groupPage);
                }

                created.Add(groupPage);
            }

            return created;
        }


        private static void CreateStoneVariantGroups()
        {
            RemoveStoneGroupCategory();

            List<VariantGroupCreationInfo> groups = CollectStoneVariantGroupInfos();
            if (groups.Count == 0)
            {
                return;
            }

            List<GuiHandbookPage> displayCategoryPages = EnsureStoneGroupCategoryExists();
            RegisterVariantGroups(groups, StoneGroupDisplayCategoryCode, displayCategoryPages);
        }

        private static void CreateCeramicVariantGroups()
        {
            RemoveCeramicGroupCategory();

            List<VariantGroupCreationInfo> groups = CollectCeramicVariantGroupInfos();
            if (groups.Count == 0)
            {
                return;
            }

            List<GuiHandbookPage> displayCategoryPages = EnsureCeramicGroupCategoryExists();
            RegisterVariantGroups(groups, CeramicGroupDisplayCategoryCode, displayCategoryPages);
        }
    }
}
