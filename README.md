# Enhanced Handbook — Handbook Categories

A [Vintage Story](https://www.vintagestory.at/) client-side mod that replaces the default handbook tabs with fully customizable, colour-coded category tabs so you can organise items and blocks exactly the way you want.

---

> ### 🤖 A heartfelt apology
>
> I am genuinely, profoundly sorry. This mod was built almost entirely with AI assistance, and it shows. The code is a labyrinthine tangle of Harmony patches, reflection hacks, JSON configs, and optimistic guesswork about the internal Vintage Story API. If you have opened any of these files hoping for clarity and found only despair, I completely understand. I am sorry for the naming inconsistencies, the occasional wall of string literals that passes for "configuration", and whatever `HandbookCategoryManager.cs` has become. You are a brave soul for being here, and I respect you enormously.

---

## Features

Enhanced Handbook is built to be the handbook mod you add to any playthrough without thinking about it. Out of the box the handbook looks and works like vanilla, only better. Everything else is one click away.

### On by default (pure improvements)

- **Recipe lookup keys**: hover any item (inventory, chest, a handbook list row or any item picture on a handbook page) and press **R** for its recipes or **U** for everything it is used in. Rebind them in the game's Controls settings. When BetterHandbook is installed, U is left to BetterHandbook.
- **Smarter search**: best matches first, plus optional operators (`+word`, `!word`, `=code`, `%code`, `?word`).
- **Mod search**: type `@mod` (a mod's id or part of its name, e.g. `@primitive`; `@game` for vanilla) to list everything from that mod. Modded item pages also get a "Show everything from ..." link. `uses:item` (what U types for you, `*` wildcards allowed, e.g. `uses:ingot-*`) lists everything made with an item. Both work in vanilla search mode too, and can be combined with other words.
- **Faster handbook**: instant reopen and much faster "Created by" lists (skipped when BetterHandbook is installed).
- **Stability fixes**: a broken patch or search error falls back to vanilla instead of breaking the handbook.

### Optional (switch on in game)

- **Your own tabs**: coloured category tabs, drag and drop, the Category button (create a new tab, or modify or delete the open one), `#name` search, ready-made tabs, and hiding the vanilla tabs.
- **Item groups**: fold variants into one row, SHIFT/CTRL-click grouping, the Grouped Recipes tab (every grid-craftable item in broad groups like Tools, Weapons and Clothes with detailed subgroups inside; built automatically, so groups can't be made in it), and wood/stone/ceramic variant tabs.
- **Recipes Only filter**: a button that lists only grid-craftable items.
- **Craftable filter**: a button that narrows any tab, search result or group to what you can craft in the grid right now, from your inventory and nearby containers you're allowed to open. Runs entirely on your side, so it works on any server.
  - **Fetch button**: on servers that also run Enhanced Handbook, a # button next to each grid recipe pulls the missing ingredients from nearby containers into your inventory. The server works out the ingredients itself, uses its own radius, and respects land claims and locks. Enhanced Handbook is not required on the server, and players without it can still join a server that has it.
- **Mouse wheel recipe browsing**: scroll over a cycling recipe or ingredient to step through it.

---

## Installation

1. Download the latest `.zip` release from the [Releases](../../releases) page.
2. Place it in your Vintage Story `Mods/` folder.
3. Launch the game. Nothing pops up and no chat message is sent.

> **Client-side only.** This mod does not need to be installed on the server.

---

## Getting Started

Open the handbook. Next to the **Back** button there is a small **Customize** button. While there are optional features you haven't looked at, it is gold with a dot. Click it (or type `.setupbook` in chat) to open the Enhanced Handbook panel:

- Every feature has one switch and a one-line explanation. Hover it for details.
- Features with sub-settings get an **Options** button that opens them in place.
- Changes apply immediately, with no restart.
- **Recommended settings** puts every switch back to the defaults without touching your tabs or groups.
- **Tips** opens the Enhanced Handbook page in the handbook's Guides tab.

Updating from 1.x keeps your handbook exactly as it was: the features you were using are switched on for you.

---

## Chat Commands

All commands are prefixed with `.` (dot) in the in-game chat.

| Command | Description |
|---|---|
| `.setupbook` | Opens the Enhanced Handbook panel (same as the Customize button). |
| `.categorymod <category> <words…>` | Adds match or forbidden words to a category (creates the category if it doesn't exist). |
| `.categorymoddelete <category>` | Deletes a category, or pass `all` to clear all custom categories. |
| `.categorymodsave <category>` | Copies a ready-to-paste `.categorymod` command for the named category to your clipboard. |
| `.categorymoddefault` | Restores the built-in default categories (Tools, Weapons and Armor, Clothes, Health, Food and Cooking, Farming and Animals, Travel, Machines and Power). |

### `.categorymod` syntax

```
.categorymod "My Category" Word1 "Multi Word Phrase" -ForbiddenWord !"TitleOnlyForbidden"
```

- Words are matched against handbook entry descriptions (case-insensitive).
- Wrap multi-word phrases in `"quotes"`.
- Prefix a word with `-` or `!` to add it as a **forbidden** word (entries containing it are excluded from the category).
- Prefix a word with `"` and mark it with `=` for **title-only** matching (matched against the page title, not the body).
- Words that already exist in the opposite list (match ↔ forbidden) are automatically moved.

---

## Configuration File

The config is stored at `<VS data folder>/ModConfig/EnhancedHandbook.json`. You can edit it directly, even with the game running: save the file, then close and reopen the handbook to see the changes. If the file has a JSON mistake, a chat message tells you roughly which line, and your previous settings stay in place.

Key fields:

| Field | Type | Default | Description |
|---|---|---|---|
| `configVersion` | int | `2` | Settings layout version. A file without it is treated as 1.x and migrated. |
| `enhancedSearch` | bool | `true` | Smarter search. `false` uses the vanilla search. |
| `disableFastReopen` | bool | `false` | Rebuild the handbook every time it opens. |
| `disableCreatedByRecipeIndex` | bool | `false` | Turn off the faster "Created by" lists. |
| `enableCustomCategories` | bool | `false` | Custom category tabs and everything that goes with them. |
| `disableDragAndDrop` | bool | `false` | Turn off drag and drop (when tabs or groups are on). |
| `disableTutorialTab` / `disableBlocksAndItemsTab` / `disableGuidesTab` | bool | `false` | Hide vanilla tabs (only while custom tabs are on). |
| `enableGroups` | bool | `false` | Item groups and everything that goes with them. |
| `enableGroupCreationHotkeys` | bool | `true` | SHIFT/CTRL-click group creation (when groups are on). |
| `createEverythingGrouped` | bool | `true` | Grouped Recipes tab (when groups are on). |
| `createVariantCategories` | bool | `false` | Wood/Stone/Ceramic variant tabs (when groups are on). |
| `showRecipesOnlyButton` | bool | `false` | Show the Recipes Only button. |
| `onlyGridPages` | bool | `false` | State of the Recipes Only button. |
| `showCraftableButton` | bool | `false` | Show the Craftable button. |
| `craftableOnly` | bool | `false` | State of the Craftable button. |
| `craftableIncludeNearbyStorage` | bool | `true` | Count items in nearby containers (that you may open), not only your own inventory. |
| `craftableSearchRadius` | int | `16` | How far sideways, in blocks, the Craftable filter looks for containers (0 to 64). It looks 3 blocks down and 4 up. |
| `craftableFetchButton` | bool | `true` | Show the Fetch button on recipes (when the server allows it). |

Server config (`EnhancedHandbookServer.json`, only used when the server runs the mod):

| Key | Type | Default | Meaning |
| --- | --- | --- | --- |
| `fetchEnabled` | bool | `true` | Allow the Fetch button. Also `/enhancedhandbookfetch on\|off\|status` (needs controlserver). |
| `fetchRadius` | int | `16` | How far sideways Fetch takes from containers (0 to 32), plus 3 down and 4 up. |
| `fetchCooldownMs` | int | `750` | Minimum time between two Fetch requests of one player. |
| `disableOriginalSearchButton` | bool | `true` | Hide the "Orig. Search" quick toggle. |
| `disableSlideshowScroll` | bool | `true` | Mouse wheel recipe browsing off. |
| `seenFeatures` | array | `[]` | Optional features already seen in the panel (drives the gold dot). |
| `categories` | array | `[Bookmarks]` | List of category definitions. |

Turning a feature off never deletes its data: your tabs and groups come back when you switch it on again.

Each category entry supports `name`, `matchWords`, `matchTitleWords`, `forbiddenWords`, `forbiddenTitleWords`, and `tabBackgroundColor` (hex string).

### Groups file

Item groups live in `<VS data folder>/ModConfig/EnhancedHandbookGroups.json`. It's meant to be edited by hand, and like the main config it's picked up when you reopen the handbook. The file starts with a short `howToEdit` reminder.

```json
{
  "configVersion": 2,
  "groups": [
    {
      "name": "Lower body - 3+",
      "category": "Clothes",
      "order": 10,
      "items": [ "clothes-lowerbody-*", "!clothes-lowerbody-rags", "@thunderlord" ],
      "icon": "item-clothes-lowerbody-trousers",
      "id": 4
    }
  ]
}
```

| Field | Description |
|---|---|
| `name` | The group's name. |
| `category` | The name of the tab the group shows in. Leave it out or `null` to show the group in the plain item list. Renaming a tab in game updates its groups. |
| `order` | Optional. Groups with an order come first in their tab, lowest number first. Without one, the group sits where its icon item would be. |
| `items` | Item codes (`knife-generic-flint`), full handbook codes (`item-knife-generic-flint`), wildcards with `*` and `?`, `@modid` for everything from one mod, and `!` in front of a code or wildcard to leave those out of the wildcard matches. A leading `game:` is fine. |
| `icon` | Optional. The item whose icon the group shows. Defaults to the first item. |
| `id` | Used internally. Leave it alone. |

Making or changing a group in game rewrites the file but keeps your wildcards: items you add are appended, and items you drag out of a wildcard's matches get a `!` entry. Files from 1.x (`displayName`, `memberPageCodes`, `sortOrderHint`...) are converted on first load and the original is kept as `EnhancedHandbookGroups.v1-backup.json`. A `sortOrderHint` you changed by hand becomes an `order`.

---

## Building from Source

Requirements: .NET 10 SDK and a copy of Vintage Story 1.22.6. Set `VS122` (preferred) or `VINTAGE_STORY` to the game directory.

```bash
dotnet build -nologo -clp:Summary -warnaserror
```

Tests:

```bash
dotnet test --nologo --verbosity=minimal
```

---

## Compatibility

- **Vintage Story**: 1.22.6
- **Side**: Client only
- **Dependencies**: [HarmonyLib](https://github.com/pardeike/Harmony) (bundled)

### BetterHandbook

Enhanced Handbook detects [BetterHandbook](https://github.com/Garward/VintageStoryModding/tree/main/BetterHandbook) automatically and switches to a compatibility mode (look for `BetterHandbook detected` in `client-main.log`). No configuration is needed:

- Enhanced Handbook filters its own category tabs, groups and the Everything tab.
- BetterHandbook keeps its Mods and Bookmarks tabs, detail page buttons (Uses, Auto Fill, Bookmark, Lock), recipe overlays, slideshow scrolling, and its cached/lazy filtering and variant grouping for vanilla tabs when Enhanced Handbook's original search mode hands those tabs back.

If a future BetterHandbook update renames its internals, Enhanced Handbook logs a warning. In that case, set `EnableHandbookPerformanceOptimizations` and `EnableVariantGrouping` to `false` in `ModConfig/betterhandbook.json` as a workaround.

---

## License

See [LICENSE](LICENSE) if one exists. If it doesn't, assume "please be nice".

---

*Built with an unreasonable amount of AI assistance and an equally unreasonable amount of optimism. If something is broken, it is probably the AI's fault. If something works well, that was definitely intentional.*
