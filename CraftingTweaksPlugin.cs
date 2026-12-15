using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CraftingTweaks;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class CraftingTweaksPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "kef.casualtiesunknown.craftingtweaks";
    public const string PluginName = "Crafting Tweaks";
    public const string PluginVersion = "0.2.26";

    internal static CraftingTweaksPlugin Instance;
    internal static bool IsLoaded;
    internal static ManualLogSource Log;
    internal static ConfigEntry<bool> ConditionBars;
    internal static ConfigEntry<bool> InventoryCounters;
    internal static ConfigEntry<bool> ComponentAutoCraft;
    internal static ConfigEntry<bool> BulkCrafting;
    internal static ConfigEntry<string> AvailabilityScanMode;
    internal static ConfigEntry<string> AutoCraftPlannerMode;
    internal static ConfigEntry<int> FastPlannerDepth;
    internal static ConfigEntry<int> RecipeRowsBuiltPerFrame;
    internal static ConfigEntry<bool> PrecomputeAvailabilityWhileClosed;
    internal static ConfigEntry<float> AvailabilityPrecomputeIntervalSeconds;
    internal static ConfigEntry<float> AvailabilityCacheMaxAgeSeconds;
    internal static ConfigEntry<bool> PrewarmRecipeRowsWhileClosed;
    internal static ConfigEntry<int> PrewarmedRecipeRowPoolSize;
    internal static ConfigEntry<int> RecipeRowsPrewarmedPerTick;
    internal static ConfigEntry<bool> CacheRecipeListRowsWhileClosed;
    internal static ConfigEntry<bool> BioChemGauge;
    internal static ConfigEntry<bool> AutoRefreshCraftingListOnInventoryChange;
    internal static ConfigEntry<string> QuickCraftRecipeKeys;

    private Harmony harmony;
    private float nextUiRefresh;
    private float nextAvailabilityRefresh;
    private string lastAvailabilitySignature;

    private void Awake()
    {
        Instance = this;
        Log = Logger;
        QolUnknownCompatibility.DisableQolCraftingModulesEarly(Logger);

        ConditionBars = Config.Bind("Display", "IngredientConditionBars", true,
            "Show the condition/fill bar beneath each selected crafting ingredient.");
        InventoryCounters = Config.Bind("Display", "InventoryCounters", true,
            "Show inventory totals beside recipe results and selected ingredients.");
        BioChemGauge = Config.Bind("Display", "BioChemGauge", true,
            "Show total Bio-chem fluid and the capacity of inventory containers currently holding it.");
        AutoRefreshCraftingListOnInventoryChange = Config.Bind("Display",
            "AutoRefreshCraftingListOnInventoryChange", false,
            "While the crafting panel is open, refresh recipe availability when inventory or liquid amounts change. Disabled by default to avoid surprise list rebuilds.");
        ComponentAutoCraft = Config.Bind("Crafting", "ComponentAutoCraft", true,
            "Recursively craft approved missing components before the selected recipe, using the normal game craft path for every step.");
        BulkCrafting = Config.Bind("Crafting", "BulkCrafting", true,
            "Show a simple craft amount selector and repeat the same normal craft path for the selected recipe.");
        AvailabilityScanMode = Config.Bind("Crafting", "AvailabilityScanMode", "Basic",
            "Recipe availability backend: Vanilla uses per-recipe vanilla checks for debugging; Basic captures inventory/nearby items once per UI refresh; HashMap also indexes that snapshot for faster matching.");
        AutoCraftPlannerMode = Config.Bind("Crafting", "AutoCraftPlannerMode", "Fast",
            "Fast caps recursive planning for low-lag crafting/list refreshes. Full uses the original deeper recursive planner.");
        FastPlannerDepth = Config.Bind("Crafting", "FastPlannerDepth", 2,
            "Maximum recursive component depth in Fast mode. 0 disables recursive component planning for profiling; 1 is cheapest; 2 keeps common chains like Bio-chem -> Wood cube -> Flimsy knife.");
        RecipeRowsBuiltPerFrame = Config.Bind("Performance", "RecipeRowsBuiltPerFrame", 14,
            "Maximum recipe row UI objects to create/reuse per frame while opening or rebuilding the crafting list. Lower values reduce menu-open spikes but fill the list over more frames.");
        PrecomputeAvailabilityWhileClosed = Config.Bind("Performance", "PrecomputeAvailabilityWhileClosed", true,
            "While the crafting panel is closed, capture a safe item snapshot on the main thread and precompute recipe availability on a worker. Opening the crafting panel can then read the cache instead of planning every visible recipe on the opening frame.");
        AvailabilityPrecomputeIntervalSeconds = Config.Bind("Performance",
            "AvailabilityPrecomputeIntervalSeconds", 0.5f,
            "How often to refresh the closed-menu availability cache.");
        AvailabilityCacheMaxAgeSeconds = Config.Bind("Performance", "AvailabilityCacheMaxAgeSeconds", 1.5f,
            "Maximum age of a closed-menu availability cache that may be used when opening the crafting panel. Craft execution still revalidates with the real inventory.");
        PrewarmRecipeRowsWhileClosed = Config.Bind("Performance", "PrewarmRecipeRowsWhileClosed", true,
            "While the crafting panel is closed, quietly create reusable recipe row UI objects so the next menu open does less Instantiate work.");
        PrewarmedRecipeRowPoolSize = Config.Bind("Performance", "PrewarmedRecipeRowPoolSize", 18,
            "Target number of hidden reusable recipe row objects to keep ready. 14 covers one visible page; a little extra helps during scroll/list churn.");
        RecipeRowsPrewarmedPerTick = Config.Bind("Performance", "RecipeRowsPrewarmedPerTick", 2,
            "Maximum recipe row UI objects to prewarm per closed-menu update tick. Lower values spread hidden setup over more time.");
        CacheRecipeListRowsWhileClosed = Config.Bind("Performance", "CacheRecipeListRowsWhileClosed", true,
            "Reuse the previously built recipe-list UI rows when reopening the same list with the same cached availability generation. This avoids releasing/rebinding rows on repeated menu opens.");
        ConfigEntry<string> legacySavedRecipes = Config.Bind("Quick crafts", "SavedRecipes", string.Empty,
            "Legacy Favorites storage; migrated automatically.");
        string migratedFavorites = legacySavedRecipes.Value;
        Config.Remove(legacySavedRecipes.Definition);
        ConfigEntry<int> legacyMaximum = Config.Bind("Quick crafts", "MaximumSavedRecipes", 8,
            "Legacy limit; removed in Crafting Tweaks 0.2.0.");
        Config.Remove(legacyMaximum.Definition);

        QuickCraftRecipeKeys = Config.Bind("Favorites", "SavedRecipes", migratedFavorites,
            "Saved recipe identities. Managed by the Favorites heart button in the crafting panel.");
        Config.Save();

        QuickCraftStore.Reload();
        QuickCraftRecipeKeys.SettingChanged += (_, _) =>
        {
            QuickCraftStore.Reload();
            CraftingTweaksUi.RefreshQuickCrafts(PlayerCamera.main);
        };

        harmony = new Harmony(PluginGuid);
        harmony.PatchAll();
        IsLoaded = true;
        CraftingTweaksRuntime.Initialize(RuntimeUpdate);
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded. Recursive component auto-craft: {ComponentAutoCraft.Value}. Availability scan: {ScanMode}. Planner mode: {AutoCraftPlannerMode.Value} depth {PlannerMaxDepth}.");
        CraftingTweaksRuntime.StartCoroutine(LogCraftPatchOrderAfterStartup());
    }

    internal enum AvailabilityBackend
    {
        Vanilla,
        Basic,
        HashMap
    }

    internal static AvailabilityBackend ScanMode
    {
        get
        {
            string value = AvailabilityScanMode?.Value ?? "Basic";
            if (string.Equals(value, "Vanilla", StringComparison.OrdinalIgnoreCase))
            {
                return AvailabilityBackend.Vanilla;
            }

            if (string.Equals(value, "Basic", StringComparison.OrdinalIgnoreCase))
            {
                return AvailabilityBackend.Basic;
            }

            return AvailabilityBackend.HashMap;
        }
    }

    internal static bool UseHashMapInventoryMatching => ScanMode == AvailabilityBackend.HashMap;

    internal static int RecipeRowsPerFrame => Mathf.Clamp(RecipeRowsBuiltPerFrame?.Value ?? 14, 4, 200);

    internal static int PlannerMaxDepth
    {
        get
        {
            if (string.Equals(AutoCraftPlannerMode?.Value, "Full", StringComparison.OrdinalIgnoreCase))
            {
                return 8;
            }

            return Mathf.Clamp(FastPlannerDepth?.Value ?? 2, 0, 8);
        }
    }

    private IEnumerator LogCraftPatchOrderAfterStartup()
    {
        // Other plugins load after this one. Waiting one frame reports the
        // real final ordering rather than the partial order during Awake.
        yield return null;
        QolUnknownCompatibility.Apply(harmony, Logger);
        LogPatchOrder(typeof(PlayerCamera), "RefreshRecipeList");
        LogPatchOrder(typeof(PlayerCamera), "TryCraft");
        LogPatchOrder(typeof(Recipe), "TryMake");
    }

    private void LogPatchOrder(Type type, string methodName)
    {
        System.Reflection.MethodInfo method = AccessTools.Method(type, methodName);
        Patches patches = Harmony.GetPatchInfo(method);
        if (patches == null)
        {
            Logger.LogWarning($"{type.Name}.{methodName} has no Harmony patch information.");
            return;
        }

        string prefixOrder = string.Join(" -> ", patches.Prefixes
            .OrderByDescending(prefix => prefix.priority)
            .Select(prefix => $"{prefix.owner}:{prefix.priority}"));
        Logger.LogInfo($"{type.Name}.{methodName} prefix order: {prefixOrder}");
        string postfixOrder = string.Join(" -> ", patches.Postfixes
            .OrderByDescending(postfix => postfix.priority)
            .Select(postfix => $"{postfix.owner}:{postfix.priority}"));
        Logger.LogInfo($"{type.Name}.{methodName} postfix order: {postfixOrder}");
    }

    private void RuntimeUpdate()
    {
        PlayerCamera camera = PlayerCamera.main;
        bool panelOpen = camera != null && camera.craftingPanel != null &&
                         camera.craftingPanel.activeInHierarchy;

        if (panelOpen)
        {
            CraftingTweaksUi.TickDeferredRecipeListRefresh(camera);
        }

        if (Time.unscaledTime < nextUiRefresh)
        {
            return;
        }

        nextUiRefresh = Time.unscaledTime + 0.25f;
        if (panelOpen)
        {
            CraftingTweaksUi.RefreshDynamic(camera);
            CraftingTweaksUi.TickMultiplayerRecipeRefresh(camera);
            if (AutoRefreshCraftingListOnInventoryChange.Value)
            {
                RefreshCraftingListWhenInventoryChanges(camera);
            }
        }
        else
        {
            lastAvailabilitySignature = null;
            CraftingTweaksUi.ResetMultiplayerRecipeRefresh();
            CraftingAvailabilityCache.Tick(camera);
            CraftingTweaksUi.PrewarmRecipeRowPool(camera);
        }
    }

    private void RefreshCraftingListWhenInventoryChanges(PlayerCamera camera)
    {
        if (CraftingSequence.InProgress || Time.unscaledTime < nextAvailabilityRefresh)
        {
            return;
        }

        nextAvailabilityRefresh = Time.unscaledTime + 0.75f;
        string signature = CraftingInventory.AvailabilitySignature(camera.body);
        if (signature == lastAvailabilitySignature)
        {
            return;
        }

        lastAvailabilitySignature = signature;
        camera.RefreshRecipeList();
    }

    internal static void StartComponentSequence(PlayerCamera camera, int finalRecipeIndex,
        int displayRecipeIndex = -1, int amount = 1)
    {
        if (!IsLoaded || ReferenceEquals(Instance, null) || CraftingSequence.InProgress)
        {
            camera?.PlayUISound(PlayerCamera.UISoundType.Deny);
            return;
        }

        if (displayRecipeIndex < 0)
        {
            displayRecipeIndex = finalRecipeIndex;
        }

        CraftingTweaksRuntime.StartCoroutine(CraftingSequence.Run(camera, finalRecipeIndex,
            displayRecipeIndex, amount));
    }

    private void OnDestroy()
    {
        Logger.LogInfo("Plugin component destroyed; Crafting Tweaks runtime callbacks remain active.");
    }
}

internal static class QuickCraftStore
{
    private static readonly List<string> Saved = new List<string>();

    internal static IEnumerable<string> Keys => Saved;

    internal static void Reload()
    {
        Saved.Clear();
        string raw = CraftingTweaksPlugin.QuickCraftRecipeKeys?.Value ?? string.Empty;
        foreach (string key in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = key.Trim();
            if (!Saved.Contains(trimmed))
            {
                Saved.Add(trimmed);
            }
        }
    }

    internal static string KeyFor(Recipe recipe)
    {
        if (recipe?.result == null)
        {
            return string.Empty;
        }

        string ingredients = string.Join(",", recipe.items.Select(item =>
            item.specific
                ? (item.isLiquid ? "L:" : "I:") + item.specificId
                : "Q:" + (item.quality?.id ?? string.Empty)));
        return string.Join("|",
            recipe.result.isLiquid ? "L" : "I",
            recipe.result.id,
            recipe.result.resultCondition.ToString("R", CultureInfo.InvariantCulture),
            recipe.result.amount.ToString(CultureInfo.InvariantCulture),
            recipe.isRepair ? "R" : "N",
            ingredients);
    }

    internal static bool Contains(Recipe recipe) => Saved.Contains(KeyFor(recipe));

    internal static bool Toggle(Recipe recipe)
    {
        string key = KeyFor(recipe);
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (!Saved.Remove(key))
        {
            Saved.Add(key);
        }

        CraftingTweaksPlugin.QuickCraftRecipeKeys.Value = string.Join(";", Saved);
        CraftingTweaksPlugin.QuickCraftRecipeKeys.ConfigFile.Save();
        return true;
    }

    internal static List<Recipe> ResolveRecipes()
    {
        List<Recipe> result = new List<Recipe>();
        if (Recipes.recipes == null)
        {
            return result;
        }

        foreach (string key in Saved)
        {
            Recipe recipe = Recipes.recipes.FirstOrDefault(candidate => KeyFor(candidate) == key);
            if (recipe != null)
            {
                result.Add(recipe);
            }
        }

        return result;
    }
}

internal static class FavoriteCraftOverride
{
    private static string armedRecipeKey;

    internal static bool IsArmed(Recipe recipe) =>
        recipe != null && armedRecipeKey == QuickCraftStore.KeyFor(recipe);

    internal static void Toggle(Recipe recipe)
    {
        string key = QuickCraftStore.KeyFor(recipe);
        armedRecipeKey = armedRecipeKey == key ? null : key;
    }

    internal static void Consume(Recipe recipe)
    {
        if (IsArmed(recipe))
        {
            armedRecipeKey = null;
        }
    }
}

internal static class BulkCraftSelection
{
    private const int MaxAmount = 99;
    private static int recipeIndex = -1;
    private static int amount = 1;

    internal static int AmountFor(PlayerCamera camera)
    {
        int selected = camera?.selectedRecipe ?? -1;
        if (selected != recipeIndex)
        {
            recipeIndex = selected;
            amount = 1;
        }

        return amount;
    }

    internal static void Adjust(PlayerCamera camera, int delta)
    {
        AmountFor(camera);
        amount = Mathf.Clamp(amount + delta, 1, MaxAmount);
    }

    internal static void Set(PlayerCamera camera, int value)
    {
        AmountFor(camera);
        amount = Mathf.Clamp(value, 1, MaxAmount);
    }
}

internal sealed class FavoriteIngredientScope : IDisposable
{
    private readonly List<Item> favorites;
    private bool disposed;

    private FavoriteIngredientScope(List<Item> favorites)
    {
        this.favorites = favorites;
        foreach (Item item in favorites)
        {
            if (item)
            {
                item.favourited = false;
            }
        }
    }

    internal static FavoriteIngredientScope Begin(PlayerCamera camera)
    {
        return new FavoriteIngredientScope(CraftingInventory.AccessibleItems(camera?.body)
            .Where(item => item != null && item.favourited)
            .ToList());
    }

    internal static bool CanCraft(PlayerCamera camera, Recipe recipe)
    {
        using (FavoriteIngredientScope scope = Begin(camera))
        {
            return CraftingInventory.GetItemsForRecipe(camera?.body, recipe) != null;
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        foreach (Item item in favorites)
        {
            if (item)
            {
                item.favourited = true;
            }
        }
    }
}

internal static class CraftingSequence
{
    private const float CraftStepTimeoutSeconds = 4f;

    internal static bool InProgress { get; private set; }
    internal static int FinalRecipeIndex { get; private set; } = -1;
    internal static bool InternalCraftCall { get; set; }

    internal static IEnumerator Run(PlayerCamera camera, int finalRecipeIndex,
        int displayRecipeIndex, int requestedAmount)
    {
        if (camera == null || Recipes.recipes == null || finalRecipeIndex < 0 ||
            finalRecipeIndex >= Recipes.recipes.Count)
        {
            yield break;
        }

        InProgress = true;
        FinalRecipeIndex = finalRecipeIndex;
        int remaining = Mathf.Max(1, requestedAmount);
        int completed = 0;
        bool inventoryChanged = false;

        try
        {
            while (remaining > 0)
            {
                bool craftedOne = false;
                for (int step = 0; step < 32; step++)
                {
                    Recipe finalRecipe = Recipes.recipes[finalRecipeIndex];
                    bool direct = CraftingInventory.GetItemsForRecipe(camera.body, finalRecipe) != null;
                    bool favoriteDirect = remaining == requestedAmount &&
                        FavoriteCraftOverride.IsArmed(finalRecipe) &&
                        FavoriteIngredientScope.CanCraft(camera, finalRecipe);

                    if (direct || favoriteDirect)
                    {
                        bool accepted = false;
                        yield return CraftOneStep(camera, finalRecipeIndex, displayRecipeIndex,
                            finalRecipe, favoriteDirect, remaining > 1, value => accepted = value);
                        if (!accepted)
                        {
                            break;
                        }

                        completed++;
                        remaining--;
                        craftedOne = true;
                        inventoryChanged = true;
                        break;
                    }

                    if (!CraftingTweaksPlugin.ComponentAutoCraft.Value ||
                        CraftPlanFailureCache.IsRecent(finalRecipe))
                    {
                        break;
                    }

                    Recipe intermediate = ComponentCraftPlanner.FindNextCraftStep(finalRecipe, camera.body);
                    if (intermediate == null)
                    {
                        CraftPlanFailureCache.Mark(finalRecipe);
                        CraftingTweaksPlugin.Log?.LogWarning(
                            $"Component auto-craft stopped for {finalRecipe.simpleName}; QoL-style planner found no executable intermediate.");
                        break;
                    }

                    CraftingTweaksPlugin.Log?.LogInfo(
                        $"Component auto-craft step {step + 1}: {intermediate.simpleName} for {finalRecipe.simpleName}.");

                    bool progressed = false;
                    yield return CraftOneStep(camera, intermediate.index, displayRecipeIndex,
                        intermediate, false, true, value => progressed = value);
                    if (!progressed)
                    {
                        break;
                    }

                    inventoryChanged = true;
                }

                if (!craftedOne)
                {
                    break;
                }
            }

            if (completed <= 0)
            {
                camera.PlayUISound(PlayerCamera.UISoundType.Deny);
            }
            else if (completed < requestedAmount)
            {
                camera.PlayUISound(PlayerCamera.UISoundType.Deny);
                CraftingTweaksPlugin.Log?.LogInfo(
                    $"Bulk craft stopped after {completed}/{requestedAmount} crafts; no further craft path was available.");
            }
        }
        finally
        {
            InProgress = false;
            FinalRecipeIndex = -1;
            InternalCraftCall = false;
            if (camera && inventoryChanged)
            {
                camera.selectedRecipe = displayRecipeIndex;
                camera.RefreshCurrentlySelectedRecipe();
                CraftingTweaksUi.NotifyCraftCompleted();
            }
        }
    }

    private static IEnumerator CraftOneStep(PlayerCamera camera, int craftRecipeIndex,
        int displayRecipeIndex, Recipe recipe, bool allowFavoriteOverride,
        bool waitForResult, Action<bool> completedCallback)
    {
        if (MultiplayerCompat.CanUseCraftRequest)
        {
            CraftingTweaksUi.NotifyCraftStarted();
            bool pending;
            bool accepted = false;
            string reason = string.Empty;
            bool started;
            FavoriteIngredientScope favoriteScope = null;

            try
            {
                if (allowFavoriteOverride && FavoriteCraftOverride.IsArmed(recipe))
                {
                    favoriteScope = FavoriteIngredientScope.Begin(camera);
                }

                started = MultiplayerCompat.TryRequestCraft(camera, recipe,
                    out pending, out accepted, out reason);

                if (started && favoriteScope != null && (pending || accepted))
                {
                    FavoriteCraftOverride.Consume(recipe);
                    CraftingTweaksUi.RefreshRail(camera);
                }
            }
            finally
            {
                favoriteScope?.Dispose();
            }

            if (!started)
            {
                bool fallbackProgressed = false;
                yield return CraftThroughCamera(camera, craftRecipeIndex, displayRecipeIndex,
                    recipe, waitForResult, value => fallbackProgressed = value);
                if (fallbackProgressed)
                {
                    CraftPlanFailureCache.Clear();
                }

                completedCallback?.Invoke(fallbackProgressed);
                yield break;
            }

            RestoreDisplayRecipe(camera, displayRecipeIndex, craftRecipeIndex);

            float deadline = Time.unscaledTime + CraftStepTimeoutSeconds;
            while (pending && Time.unscaledTime < deadline)
            {
                yield return null;
                if (!MultiplayerCompat.TryRequestCraft(camera, recipe,
                        out pending, out accepted, out reason))
                {
                    accepted = false;
                    break;
                }
            }

            if (pending)
            {
                reason = "timeout";
                accepted = false;
            }

            CraftingAvailabilityCache.Invalidate();
            CraftingTweaksUi.NotifyCraftCompleted();
            if (accepted)
            {
                CraftPlanFailureCache.Clear();
            }

            if (!accepted)
            {
                CraftingTweaksPlugin.Log?.LogWarning(
                    $"Together rejected craft {recipe.simpleName}: {reason}");
            }

            completedCallback?.Invoke(accepted);
            yield break;
        }

        bool progressed = false;
        yield return CraftThroughCamera(camera, craftRecipeIndex, displayRecipeIndex,
            recipe, waitForResult, value => progressed = value);
        if (progressed)
        {
            CraftPlanFailureCache.Clear();
        }

        completedCallback?.Invoke(progressed);
    }

    private static IEnumerator CraftThroughCamera(PlayerCamera camera, int craftRecipeIndex,
        int displayRecipeIndex, Recipe recipe, bool waitForResult, Action<bool> progressedCallback)
    {
        float before = CraftingInventory.ResultMetric(camera.body, recipe.result);

        InternalCraftCall = true;
        try
        {
            camera.selectedRecipe = craftRecipeIndex;
            camera.TryCraft();
        }
        finally
        {
            InternalCraftCall = false;
        }

        RestoreDisplayRecipe(camera, displayRecipeIndex, craftRecipeIndex);

        if (!waitForResult)
        {
            progressedCallback?.Invoke(true);
            yield break;
        }

        yield return WaitForCraftProgress(camera, recipe.result, before, recipe.simpleName,
            progressedCallback);
    }

    private static void RestoreDisplayRecipe(PlayerCamera camera, int displayRecipeIndex,
        int craftRecipeIndex)
    {
        if (displayRecipeIndex >= 0 && Recipes.recipes != null &&
            displayRecipeIndex < Recipes.recipes.Count)
        {
            camera.selectedRecipe = displayRecipeIndex;
            if (displayRecipeIndex != craftRecipeIndex)
            {
                camera.RefreshCurrentlySelectedRecipe();
            }
        }
    }

    private const float CraftResultPollIntervalSeconds = 0.1f;

    private static IEnumerator WaitForCraftProgress(PlayerCamera camera, RecipeResult result,
        float before, string recipeName, Action<bool> progressedCallback = null)
    {
        float deadline = Time.unscaledTime + CraftStepTimeoutSeconds;
        bool progressed = CraftingInventory.ResultMetric(camera.body, result) > before + 0.01f;
        float nextPollAt = Time.unscaledTime + CraftResultPollIntervalSeconds;
        while (!progressed && Time.unscaledTime < deadline)
        {
            yield return null;
            if (Time.unscaledTime < nextPollAt)
            {
                continue;
            }

            nextPollAt = Time.unscaledTime + CraftResultPollIntervalSeconds;
            progressed = CraftingInventory.ResultMetric(camera.body, result) > before + 0.01f;
        }

        if (!progressed)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"Craft stopped after {recipeName}; no result appeared within the multiplayer-safe wait window.");
        }

        progressedCallback?.Invoke(progressed);
    }
}
