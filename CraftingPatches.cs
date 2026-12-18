using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CraftingTweaks;

[HarmonyPatch(typeof(PlayerCamera), "Start")]
internal static class PlayerCameraStartPatch
{
    private static void Postfix(PlayerCamera __instance)
    {
        CraftingTweaksUi.Ensure(__instance);
    }
}

[HarmonyPatch(typeof(PlayerCamera), "RefreshCurrentlySelectedRecipe")]
[HarmonyAfter("org.bepinex.plugins.qol.craftingpreview", "org.bepinex.plugins.qol.bulkcrafting")]
[HarmonyPriority(Priority.Last)]
internal static class RefreshSelectedRecipePatch
{
    [HarmonyPostfix]
    private static void Postfix(PlayerCamera __instance)
    {
        CraftingTweaksUi.RefreshSelectedRecipe(__instance);
    }
}

[HarmonyPatch(typeof(PlayerCamera), "RefreshRecipeList")]
internal static class RefreshRecipeListPatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    [HarmonyBefore("org.bepinex.plugins.qol.bulkcrafting", "CasualtiesMP")]
    private static bool Prefix(PlayerCamera __instance, ref bool __state)
    {
        __state = false;
        if (CraftingSequence.InProgress)
        {
            return false;
        }

        if (CraftingTweaksUi.ShouldSuppressRecipeListRefresh(__instance))
        {
            __state = true;
            return false;
        }

        try
        {
            bool handled = CraftingTweaksUi.TryRefreshRecipeListWithAutoCrafts(__instance);
            __state = handled;
            return !handled;
        }
        catch (Exception ex)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"Planner-aware recipe list failed; falling back to vanilla list: {ex.Message}");
            return true;
        }
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    [HarmonyAfter("org.bepinex.plugins.qol.bulkcrafting")]
    private static void Postfix(PlayerCamera __instance, bool __state)
    {
        if (CraftingSequence.InProgress || __state)
        {
            return;
        }

        CraftingTweaksUi.RefreshRecipeRows(__instance);
        CraftingTweaksUi.RefreshQuickCrafts(__instance);
    }
}

[HarmonyPatch(typeof(PlayerCamera), "TryCraft")]
[HarmonyBefore("org.bepinex.plugins.qol.bulkcrafting", "CasualtiesMP", "KrokoshaCasualtiesMP")]
[HarmonyPriority(Priority.First)]
internal static class TryCraftPatch
{
    [HarmonyPrefix]
    [HarmonyPriority(1000)]
    [HarmonyBefore("org.bepinex.plugins.qol.bulkcrafting", "CasualtiesMP", "KrokoshaCasualtiesMP")]
    private static bool Prefix(PlayerCamera __instance, ref FavoriteIngredientScope __state)
    {
        __state = null;
        CraftingTweaksPlugin.SuppressTogetherTryClick = false;
        if (__instance == null || Recipes.recipes == null || __instance.selectedRecipe < 0 ||
            __instance.selectedRecipe >= Recipes.recipes.Count)
        {
            return true;
        }

        Recipe recipe = Recipes.recipes[__instance.selectedRecipe];

        // Calls made by our sequence must flow into vanilla/KrokMP. Only the
        // final recipe is allowed to borrow favorited ingredients.
        if (CraftingSequence.InProgress)
        {
            if (!CraftingSequence.InternalCraftCall)
            {
                if (MultiplayerCompat.IsSessionActive)
                {
                    CraftingTweaksPlugin.SuppressTogetherTryClick = true;
                    CraftingSequence.RequestCancel();
                    __instance.DoAlert(
                        "Autocraft cancelled. An already-sent craft may still finish.", false);
                }
                else
                {
                    __instance.PlayUISound(PlayerCamera.UISoundType.Deny);
                }

                return false;
            }

            if (__instance.selectedRecipe == CraftingSequence.FinalRecipeIndex &&
                FavoriteCraftOverride.IsArmed(recipe))
            {
                __state = FavoriteIngredientScope.Begin(__instance);
                FavoriteCraftOverride.Consume(recipe);
            }

            CraftingTweaksUi.NotifyCraftAttempt(__instance,
                CraftingInventory.GetItemsForRecipe(__instance.body, recipe) != null);
            return true;
        }

        int bulkAmount = CraftingTweaksPlugin.BulkCrafting?.Value == true
            ? BulkCraftSelection.AmountFor(__instance)
            : 1;
        if (bulkAmount > 1)
        {
            CraftingTweaksPlugin.Log?.LogInfo(
                $"Bulk craft starting for {recipe.simpleName}; requested amount {bulkAmount}.");
            CraftingTweaksPlugin.SuppressTogetherTryClick = true;
            CraftingTweaksPlugin.StartComponentSequence(__instance, recipe.index,
                __instance.selectedRecipe, bulkAmount);
            return false;
        }

        if (FavoriteCraftOverride.IsArmed(recipe))
        {
            FavoriteIngredientScope testScope = FavoriteIngredientScope.Begin(__instance);
            if (CraftingInventory.GetItemsForRecipe(__instance.body, recipe) != null)
            {
                __state = testScope;
                FavoriteCraftOverride.Consume(recipe);
                CraftingTweaksUi.RefreshRail(__instance);
                CraftingTweaksUi.NotifyCraftAttempt(__instance, true);
                return true;
            }

            testScope.Dispose();
        }

        List<Item> directItems = CraftingInventory.GetItemsForRecipe(__instance.body, recipe);
        if (CraftingTweaksPlugin.ComponentAutoCraft?.Value == true && directItems == null)
        {
            if (CraftPlanFailureCache.IsRecent(recipe))
            {
                CraftPlanFailureGuard.Mark(recipe);
                CraftingTweaksUi.NotifyCraftAttempt(__instance, false);
                return true;
            }

            Recipe firstStep = ComponentCraftPlanner.FindNextCraftStep(recipe, __instance.body);
            if (firstStep != null)
            {
                CraftingTweaksPlugin.Log?.LogInfo(
                    $"Component auto-craft starting for {recipe.simpleName}; first QoL-style step is {firstStep.simpleName}.");
                CraftingTweaksPlugin.SuppressTogetherTryClick = true;
                CraftingTweaksPlugin.StartComponentSequence(__instance, recipe.index);
                return false;
            }

            CraftPlanFailureCache.Mark(recipe);
            CraftPlanFailureGuard.Mark(recipe);
            CraftingTweaksPlugin.Log?.LogDebug(
                $"Component auto-craft could not plan {recipe.simpleName} from PlayerCamera.TryCraft.");
        }

        CraftingTweaksUi.NotifyCraftAttempt(__instance, directItems != null);
        return true;
    }

    [HarmonyPostfix]
    private static void Postfix(PlayerCamera __instance, FavoriteIngredientScope __state)
    {
        __state?.Dispose();
        if (!CraftingTweaksUi.ConsumeCraftAttemptChanges(__instance))
        {
            return;
        }

        CraftingAvailabilityCache.Invalidate();
        CraftingTweaksUi.NotifyCraftCompleted();
        CraftingTweaksUi.RefreshAfterCraft(__instance);
    }

    [HarmonyFinalizer]
    private static Exception Finalizer(Exception __exception, FavoriteIngredientScope __state)
    {
        CraftingTweaksPlugin.SuppressTogetherTryClick = false;
        __state?.Dispose();
        return __exception;
    }
}

// Some crafting UI and compatibility mods call Recipe.TryMake directly. This
// is the authoritative game operation, so keep a guarded fallback here. Calls
// made by our own sequence pass through unchanged and remain multiplayer-safe
// because the sequence itself invokes PlayerCamera.TryCraft for every step.
[HarmonyPatch(typeof(Recipe), "TryMake")]
internal static class RecipeTryMakePatch
{
    [HarmonyPrefix]
    [HarmonyPriority(1000)]
    [HarmonyBefore("org.bepinex.plugins.qol.bulkcrafting", "CasualtiesMP", "KrokoshaCasualtiesMP")]
    private static bool Prefix(Recipe __instance)
    {
        if (__instance == null)
        {
            return true;
        }

        if (CraftingSequence.InProgress && !CraftingSequence.InternalCraftCall)
        {
            return false;
        }

        if (MultiplayerCompat.IsSessionActive)
        {
            PlayerCamera multiplayerCamera = PlayerCamera.main;
            if (multiplayerCamera != null)
            {
                CraftingTweaksPlugin.Log?.LogInfo(
                    $"Routing direct Recipe.TryMake for {__instance.simpleName} through the multiplayer craft sequence.");
                CraftingTweaksPlugin.StartComponentSequence(multiplayerCamera, __instance.index);
            }

            return false;
        }

        if (CraftingSequence.InProgress ||
            CraftingTweaksPlugin.ComponentAutoCraft == null ||
            !CraftingTweaksPlugin.ComponentAutoCraft.Value ||
            CraftingInventory.GetItemsForRecipe(PlayerCamera.main?.body, __instance) != null)
        {
            return true;
        }

        // PlayerCamera.TryCraft already tried to plan this same recipe in this
        // frame. Do not repeat the full inventory snapshot and recursive plan
        // from the Recipe.TryMake fallback.
        if (CraftPlanFailureGuard.Consume(__instance) ||
            CraftPlanFailureCache.IsRecent(__instance))
        {
            return true;
        }

        PlayerCamera camera = PlayerCamera.main;
        Recipe firstStep = ComponentCraftPlanner.FindNextCraftStep(__instance, camera?.body);
        if (camera == null || firstStep == null)
        {
            CraftPlanFailureCache.Mark(__instance);
            CraftingTweaksPlugin.Log?.LogDebug(
                $"Component auto-craft could not plan {__instance.simpleName} from Recipe.TryMake.");
            return true;
        }

        CraftingTweaksPlugin.Log?.LogInfo(
            $"Component auto-craft starting for {__instance.simpleName} via Recipe.TryMake; first QoL-style step is {firstStep.simpleName}.");
        CraftingTweaksPlugin.StartComponentSequence(camera, __instance.index);
        return false;
    }
}
