# Crafting Tweaks

Independent BepInEx 5 crafting quality-of-life mod for **Casualties Unknown
1.1.0**. The source remains functionally compatible with the demo, but the
supported build target is the full game.

Version: **0.2.27**

No external plugin runtime is required. The former `KefPluginRuntime.dll`
dependency has been removed.

## Requirements

- BepInEx 5.4.x for Casualties Unknown
- Casualties Unknown 1.1.0 (full game)

## Changes in 0.2.27

- Updated QOL Unknown compatibility for 1.1.9:
  - adds `org.bepinex.plugins.qol.pinnedrecipe` to the unpatch list so the
    pinned-recipe HUD patch cannot remain active when QOL loaded before
    Crafting Tweaks;
  - marks Additional Recipe Options (`qol.game.additionalrecipes`) as
    superseded and non-interactive in QOL's ModOptions `SettingsMenu` (QOL
    1.1.9 hides its legacy Geofruit row; older QOL builds that still expose it
    remain supported).
- Matches QOL Unknown 1.1.9's crafted-result placement: bullets spawned by
  `RecipeResult.SpawnResult` go into the crafter's bandolier when it can hold
  them. Together's runtime `PlayerCamera_TryCraft_MultiplayerPatch.RecipeResult_SpawnResult` copy is also hooked so placement works globally in host/client sessions.
- Stabilized multiplayer bulk/recursive crafting requests:
  - waits for any outstanding Together `CraftCommit.Request` to settle before
    starting a new sequence;
  - waits for Together's patched `Recipe.GetItemsForRecipe()` before sending
    each step, with a synchronous favorite-override readiness check;
  - uses a single shared `15s + ping * 0.008s` QOL-style deadline per step
    (capped at 60s, covering readiness and receipt waits) with
    `Time.realtimeSinceStartup` timing and QOL timeout alerts, and distinguishes
    local precheck, server receipt, polling, and timeout failures in logs;
  - after a client receipt is accepted, waits up to 4s for the crafted result
    to appear in the local inventory before replanning the next step;
  - in a multiplayer session, clicking Craft again during an active sequence
    cancels the remaining steps and alerts that an already-sent craft may still
    finish (QOL-style cancel); single-player clicks keep the original Deny sound;
  - suppresses Together's duplicate `CraftCommit.TryClick` after Crafting Tweaks
    handles a bulk/recursive/cancel click, preventing spurious missing-material
    alerts and duplicate craft attempts.

## Changes in 0.2.26

- Adapted the crafting UI and planner to Casualties Unknown 1.1.0:
  - handles 1.1.0 `RecipeContainerPreview` container icons beside ingredient
    previews without adding condition bars or counters to container icons and
    without overlapping the counter text;
  - rebuilds the selected recipe preview objects immediately after a successful
    craft, so ingredient previews no longer lag behind the updated inventory;
  - added the 1.1.0 component chains `charcoal` (used by `flare`) and
    `stonefruitopen` (used by `flammablepowder`) to recursive component
    auto-crafting.
- Updated QOL Unknown compatibility for 1.1.8:
  - removes both the new and legacy QOL `RefreshRecipeList` prefix owners;
  - disables and marks as superseded Bulk Crafting, Crafting Preview, and
    Additional Recipe Options (`qol_craft_uncrafted`), including their
    ingredient-lookup, favourite, and uncrafted-filter patches;
  - disables QOL crafting modules before QOL initializes and updates QOL's
    module cache when QOL is already loaded.
- Keeps runtime-reflection compatibility with Together 5.5.9: the
  `CasualtiesMP` assembly, `Together.Net.IsRunning`,
  `Together.ItemSync.CheckIfBodyReachThisItem`, and
  `Together.CraftCommit.Request` surface are unchanged.
- Includes the 0.2.25 performance changes: denied crafts skip recipe list
  refresh and cache invalidation, deferred rebuilds skip unchanged accessibility
  state, failed sequences are cheaper, result polling runs at 10 Hz, and
  temporary counter debug logging is removed.

## Features

### Crafting display

- Condition/fill bars beneath the actual items selected for a recipe.
  Existing QOL Unknown `ConditionBar` objects are detected and not duplicated.
- Available totals beside recipe results and ingredient preview icons.
  - Counts include inventory items and reachable ground items.
  - Ground items are collected within the game's normal 10 m pickup range and
    through `Body.DoPickupCheck`.
  - In a Together session, reach filtering also applies.
  - Counts use internal item/result IDs, not localized display names.
  - Result counts are shown to the left of the recipe icon. The original
    behavior hides zero counts.
  - Repeated ingredient requirements are labeled once as
    `available / used by this craft`.
  - Liquid counts use the container's liquid amount in mL; only the Bio-chem
    gauge explicitly prints the `mL` unit.
  - 1.1.0 container icons (`RecipeContainerPreview`) next to ingredient
    previews are preserved, excluded from condition/counter decoration, and
    counters are offset to the left of the container icon when present.
  - Ingredient preview objects are rebuilt immediately after a craft instead of
    waiting for the next recipe selection or full list refresh.
- Counts update while the panel is open through a lightweight counter refresh;
  the full recipe list does not need to be rebuilt after every pickup. The
  counter refresh is skipped during an active craft burst and resumes after the
  quiet period.
- A Bio-chem gauge using the game's droplet sprite, liquid color, panel style,
  and TextMeshPro font. It shows Bio-chem mL in inventory divided by the
  capacity of inventory containers currently holding Bio-chem.

### Favorites

- Unlimited saved **Favorites** panel to the left of the main crafting panel.
- Add/remove the selected recipe with the heart button.
- Three-column grid; clicking a favorite crafts it without changing the
  currently displayed recipe page.
- Favorites preserve the game's sprite sizing, add ingredient details to hover
  text, turn uncraftable recipes monochrome, and gray out recipes above the
  player's current INT.
- Legacy `[Quick crafts]` favorites migrate automatically. The old eight-item
  limit is gone.

### Recipe controls

- The native pin control is relocated into a three-button rail on the right of
  the Info box.
- The gold star arms one craft of the selected recipe to permit favorited
  ingredients. The override is consumed by that final craft attempt and is
  never active for automatic component crafts.
- A bulk amount selector on the crafting header repeats the same normal craft
  path, including component auto-crafting. Amount range: 1-99.
- Crafted bullets route into the equipped bandolier when it can hold them,
  matching QOL Unknown 1.1.9's default crafting result placement. This applies
  globally in single-player and Together host/client sessions.

### Recursive component auto-crafting

The planner captures inventory plus reachable ground items into a simulation,
consumes recipe inputs in order, recursively simulates approved component
recipes, records the intermediate operations, then executes one real game craft
at a time and replans from the actual inventory. Chains are cycle-checked and
depth-limited.

The recipe list and ingredient text use the same planner:

- available/craftable-through-components recipes are sorted with craftable recipes;
- direct ingredients use the green check;
- missing-but-auto-craftable components use the orange wrench marker;
- truly missing inputs use the red X.

Planner modes:

- `Fast` (default) caps recursion for low-lag menu refreshes.
- `Full` enables the deeper planner.
- `FastPlannerDepth = 0` disables recursive component planning for profiling
  while keeping direct craftability checks.

### Full-game recipe compatibility

The planner handles full-game ingredient rules:

- `RecipeItem.noMaxCondition`
- `RecipeItem.ignoredId`
- `ItemInfo.destroyAtZeroCondition`
- multiple recipes producing the same result, including both Bio-chem recipes
- 1.1.0 recipes dynamically discovered from `Recipes.recipes`, including
  `flare`, `cookedanimalflesh`, and `stonefruitopen`
- 1.1.0 auto-craft chains: `charcoal` for `flare` and `stonefruitopen` for
  `flammablepowder`

`noMaxCondition` is read through reflection so the assembly remains safe to
run against the demo, which does not contain that field. Recipe definitions,
recipe counts, and result IDs are not hardcoded to a specific game version.

### Performance

- Recipe row UI creation is time-sliced and pooled.
- Hidden recipe rows can be prewarmed while the crafting panel is closed.
- Row UI can be reused when the recipe list key and inventory signature have not
  changed.
- Compatibility availability may be precomputed on a worker while the panel is
  closed. It is disabled during a Together session so sync/reach changes cannot
  produce stale lists.
- A successful craft updates existing recipe rows in place. The whole page is
  rebuilt only when the visible recipe set/query changes.
- List refresh after a craft is coalesced for a short quiet period. Direct and
  quick crafts refresh the selected recipe panel immediately (including
  rebuilding vanilla ingredient/container preview objects); the recipe row list
  follows after the craft burst. Multi-step sequences update the selected panel
  when the sequence completes. The deferred incremental list refresh also
  refreshes the selected recipe previews to prevent stale ingredient icons.
- Denied craft attempts consume nothing, so they do not dirty the recipe list.
  The game's unconditional `RefreshRecipeList` call after `TryCraft` is skipped
  when the attempt changed no inventory.
- Deferred row refresh compares the accessibility signature, visible recipe
  set, filters, and planner settings, and skips the rebuild when none changed.
- Failed component sequences that craft nothing no longer refresh the selected
  recipe panel or invalidate the availability cache.
- Repeated failed component planning is cached briefly to avoid running the full
  planner again when the same recipe is clicked repeatedly without an inventory
  change.
- Craft-result polling runs at 10 Hz instead of taking a full accessibility
  snapshot every frame during the result wait.
- `CraftingAvailabilityCache` uses a main-thread snapshot; the craft button still
  revalidates through the real game path.

Row ordering is protected by a signature that includes:

- player INT
- accessible item IDs and conditions
- favorite state
- container counts
- liquid stacks
- visible recipe set
- search/category/item filters
- scan mode and planner depth
- session state

## Together / multiplayer behavior

Crafting Tweaks binds to Together 5.x at runtime through reflection. The
Together 5.5.9 crafting API surface is unchanged from the earlier 5.5.x
versions. The following names are used:

- assembly: `CasualtiesMP`
- state: `Together.Net.IsRunning`
- reach test: `Together.ItemSync.CheckIfBodyReachThisItem`
- craft request: `Together.CraftCommit.Request`
- request state/ping: `Together.CraftCommit._stepOpen`,
  `Together.ClientMain.LOCAL_PING`

The legacy KrokoshaCasualtiesMP 4.x state/reach APIs are also recognized as a
fallback. Nothing is a compile-time dependency.

When a Together session is active:

1. direct and quick crafts use the normal camera path;
2. a new bulk/recursive sequence first waits for any outstanding
   `CraftCommit.Request` to settle;
3. each automatic component waits for Together's patched
   `Recipe.GetItemsForRecipe()` to confirm synced/reachable/reserved
   ingredients before its request is sent;
4. `CraftCommit.Request` is polled until the receipt arrives;
5. the final recipe is sent only after the component result is accepted;
6. a failed component step stops the sequence instead of guessing.

Every step is still invoked through the multiplayer mod's normal craft request
or camera path.
Crafting Tweaks does not spawn results, delete ingredients, or bypass server
validation.

Together request waits use a `15s + ping * 0.008s` window capped at 60s; the
single-player result wait remains four seconds. The request may still complete after a
client-side timeout; the next sequence drains the outstanding request before
starting and replans from the real inventory.

Local recipe-list planning still uses reach filtering rather than pre-filtering
the UI snapshot, but execution gates each step through Together's patched
`Recipe.GetItemsForRecipe()` so synced and reserved ingredients are honored
before sending a request.

The favorited-item star only changes local matching scope for the final craft.
Together clears favourite flags while validating the submitted item IDs, and
the server still checks those exact IDs.

## QOL Unknown compatibility

QOL Unknown can remain installed for saves and non-crafting features.
Crafting Tweaks is compatible with QOL Unknown 1.1.9 and:

- removes QOL's `RefreshRecipeList` prefix for both the current owner
  (`org.bepinex.plugins.qol.misc.recipefilter`) and the legacy owner
  (`org.bepinex.plugins.qol.misc`);
- routes QOL's item-filter recipe-list helper (`RefreshRecipeListForItem`)
  through Crafting Tweaks;
- disables and unpatches QOL Bulk Crafting, Crafting Preview, and Additional
  Recipe Options (`qol_craft_uncrafted`) if loaded, including the preview
  module's ingredient-lookup, favourite-bookmark, and uncrafted-filter patches
  and the 1.1.9 pinned-recipe HUD patch
  (`org.bepinex.plugins.qol.pinnedrecipe`);
- disables QOL crafting modules early (`PlayerPrefs` before QOL initializes,
  plus `QoLModuleManager` cache updates if QOL is already loaded) so QOL does
  not build its own crafting UI or recipe list;
- marks QOL Bulk Crafting and Crafting Preview in the Geofruit settings list as
  superseded, and marks Additional Recipe Options (`qol.game.additionalrecipes`)
  in QOL's ModOptions `SettingsMenu` tabs (plus the legacy Geofruit row for
  older QOL builds that still expose it);
- suppresses duplicate condition bars.

Crafting Tweaks also takes over QOL 1.1.9's crafted-result placement so bullets
go into the equipped bandolier when it can hold them.

`BioChemAutoCraft` is separate and may remain installed.

## Configuration

Runtime file:

```text
BepInEx\config\kef.casualtiesunknown.craftingtweaks.cfg
```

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

`AvailabilityScanMode`:

- `Vanilla` - per-recipe vanilla-style checks for debugging.
- `Basic` - one inventory/nearby snapshot per UI refresh.
- `HashMap` - additionally indexes the snapshot by item ID, quality, and
  liquid-container candidates.

`SavedRecipes` is managed by the heart button and saved immediately.

## Build and install

> **All game paths shown in this section are example paths.** Replace them with
> your actual Casualties Unknown installation path. The auto-detection commands
> do not require a path unless you want to override the detected location.

The supported installer auto-detects the full game through the Steam registry
or `CASUALTIES_UNKNOWN_DIR`:

```bat
build-and-install.bat
```

Or pass the game folder explicitly:

```bat
build-and-install.bat "D:\Steam\steamapps\common\Casualties Unknown"
```

Manual build also auto-detects the full game through the Steam registry,
`CASUALTIES_UNKNOWN_DIR`, or a sibling `Casualties Unknown` folder:

```powershell
dotnet build .\CraftingTweaks.csproj -c Release
```

Explicit game folder:

```powershell
dotnet build .\CraftingTweaks.csproj -c Release -p:GameDir="D:\Steam\steamapps\common\Casualties Unknown"
```

Demo compatibility build:

```powershell
dotnet build .\CraftingTweaks.csproj -c Release -p:GameDir="D:\Steam\steamapps\common\Casualties Unknown Demo"
```

Output:

```text
bin\Release\netstandard2.1\CraftingTweaks.dll
```

Install only one copy:

```text
BepInEx\plugins\CraftingTweaks\CraftingTweaks.dll
```

No `KefPluginRuntime.dll` is required.

The installer places exactly one copy in
`BepInEx\plugins\CraftingTweaks\CraftingTweaks.dll` and removes the old root-level
`BepInEx\plugins\CraftingTweaks.dll` copy if present.

Restart the game after installing. If a later overwrite fails with a
`user-mapped section` error, close the running game and copy the DLL again.

## Known limitations

- The auto-craft component allowlist is deliberately conservative. Deep chains
  can still stop when `FastPlannerDepth` is too small or a required intermediate
  result is not on the allowlist.
- Together's synced-item filtering is intentionally not applied; the server is
  the final authority.
- Multiplayer integration is runtime-reflective. If Together changes its public
  `CraftCommit.Request` surface, the mod falls back to the normal camera craft
  path.
- Pinned recipe ingredient text uses the game's condensed format; Crafting
  Tweaks auto-craft markers are shown in the selected recipe panel.

## License

MIT
