# Crafting Tweaks

Independent BepInEx 5 crafting-quality-of-life mod for Casualties Unknown Demo.

Requires `KefPluginRuntime.dll`. The installer builds and installs that shared
runtime first. If the runtime is missing, BepInEx skips the main plugin and a
small linked dependency-warning plugin logs/shows the issue.

## Included in 0.1.x

- Condition/fill bars beneath the actual items selected for a recipe. If QOL
  Unknown already supplied a `ConditionBar`, Crafting Tweaks recognizes it and
  does not draw a duplicate.
- Craft-available totals beside recipe results and ingredient preview icons,
  including reachable ground items. Repeated requirements are labeled once as
  `total available / used by this craft`. Liquid totals are shown in mL.
- A Bio-chem gauge using the game's droplet sprite, liquid color, panel style,
  and TextMeshPro font. It shows Bio-chem mL in inventory divided by the total
  capacity of inventory containers that currently hold Bio-chem.
- An unlimited saved **Favorites** panel to the left of the main crafting panel.
  Click the heart on a selected recipe to add/remove it. Favorites use a
  three-wide grid and craft without changing the currently displayed page.
- The native pin control is relocated into a three-button rail on the right of
  the Info box.
- The gold star arms one craft of the selected recipe to permit favorited
  ingredients. The override is consumed by that final craft attempt and is
  never active for automatic component crafts.
- Recursive component auto-crafting for the conservative component family used
  by QOL Unknown: scrap/wood shapes, nails, wire, casing, rope/string/canvas,
  processed metals/plastic, Bio-chem, opium, and fat.
- The recipe list uses that same planner when the crafting screen refreshes:
  recipes that are craftable through automatic components are sorted with
  craftable recipes and use the craftable row color.
- Ingredient text uses the same planner too: direct ingredients keep the green
  check, missing-but-auto-craftable components show the orange wrench marker,
  and truly missing inputs keep the red X.
- Favorites preserve the game's relative sprite sizing, add ingredient details
  to hover text, turn currently uncraftable recipes monochrome, and gray out recipes
  above the player's current INT.
- Optional inventory/liquid-change recipe-list auto-refresh is available via
  `AutoRefreshCraftingListOnInventoryChange`, but is disabled by default to
  avoid surprise list rebuilds while the panel is open.
- Auto-crafting has a config-backed planner mode. `Fast` is the default and
  caps recursion to reduce crafting-screen and crafting-chain spikes while
  keeping common two-step component chains. `Full` restores the original deeper
  recursive planner. Recipe-list rebuilds are suppressed during an auto-craft
  sequence and refreshed once after the queue completes.
- Recipe availability has a separate scan backend. `Vanilla` keeps the old
  per-recipe vanilla-style checks for debugging, `Basic` captures inventory and
  reachable ground items once per UI refresh, and `HashMap` additionally indexes
  that shared snapshot by item ID / quality / liquid-container candidates.
- Recipe row UI creation is time-sliced and pooled. The opening frame builds
  only `RecipeRowsBuiltPerFrame` rows, then fills the rest over following frames
  so large recipe sets avoid one huge menu-open spike.
- While the crafting panel is closed, Crafting Tweaks can also prewarm a small
  pool of hidden recipe rows so the next open reuses UI objects instead of
  instantiating a fresh visible page.
- Reopening the same recipe list can reuse the previous row UI directly when
  the cached availability generation has not changed. Crafting still invalidates
  the cache and revalidates through the normal game path.
- `FastPlannerDepth = 0` disables recursive component planning for profiling,
  while still allowing direct craftability checks.
- While the crafting panel is closed, Crafting Tweaks can precompute recipe
  availability from a main-thread item snapshot on a worker thread. The cached
  result is used on the next list build if it is fresh enough, but Crafting
  Tweaks does not rebuild the visible menu when a worker result finishes. The
  craft button still revalidates through the real game path.
- A small bulk amount selector on the crafting header repeats the same normal
  craft path, including Crafting Tweaks component auto-crafts.

The planner is a local, independent implementation of QOL Unknown's component
planning idea: it captures inventory plus reachable ground items into a
simulation, consumes recipe inputs in order, recursively simulates approved
component recipes, records the intermediate operations, then executes one
real game craft at a time and replans from the actual inventory. Chains are
cycle-checked and depth-limited.

## Multiplayer behavior

Every craft is invoked through `PlayerCamera.TryCraft()`:

1. direct and quick crafts use the normal camera path;
2. each automatic component is sent as its own normal craft;
3. the final recipe is sent only after the component result appears locally.

KrokMP already patches this exact method. It gathers the chosen synced item
IDs, sends the recipe index, validates reach and sufficiency on the server, and
applies the normal result. Crafting Tweaks does not spawn results, delete
ingredients, or bypass server validation itself. Clients wait up to four
seconds for each server-synced intermediate result before continuing; a timeout
stops the sequence rather than guessing.

The favorited-item star only changes the local matching scope while the final
`TryCraft()` call selects its ingredient IDs. It restores every surviving
favorite immediately afterward. The server still validates those exact item
IDs against the requested recipe.

QOL Unknown can remain installed for its save system and other non-crafting
quality-of-life features. Crafting Tweaks removes QOL Unknown's always-on
vanilla/direct-only recipe-list prefix at runtime, routes QOL Unknown's
item-filter recipe-list helper through Crafting Tweaks, and unpatches QOL
Unknown's Bulk Crafting / Crafting Preview modules if they loaded. The QOL
settings menu marks those two module toggles as superseded by Crafting Tweaks
with a hover explanation. Duplicate condition bars are suppressed.
`BioChemAutoCraft` is separate and may remain installed.

## Configuration

The runtime-generated file is:

`BepInEx\config\kef.casualtiesunknown.craftingtweaks.cfg`

```ini
[Display]
IngredientConditionBars = true
InventoryCounters = true
BioChemGauge = true
AutoRefreshCraftingListOnInventoryChange = false

[Crafting]
ComponentAutoCraft = true
BulkCrafting = true
AvailabilityScanMode = Basic
AutoCraftPlannerMode = Fast
FastPlannerDepth = 2

[Performance]
RecipeRowsBuiltPerFrame = 14
PrecomputeAvailabilityWhileClosed = true
AvailabilityPrecomputeIntervalSeconds = 0.5
AvailabilityCacheMaxAgeSeconds = 1.5
PrewarmRecipeRowsWhileClosed = true
PrewarmedRecipeRowPoolSize = 18
RecipeRowsPrewarmedPerTick = 2
CacheRecipeListRowsWhileClosed = true

[Favorites]
SavedRecipes =
```

`SavedRecipes` is managed by the heart button and saved immediately. Existing
`[Quick crafts]` favorites migrate automatically; the old eight-item limit is
removed.

## Build and install

```bat
build-and-install.bat
```

The script installs `KefPluginRuntime.dll` first, then installs
`CraftingTweaks.dll`.

Or pass the game folder explicitly:

```bat
build-and-install.bat "D:\SteamLibrary\steamapps\common\Casualties Unknown Demo"
```

Raw build:

```powershell
dotnet build .\CraftingTweaks.csproj -c Release -p:GameDir="C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown Demo"
```

The installer writes:

`BepInEx\plugins\CraftingTweaks\CraftingTweaks.dll`

Manual installs also need:

`BepInEx\plugins\KefPluginRuntime.dll`

Restart the game after installing. If a later overwrite fails with a
`user-mapped section` error, close the running game and rerun the installer.
