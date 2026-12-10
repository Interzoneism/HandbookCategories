## Context
- We only work with Vintage Story **1.22.6**.
- `Vintage Story API 1.22.6/` contains **all current Vintage Story code**, extracted
  from the up-to-date Vintage Story DLL files. Use it as the implementation and
  API/source reference for this project.
- `Vintage Story 1.22.6 assets/` contains the current game assets. Use this folder
  to find all recipes and items, especially under `survival/recipes/` and
  `survival/itemtypes/`. It also contains the corresponding game and survival
  block definitions, shapes, textures, and other asset data.
- Older reference folders, if present, are comparison-only and must not be used
  as the implementation contract.

## Instructions
- When changing or using functions, methods, classes, variables, or other Vintage
  Story API/source symbols, always check the corresponding file in
  `Vintage Story API 1.22.6/`.
- When documenting or implementing recipes/items, check
  `Vintage Story 1.22.6 assets/` as well as the API source where behavior is
  relevant.
- Follow `Vintage Story API 1.22.6/AGENTS.md`; the API/source reference tree is
  read-only and must not be built or edited. Treat the assets reference as
  read-only too.

## Build & test
- Do not build or test Cake / ZZCakeBuild / Program.cs
- Ignore all warnings about NET7 compatiblity or legacy net 7 warnings
- Build: `dotnet build -nologo -clp:Summary -warnaserror`
- Test: `dotnet test --nologo --verbosity=minimal`
- Lint (optional): `dotnet format --verify-no-changes`

## Project
- Solution: `Enhanced Handbook.sln`
