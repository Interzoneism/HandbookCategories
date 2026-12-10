using Newtonsoft.Json;
using System.Collections.Generic;

namespace Enhanced_Handbook
{
    /// <summary>
    /// EnhancedHandbookGroups.json. Version 2 is written to be edited by hand: groups point at
    /// their tab by name, item lists take wildcards, and everything the mod can work out by
    /// itself (internal codes, page numbers) is no longer written. Version 1 files are read
    /// through the legacy properties at the bottom of <see cref="HandbookGroupConfigEntry"/>.
    /// </summary>
    internal sealed class HandbookGroupConfig
    {
        internal const string ConfigFileName = "EnhancedHandbookGroups.json";

        internal const int CurrentVersion = 2;

        private static readonly string[] HelpLines =
        {
            "You can edit this file while the game is running: save it, then close and reopen the handbook.",
            "name: what the group is called.",
            "category: the name of the tab the group shows up in, like \"Clothes\". Leave it out (or null) to show the group in the plain item list.",
            "order: groups with an order come first in their tab, lowest number first (1, 2, 3...). Leave it out and the group sits next to its items instead.",
            "items: what goes in the group. Use item codes like \"clothes-lowerbody-trousers\" or full handbook codes like \"item-clothes-lowerbody-trousers\".",
            "items: * matches anything (\"clothes-lowerbody-*\") and @ takes everything from one mod (\"@thunderlord\"). Put ! in front of a code or wildcard to leave those things out of the wildcard matches (\"!clothes-lowerbody-trousers\").",
            "icon: the item whose icon the group shows. Optional; the first item is used if it's left out.",
            "id: used by the mod to tell groups apart. Leave it alone.",
            "Making or changing a group in game rewrites this file, but keeps your wildcards."
        };

        [JsonProperty("configVersion", Order = 0)]
        public int ConfigVersion { get; set; }

        /// <summary>Written for people editing the file by hand; never read back.</summary>
        [JsonProperty("howToEdit", Order = 1)]
        public string[] HowToEdit
        {
            get => HelpLines;
            set { }
        }

        [JsonProperty("groups", Order = 2)]
        public List<HandbookGroupConfigEntry> Groups { get; set; } = new();

        internal static HandbookGroupConfig CreateDefault()
        {
            return new HandbookGroupConfig
            {
                ConfigVersion = CurrentVersion,
                Groups = new List<HandbookGroupConfigEntry>()
            };
        }
    }

    internal sealed class HandbookGroupConfigEntry
    {
        [JsonProperty("name", Order = 0)]
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>The display name of the tab the group belongs to, or null for the plain item list.</summary>
        [JsonProperty("category", Order = 1)]
        public string Category { get; set; }

        /// <summary>Set: the group is pinned to the top of its tab in this order. Null: it sorts next to its items.</summary>
        [JsonProperty("order", Order = 2, NullValueHandling = NullValueHandling.Ignore)]
        public int? Order { get; set; }

        /// <summary>Item codes, page codes, wildcards (*, ?), @modid, and !exclusions.</summary>
        [JsonProperty("items", Order = 3)]
        public List<string> MemberPageCodes { get; set; } = new();

        [JsonProperty("icon", Order = 4, NullValueHandling = NullValueHandling.Ignore)]
        public string WeightSourcePageCode { get; set; }

        [JsonProperty("id", Order = 5)]
        public int Id { get; set; }

        // Worked out from name, id and category on every load. Not saved.
        [JsonIgnore]
        public string HiddenCategoryCode { get; set; } = string.Empty;

        [JsonIgnore]
        public string PageCode { get; set; } = string.Empty;

        [JsonIgnore]
        public string DisplayCategoryCode { get; set; }

        // Version 1 field names. Read so old files keep working, never written.
        [JsonProperty("displayName")]
        public string LegacyDisplayName { get; set; }

        [JsonProperty("displayCategoryCode")]
        public string LegacyDisplayCategoryCode { get; set; }

        [JsonProperty("memberPageCodes")]
        public List<string> LegacyMemberPageCodes { get; set; }

        [JsonProperty("sortOrderHint")]
        public int? LegacySortOrderHint { get; set; }

        [JsonProperty("pageNumber")]
        public int? LegacyPageNumber { get; set; }

        [JsonProperty("weightSourcePageCode")]
        public string LegacyWeightSourcePageCode { get; set; }

        [JsonProperty("hiddenCategoryCode")]
        public string LegacyHiddenCategoryCode { get; set; }

        [JsonProperty("pageCode")]
        public string LegacyPageCode { get; set; }

        public bool ShouldSerializeLegacyDisplayName() => false;
        public bool ShouldSerializeLegacyDisplayCategoryCode() => false;
        public bool ShouldSerializeLegacyMemberPageCodes() => false;
        public bool ShouldSerializeLegacySortOrderHint() => false;
        public bool ShouldSerializeLegacyPageNumber() => false;
        public bool ShouldSerializeLegacyWeightSourcePageCode() => false;
        public bool ShouldSerializeLegacyHiddenCategoryCode() => false;
        public bool ShouldSerializeLegacyPageCode() => false;
    }
}
