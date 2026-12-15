using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace CraftingTweaks;

internal static class CraftPlanFailureCache
{
    private const float CacheSeconds = 0.75f;
    private static readonly Dictionary<int, float> Expirations =
        new Dictionary<int, float>();

    internal static bool IsRecent(Recipe recipe)
    {
        if (recipe == null || !Expirations.TryGetValue(recipe.index, out float expiresAt))
        {
            return false;
        }

        if (Time.unscaledTime >= expiresAt)
        {
            Expirations.Remove(recipe.index);
            return false;
        }

        return true;
    }

    internal static void Mark(Recipe recipe)
    {
        if (recipe != null && recipe.index >= 0)
        {
            Expirations[recipe.index] = Time.unscaledTime + CacheSeconds;
        }
    }

    internal static void Clear()
    {
        Expirations.Clear();
    }
}

internal static class CraftPlanFailureGuard
{
    private static int recipeIndex = -1;
    private static int frame = -1;

    internal static void Mark(Recipe recipe)
    {
        recipeIndex = recipe != null ? recipe.index : -1;
        frame = Time.frameCount;
    }

    internal static bool Consume(Recipe recipe)
    {
        if (recipe == null || recipe.index != recipeIndex || Time.frameCount != frame)
        {
            return false;
        }

        recipeIndex = -1;
        frame = -1;
        return true;
    }
}

internal static class ComponentCraftPlanner
{
    // Keep automatic planning to known component-like outputs. Planning walks
    // recursively, but execution still crafts one deepest ready recipe at a
    // time and revalidates the real inventory after every result.
    private static readonly HashSet<string> AutoCraftableResults =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "woodscraps", "woodcube", "flexiglass", "casing", "flammablepowder",
            "woodpanel", "canvas", "rope", "stick", "string", "scrapcube",
            "scrappanel", "scraptube", "nails", "processedcopper", "bundleofwires",
            "titaniumslab", "titaniumsheet", "titaniumrod", "plasticchunk",
            "biochem", "opium", "fat", "rippeddressing", "bandage",
            "dressing", "rippable",
            // 1.1.0 component chains: charcoal (flare) and stonefruitopen (flammablepowder).
            "charcoal", "stonefruitopen"
        };

    private static readonly Dictionary<string, string[]> PreferredResultsForQuality =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["dressing"] = new[] { "bandage" },
            ["rippable"] = new[] { "canvas" }
        };

    internal static Recipe FindNextCraftStep(Recipe finalRecipe)
    {
        return FindNextCraftStep(finalRecipe, PlayerCamera.main?.body);
    }

    internal static Recipe FindNextCraftStep(Recipe finalRecipe, Body crafter)
    {
        if (finalRecipe == null || Recipes.recipes == null)
        {
            return null;
        }

        CraftingExecutionPlan plan = BuildExecutionPlan(finalRecipe, crafter,
            CraftingTweaksPlugin.PlannerMaxDepth);
        if (!plan.CanCraft || plan.IntermediateOperations.Count == 0)
        {
            return null;
        }

        Recipe next = plan.IntermediateOperations[0].Recipe;
        CraftingTweaksPlugin.Log?.LogInfo(
            $"QoL-style plan for {finalRecipe.simpleName}: {string.Join(" -> ", plan.IntermediateOperations.Select(op => op.Recipe?.simpleName ?? "<null>"))}");
        return next;
    }

    internal static PlanningContext CaptureContext(Body crafter)
    {
        return crafter == null ? null : new PlanningContext(InventorySimulation.Capture(crafter));
    }

    internal static PlanningContext CaptureContext(InventorySimulation simulation)
    {
        return simulation == null ? null : new PlanningContext(simulation);
    }

    internal static CraftingAvailability GetAvailability(Recipe recipe, PlanningContext context)
    {
        return GetAvailability(recipe, context, CraftingTweaksPlugin.PlannerMaxDepth);
    }

    internal static CraftingAvailability GetAvailability(Recipe recipe, PlanningContext context,
        int maxDepth)
    {
        CraftingAvailability availability = new CraftingAvailability();
        if (recipe == null)
        {
            return availability;
        }

        CraftingExecutionPlan plan = BuildExecutionPlan(recipe, context,
            maxDepth);
        availability.CanCraft = plan.CanCraft;
        availability.Direct = plan.CanCraft && plan.IntermediateOperations.Count == 0;
        availability.UsesAutoCraft = plan.CanCraft && plan.IntermediateOperations.Count > 0;
        return availability;
    }

    internal static CraftingAvailability GetAvailability(Recipe recipe, Body crafter)
    {
        CraftingAvailability availability = new CraftingAvailability();
        if (recipe == null)
        {
            return availability;
        }

        if (CraftingTweaksPlugin.ScanMode == CraftingTweaksPlugin.AvailabilityBackend.Vanilla)
        {
            availability.Direct = CraftingInventory.GetItemsForRecipe(crafter, recipe) != null;
            if (availability.Direct)
            {
                availability.CanCraft = true;
                return availability;
            }
        }

        CraftingExecutionPlan plan = BuildExecutionPlan(recipe, crafter,
            CraftingTweaksPlugin.PlannerMaxDepth);
        availability.Direct = plan.CanCraft && plan.IntermediateOperations.Count == 0;
        if (availability.Direct)
        {
            availability.CanCraft = true;
            return availability;
        }

        availability.CanCraft = plan.CanCraft;
        availability.UsesAutoCraft = plan.CanCraft && plan.IntermediateOperations.Count > 0;
        return availability;
    }

    internal static IngredientDisplayContext CreateIngredientDisplayContext(Body crafter)
    {
        return crafter == null
            ? null
            : new IngredientDisplayContext(InventorySimulation.Capture(crafter));
    }

    internal static IngredientDisplayContext CreateIngredientDisplayContext(PlanningContext context)
    {
        return context == null
            ? null
            : new IngredientDisplayContext(context.CreateSimulation());
    }

    internal static CraftingIngredientAvailability TryConsumeIngredientForDisplay(
        RecipeItem ingredient, IngredientDisplayContext context)
    {
        if (ingredient == null || context == null)
        {
            return CraftingIngredientAvailability.Missing;
        }

        if (context.Simulation.FindAndUse(ingredient) != null)
        {
            return CraftingIngredientAvailability.Available;
        }

        CraftingExecutionPlan scratchPlan = new CraftingExecutionPlan();
        if (!TryCraftMissingIngredient(ingredient, context.Simulation,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), 1,
                CraftingTweaksPlugin.PlannerMaxDepth, scratchPlan))
        {
            return CraftingIngredientAvailability.Missing;
        }

        return context.Simulation.FindAndUse(ingredient) != null
            ? CraftingIngredientAvailability.AutoCraftable
            : CraftingIngredientAvailability.Missing;
    }

    private static CraftingExecutionPlan BuildExecutionPlan(Recipe recipe, Body crafter,
        int maxDepth)
    {
        return BuildExecutionPlan(recipe, CaptureContext(crafter), maxDepth);
    }

    private static CraftingExecutionPlan BuildExecutionPlan(Recipe recipe, PlanningContext context,
        int maxDepth)
    {
        CraftingExecutionPlan plan = new CraftingExecutionPlan();
        if (recipe == null || context == null)
        {
            return plan;
        }

        InventorySimulation simulation = context.CreateSimulation();
        HashSet<string> activeChain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        plan.CanCraft = TryPlanSingleCraft(recipe, simulation, activeChain, 0,
            Mathf.Clamp(maxDepth, 0, 8), plan);
        return plan;
    }

    private static bool TryPlanSingleCraft(Recipe recipe, InventorySimulation simulation,
        HashSet<string> activeChain, int depth, int maxDepth, CraftingExecutionPlan plan)
    {
        if (recipe == null || simulation == null || depth > maxDepth)
        {
            return false;
        }

        foreach (RecipeItem ingredient in recipe.items)
        {
            if (simulation.FindAndUse(ingredient) != null)
            {
                continue;
            }

            if (!TryCraftMissingIngredient(ingredient, simulation, activeChain, depth + 1,
                    maxDepth, plan))
            {
                return false;
            }

            if (simulation.FindAndUse(ingredient) == null)
            {
                return false;
            }
        }

        simulation.AddRecipeResult(recipe);
        return true;
    }

    private static bool TryCraftMissingIngredient(RecipeItem missingIngredient,
        InventorySimulation simulation, HashSet<string> activeChain, int depth,
        int maxDepth, CraftingExecutionPlan plan)
    {
        if (depth > maxDepth)
        {
            return false;
        }

        string resultId = AutoCraftResultId(missingIngredient);
        if (string.IsNullOrEmpty(resultId) || activeChain.Contains(resultId))
        {
            return false;
        }

        foreach (Recipe sourceRecipe in FindRecipesForResult(resultId, missingIngredient))
        {
            // Try each candidate on a clone so a failed recipe cannot leave
            // consumed ingredients or partial plan steps behind.
            InventorySimulation trialSimulation = simulation.Clone();
            CraftingExecutionPlan trialPlan = new CraftingExecutionPlan();

            activeChain.Add(resultId);
            bool planned;
            try
            {
                planned = TryPlanSingleCraft(sourceRecipe, trialSimulation, activeChain, depth,
                    maxDepth, trialPlan);
            }
            finally
            {
                activeChain.Remove(resultId);
            }

            if (!planned || !trialSimulation.CanUse(missingIngredient))
            {
                // The candidate recipe can be made, but its result may still
                // not satisfy the outer requirement (for example a 10 mL
                // Bio-chem result for a 25 mL requirement). Try the next
                // candidate before committing anything.
                continue;
            }

            trialPlan.IntermediateOperations.Add(new CraftingPlanOperation(sourceRecipe));
            simulation.CopyFrom(trialSimulation);
            plan.IntermediateOperations.AddRange(trialPlan.IntermediateOperations);
            return true;
        }

        return false;
    }

    private static string AutoCraftResultId(RecipeItem ingredient)
    {
        string resultId = ingredient?.specific == true ? ingredient.specificId : ingredient?.quality?.id;
        return !string.IsNullOrEmpty(resultId) && AutoCraftableResults.Contains(resultId)
            ? resultId
            : null;
    }

    private static IEnumerable<Recipe> FindRecipesForResult(string resultId,
        RecipeItem missingIngredient)
    {
        if (Recipes.recipes == null || string.IsNullOrEmpty(resultId))
        {
            yield break;
        }

        IEnumerable<Recipe> candidates = Recipes.recipes;
        if (missingIngredient?.specific == false &&
            missingIngredient.quality != null &&
            PreferredResultsForQuality.TryGetValue(missingIngredient.quality.id, out string[] preferred))
        {
            candidates = preferred
                .Select(id => Recipes.recipes.FirstOrDefault(recipe =>
                    recipe?.result != null &&
                    string.Equals(recipe.result.id, id, StringComparison.OrdinalIgnoreCase)))
                .Where(recipe => recipe != null)
                .Concat(Recipes.recipes.Where(recipe => recipe?.result != null &&
                    !preferred.Contains(recipe.result.id, StringComparer.OrdinalIgnoreCase)));
        }

        HashSet<int> seen = new HashSet<int>();
        foreach (Recipe candidate in candidates)
        {
            if (candidate == null || !seen.Add(candidate.index) ||
                !RecipeResultMatchesIngredient(candidate, missingIngredient))
            {
                continue;
            }

            yield return candidate;
        }
    }

    private static bool RecipeResultMatchesIngredient(Recipe candidate, RecipeItem missingIngredient)
    {
        if (candidate?.result == null || missingIngredient == null || !candidate.visible ||
            candidate.result.isLiquid != missingIngredient.isLiquid)
        {
            return false;
        }

        if (RecipeCompatibility.IsIgnored(missingIngredient, candidate.result.id))
        {
            return false;
        }

        if (missingIngredient.specific)
        {
            if (!string.Equals(candidate.result.id, missingIngredient.specificId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return missingIngredient.isLiquid ||
                   RecipeCompatibility.CanUseNonLiquid(missingIngredient,
                       candidate.result.resultCondition,
                       RecipeCompatibility.ResultDestroyAtZero(candidate.result.id));
        }

        if (missingIngredient.isLiquid)
        {
            return Liquids.Registry.TryGetValue(candidate.result.id, out LiquidType liquid) &&
                   GetQualityThatMeetsCriteria(missingIngredient.quality,
                       liquid.GetScaledQualities(candidate.result.resultCondition)) != null;
        }

        return RecipeCompatibility.CanUseNonLiquid(missingIngredient,
                   candidate.result.resultCondition,
                   RecipeCompatibility.ResultDestroyAtZero(candidate.result.id)) &&
               Item.GlobalItems != null &&
               Item.GlobalItems.TryGetValue(candidate.result.id, out ItemInfo info) &&
               info != null &&
               GetQualityThatMeetsCriteria(missingIngredient.quality, info.qualities) != null;
    }

    private static CraftingQuality GetQualityThatMeetsCriteria(CraftingQuality target,
        List<CraftingQuality> qualities)
    {
        if (target == null || qualities == null)
        {
            return null;
        }

        return qualities.FirstOrDefault(quality =>
            quality.id == target.id && quality.amount >= target.amount);
    }

    private sealed class CraftingExecutionPlan
    {
        internal bool CanCraft;
        internal readonly List<CraftingPlanOperation> IntermediateOperations =
            new List<CraftingPlanOperation>();
    }

    internal sealed class CraftingAvailability
    {
        internal bool Direct;
        internal bool CanCraft;
        internal bool UsesAutoCraft;
    }

    internal enum CraftingIngredientAvailability
    {
        Missing,
        Available,
        AutoCraftable
    }

    internal sealed class IngredientDisplayContext
    {
        internal readonly InventorySimulation Simulation;

        internal IngredientDisplayContext(InventorySimulation simulation)
        {
            Simulation = simulation;
        }
    }

    internal sealed class PlanningContext
    {
        private readonly InventorySimulation snapshot;

        internal PlanningContext(InventorySimulation snapshot)
        {
            this.snapshot = snapshot;
        }

        internal InventorySimulation CreateSimulation()
        {
            return snapshot?.Clone();
        }
    }

    private sealed class CraftingPlanOperation
    {
        internal readonly Recipe Recipe;

        internal CraftingPlanOperation(Recipe recipe)
        {
            Recipe = recipe;
        }
    }

    internal sealed class InventorySimulation
    {
        private readonly List<SimulatedItem> items = new List<SimulatedItem>();
        private readonly bool useIndexes;
        private readonly Dictionary<string, List<SimulatedItem>> itemsById;
        private readonly Dictionary<string, List<SimulatedItem>> itemsByQuality;
        private readonly List<SimulatedItem> liquidContainers;

        internal InventorySimulation()
            : this(CraftingTweaksPlugin.UseHashMapInventoryMatching)
        {
        }

        private InventorySimulation(bool useIndexes)
        {
            this.useIndexes = useIndexes;
            if (!useIndexes)
            {
                return;
            }

            itemsById = new Dictionary<string, List<SimulatedItem>>(StringComparer.OrdinalIgnoreCase);
            itemsByQuality = new Dictionary<string, List<SimulatedItem>>(StringComparer.OrdinalIgnoreCase);
            liquidContainers = new List<SimulatedItem>();
        }

        internal static InventorySimulation Capture(Body body)
        {
            if (body == null)
            {
                return new InventorySimulation();
            }

            return FromItems(CraftingInventory.AccessibleItems(body));
        }

        internal static InventorySimulation FromItems(IEnumerable<Item> sourceItems)
        {
            return FromItems(sourceItems, CraftingTweaksPlugin.UseHashMapInventoryMatching);
        }

        internal static InventorySimulation FromItems(IEnumerable<Item> sourceItems, bool useIndexes)
        {
            InventorySimulation simulation = new InventorySimulation(useIndexes);
            if (sourceItems == null)
            {
                return simulation;
            }

            foreach (Item item in sourceItems)
            {
                simulation.AddItem(item);
            }

            return simulation;
        }

        internal InventorySimulation Clone()
        {
            InventorySimulation clone = new InventorySimulation(useIndexes);
            foreach (SimulatedItem item in items)
            {
                clone.AddSimulatedItem(item.Clone());
            }

            return clone;
        }

        internal void CopyFrom(InventorySimulation other)
        {
            if (other == null)
            {
                return;
            }

            items.Clear();
            itemsById?.Clear();
            itemsByQuality?.Clear();
            liquidContainers?.Clear();

            foreach (SimulatedItem item in other.items)
            {
                AddSimulatedItem(item.Clone());
            }
        }

        internal SimulatedItem FindAndUse(RecipeItem ingredient)
        {
            SimulatedItem item = FindMatchingItem(ingredient);
            if (item == null)
            {
                return null;
            }

            UseItem(ingredient, item);
            return item;
        }

        internal bool CanUse(RecipeItem ingredient)
        {
            return FindMatchingItem(ingredient) != null;
        }

        internal void AddRecipeResult(Recipe recipe)
        {
            if (recipe?.result == null)
            {
                return;
            }

            if (recipe.result.isLiquid)
            {
                AddSimulatedItem(SimulatedItem.FromLiquidResult(recipe.result.id,
                    recipe.result.resultCondition));
                return;
            }

            int amount = Mathf.Max(1, recipe.result.amount);
            for (int i = 0; i < amount; i++)
            {
                AddSimulatedItem(SimulatedItem.FromResult(recipe.result.id,
                    recipe.result.resultCondition));
            }
        }

        private void AddItem(Item item)
        {
            if (item != null && !items.Any(existing => existing.Actual == item))
            {
                AddSimulatedItem(SimulatedItem.FromItem(item));
            }
        }

        private void AddSimulatedItem(SimulatedItem item)
        {
            if (item == null)
            {
                return;
            }

            items.Add(item);
            if (!useIndexes)
            {
                return;
            }

            AddIndexed(itemsById, item.Id, item);
            foreach (CraftingQuality quality in item.Qualities)
            {
                AddIndexed(itemsByQuality, quality.id, item);
            }

            if (item.IsLiquidContainer)
            {
                liquidContainers.Add(item);
            }
        }

        private static void AddIndexed(Dictionary<string, List<SimulatedItem>> index,
            string key, SimulatedItem item)
        {
            if (index == null || string.IsNullOrEmpty(key))
            {
                return;
            }

            if (!index.TryGetValue(key, out List<SimulatedItem> bucket))
            {
                bucket = new List<SimulatedItem>();
                index[key] = bucket;
            }

            bucket.Add(item);
        }

        private SimulatedItem FindMatchingItem(RecipeItem ingredient)
        {
            if (ingredient == null)
            {
                return null;
            }

            foreach (SimulatedItem item in CandidateItems(ingredient))
            {
                if (item.Destroyed || item.Favourited)
                {
                    continue;
                }

                if (ingredient.isLiquid)
                {
                    if (MatchesLiquid(ingredient, item))
                    {
                        return item;
                    }

                    continue;
                }

                if (item.ContainerItemCount > 0 ||
                    RecipeCompatibility.IsIgnored(ingredient, item.Id) ||
                    !RecipeCompatibility.CanUseNonLiquid(ingredient, item.Condition,
                        item.DestroyAtZeroCondition))
                {
                    continue;
                }

                if (ingredient.specific)
                {
                    if (string.Equals(item.Id, ingredient.specificId, StringComparison.OrdinalIgnoreCase))
                    {
                        return item;
                    }
                }
                else if (GetQualityThatMeetsCriteria(ingredient.quality, item.Qualities) != null)
                {
                    return item;
                }
            }

            return null;
        }

        private IEnumerable<SimulatedItem> CandidateItems(RecipeItem ingredient)
        {
            if (!useIndexes || ingredient == null)
            {
                return items;
            }

            if (ingredient.isLiquid)
            {
                return liquidContainers;
            }

            if (ingredient.specific)
            {
                return itemsById.TryGetValue(ingredient.specificId ?? string.Empty,
                    out List<SimulatedItem> specificItems)
                    ? specificItems
                    : Enumerable.Empty<SimulatedItem>();
            }

            string qualityId = ingredient.quality?.id;
            return !string.IsNullOrEmpty(qualityId) &&
                   itemsByQuality.TryGetValue(qualityId, out List<SimulatedItem> qualityItems)
                ? qualityItems
                : Enumerable.Empty<SimulatedItem>();
        }

        private static bool MatchesLiquid(RecipeItem ingredient, SimulatedItem item)
        {
            if (ingredient == null || item == null || !item.IsLiquidContainer)
            {
                return false;
            }

            if (ingredient.specific)
            {
                return item.AmountOfLiquid(ingredient.specificId) >= ingredient.minimumCondition;
            }

            foreach (SimulatedLiquid liquid in item.Liquids)
            {
                if (Liquids.Registry.TryGetValue(liquid.Id, out LiquidType type) &&
                    GetQualityThatMeetsCriteria(ingredient.quality,
                        type.GetScaledQualities(liquid.Amount)) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static CraftingQuality GetQualityThatMeetsCriteria(CraftingQuality target,
            List<CraftingQuality> qualities)
        {
            if (target == null || qualities == null)
            {
                return null;
            }

            return qualities.FirstOrDefault(quality =>
                quality.id == target.id && quality.amount >= target.amount);
        }

        private static void UseItem(RecipeItem ingredient, SimulatedItem item)
        {
            if (ingredient == null || item == null)
            {
                return;
            }

            if (ingredient.isLiquid)
            {
                if (ingredient.specific)
                {
                    item.DrainLiquid(ingredient.specificId, ingredient.minimumCondition);
                    return;
                }

                foreach (SimulatedLiquid liquid in item.Liquids)
                {
                    if (!Liquids.Registry.TryGetValue(liquid.Id, out LiquidType type))
                    {
                        continue;
                    }

                    CraftingQuality matched = GetQualityThatMeetsCriteria(ingredient.quality,
                        type.GetScaledQualities(liquid.Amount));
                    if (matched != null && matched.amount > 0f)
                    {
                        item.DrainLiquid(liquid.Id, liquid.Amount * (ingredient.quality.amount / matched.amount));
                        return;
                    }
                }

                return;
            }

            if (ingredient.specific)
            {
                item.Condition -= ingredient.minimumCondition;
            }
            else
            {
                CraftingQuality matched = GetQualityThatMeetsCriteria(ingredient.quality, item.Qualities);
                if (matched != null && matched.amount > 0f)
                {
                    item.Condition -= ingredient.quality.amount / matched.amount;
                }
            }

            if (item.DestroyAtZeroCondition && item.Condition <= 0f)
            {
                item.Destroyed = true;
            }

            if (ingredient.destroyItem)
            {
                item.Destroyed = true;
            }
        }
    }

    internal sealed class SimulatedItem
    {
        internal Item Actual;
        internal string Id;
        internal float Condition;
        internal bool Destroyed;
        internal bool Favourited;
        internal bool DestroyAtZeroCondition;
        internal int ContainerItemCount;
        internal bool IsLiquidContainer;
        internal readonly List<CraftingQuality> Qualities = new List<CraftingQuality>();
        internal readonly List<SimulatedLiquid> Liquids = new List<SimulatedLiquid>();

        internal static SimulatedItem FromItem(Item item)
        {
            SimulatedItem simulated = new SimulatedItem
            {
                Actual = item,
                Id = item.id,
                Condition = item.condition,
                Favourited = item.favourited,
                DestroyAtZeroCondition = item.Stats != null && item.Stats.destroyAtZeroCondition
            };

            if (item.Stats?.qualities != null)
            {
                foreach (CraftingQuality quality in item.Stats.qualities)
                {
                    simulated.Qualities.Add(new CraftingQuality(quality.id, quality.amount));
                }
            }

            if (item.TryGetComponent(out Container container))
            {
                simulated.ContainerItemCount = container.itemCount;
            }

            if (item.TryGetComponent(out WaterContainerItem water))
            {
                simulated.IsLiquidContainer = true;
                foreach (LiquidStack liquid in water.stack)
                {
                    simulated.Liquids.Add(new SimulatedLiquid(liquid.liquidId, liquid.amount));
                }
            }

            return simulated;
        }

        internal static SimulatedItem FromResult(string id, float condition)
        {
            ItemInfo info = null;
            if (Item.GlobalItems != null)
            {
                Item.GlobalItems.TryGetValue(id, out info);
            }

            SimulatedItem simulated = new SimulatedItem
            {
                Id = id,
                Condition = condition,
                DestroyAtZeroCondition = info != null && info.destroyAtZeroCondition
            };

            if (info?.qualities != null)
            {
                foreach (CraftingQuality quality in info.qualities)
                {
                    simulated.Qualities.Add(new CraftingQuality(quality.id, quality.amount));
                }
            }

            return simulated;
        }

        internal static SimulatedItem FromLiquidResult(string id, float amount)
        {
            SimulatedItem simulated = new SimulatedItem
            {
                Id = id,
                Condition = 1f,
                IsLiquidContainer = true
            };

            if (amount > 0f)
            {
                simulated.Liquids.Add(new SimulatedLiquid(id, amount));
            }

            return simulated;
        }

        internal SimulatedItem Clone()
        {
            SimulatedItem clone = new SimulatedItem
            {
                Actual = Actual,
                Id = Id,
                Condition = Condition,
                Destroyed = Destroyed,
                Favourited = Favourited,
                DestroyAtZeroCondition = DestroyAtZeroCondition,
                ContainerItemCount = ContainerItemCount,
                IsLiquidContainer = IsLiquidContainer
            };

            foreach (CraftingQuality quality in Qualities)
            {
                clone.Qualities.Add(new CraftingQuality(quality.id, quality.amount));
            }

            foreach (SimulatedLiquid liquid in Liquids)
            {
                clone.Liquids.Add(new SimulatedLiquid(liquid.Id, liquid.Amount));
            }

            return clone;
        }

        internal float AmountOfLiquid(string id)
        {
            return Liquids.FirstOrDefault(stack =>
                string.Equals(stack.Id, id, StringComparison.OrdinalIgnoreCase))?.Amount ?? 0f;
        }

        internal void DrainLiquid(string id, float amount)
        {
            if (amount <= 0f)
            {
                return;
            }

            SimulatedLiquid liquid = Liquids.FirstOrDefault(stack =>
                string.Equals(stack.Id, id, StringComparison.OrdinalIgnoreCase));
            if (liquid == null)
            {
                return;
            }

            liquid.Amount -= Mathf.Min(liquid.Amount, amount);
            Liquids.RemoveAll(stack => stack.Amount < 0.5f);
        }
    }

    internal sealed class SimulatedLiquid
    {
        internal readonly string Id;
        internal float Amount;

        internal SimulatedLiquid(string id, float amount)
        {
            Id = id;
            Amount = amount;
        }
    }
}

internal static class CraftingInventory
{
    internal sealed class Snapshot
    {
        internal readonly List<Item> InventoryItems;
        internal readonly List<Item> AccessibleItems;
        internal readonly ComponentCraftPlanner.PlanningContext PlanningContext;

        internal Snapshot(List<Item> inventoryItems, List<Item> accessibleItems)
        {
            InventoryItems = inventoryItems ?? new List<Item>();
            AccessibleItems = accessibleItems ?? new List<Item>();
            PlanningContext = ComponentCraftPlanner.CaptureContext(
                ComponentCraftPlanner.InventorySimulation.FromItems(AccessibleItems));
        }
    }

    internal static Snapshot CaptureSnapshot(Body body)
    {
        List<Item> inventory = CaptureInventoryItems(body);
        List<Item> accessible = new List<Item>(inventory);
        if (body != null)
        {
            HashSet<int> seen = new HashSet<int>(accessible
                .Where(item => item != null)
                .Select(item => item.GetInstanceID()));
            Collider2D[] nearby = Physics2D.OverlapCircleAll(body.transform.position, 10f, LayerMask.GetMask("Item"));
            foreach (Collider2D collider in nearby)
            {
                if (collider != null && collider.TryGetComponent(out Item item) && item != null &&
                    body.DoPickupCheck(item, true) && seen.Add(item.GetInstanceID()) &&
                    (!MultiplayerCompat.IsSessionActive || MultiplayerCompat.IsReachAllowed(item, body)))
                {
                    accessible.Add(item);
                }
            }
        }

        return new Snapshot(inventory, accessible);
    }

    internal static List<Item> InventoryItems(Body body)
    {
        return CaptureInventoryItems(body);
    }

    private static List<Item> CaptureInventoryItems(Body body)
    {
        if (body == null)
        {
            return new List<Item>();
        }

        return body.GetAllItemsThorough()
            .Where(item => item != null)
            .GroupBy(item => item.GetInstanceID())
            .Select(group => group.First())
            .ToList();
    }

    internal static List<Item> AccessibleItems(Body body)
    {
        return CaptureSnapshot(body).AccessibleItems;
    }

    /// <summary>
    /// Ingredient matching equivalent to Recipe.GetItemsForRecipe. During a
    /// multiplayer session the shared mod replaces that method with its own
    /// reach-aware matcher, so use the same snapshot rules here instead.
    /// </summary>
    internal static List<Item> GetItemsForRecipe(Body body, Recipe recipe)
    {
        if (recipe == null)
        {
            return null;
        }

        if (body == null || !MultiplayerCompat.IsSessionActive)
        {
            return recipe.GetItemsForRecipe();
        }

        List<Item> matches = MatchRecipeIngredients(AccessibleItems(body), recipe,
            out bool complete);
        return complete ? matches : null;
    }

    /// <summary>
    /// Ingredient matching equivalent to Recipe.GetItemsForRecipeThorough.
    /// Missing requirements stay as null entries, as the game does.
    /// </summary>
    internal static List<Item> GetItemsForRecipeThorough(Body body, Recipe recipe)
    {
        if (recipe == null)
        {
            return null;
        }

        if (body == null || !MultiplayerCompat.IsSessionActive)
        {
            return recipe.GetItemsForRecipeThorough();
        }

        return MatchRecipeIngredients(AccessibleItems(body), recipe, out _);
    }

    private static List<Item> MatchRecipeIngredients(List<Item> items, Recipe recipe,
        out bool complete)
    {
        List<Item> candidates = items ?? new List<Item>();
        List<Item> exclusions = new List<Item>();
        List<Item> matches = new List<Item>();
        complete = true;

        foreach (RecipeItem requirement in recipe.items)
        {
            Item match = requirement.GetMatchingItem(candidates, exclusions);
            matches.Add(match);
            if (match == null)
            {
                complete = false;
                continue;
            }

            if (requirement.destroyItem && !requirement.isLiquid)
            {
                exclusions.Add(match);
            }
        }

        return matches;
    }

    internal static float ResultMetric(Body body, RecipeResult result)
    {
        if (result == null)
        {
            return 0f;
        }

        List<Item> items = AccessibleItems(body);
        if (!result.isLiquid)
        {
            return items.Count(item => string.Equals(item.id, result.id, StringComparison.OrdinalIgnoreCase));
        }

        float total = 0f;
        foreach (Item item in items)
        {
            if (item.TryGetComponent(out WaterContainerItem container))
            {
                total += container.AmountOf(result.id);
            }
        }

        return total;
    }

    internal static float ResultCountAvailable(Body body, RecipeResult result)
    {
        return ResultCountAvailable(AccessibleItems(body), result);
    }

    internal static float ResultCountAvailable(IEnumerable<Item> items, RecipeResult result)
    {
        if (result == null || items == null)
        {
            return 0f;
        }

        if (!result.isLiquid)
        {
            return items.Count(item => string.Equals(item.id, result.id, StringComparison.OrdinalIgnoreCase));
        }

        float total = 0f;
        foreach (Item item in items)
        {
            if (item.TryGetComponent(out WaterContainerItem container))
            {
                total += container.AmountOf(result.id);
            }
        }

        return total;
    }

    internal static float IngredientCountAvailable(Body body, RecipeItem ingredient)
    {
        return IngredientCountAvailable(AccessibleItems(body), ingredient);
    }

    internal static float IngredientCountAvailable(IEnumerable<Item> items, RecipeItem ingredient)
    {
        if (ingredient == null || items == null)
        {
            return 0f;
        }

        if (ingredient.isLiquid)
        {
            float total = 0f;
            foreach (Item item in items)
            {
                if (!item.TryGetComponent(out WaterContainerItem container))
                {
                    continue;
                }

                if (ingredient.specific)
                {
                    total += container.AmountOf(ingredient.specificId);
                }
                else if (ingredient.DoesUseItemType(item))
                {
                    total += container.CurrentTotal;
                }
            }

            return total;
        }

        // The UI counter is a total inventory count, not a "currently usable
        // for this requirement" count. Keep condition/noMax/destroy rules in
        // the planner instead of hiding damaged or fully repaired items here.
        return items.Count(item => ingredient.DoesUseItemType(item));
    }

    internal static string AvailabilitySignature(Body body)
    {
        if (body == null)
        {
            return string.Empty;
        }

        return AvailabilitySignature(CaptureSnapshot(body), body.skills.INT);
    }

    internal static string AvailabilitySignature(Snapshot snapshot, int intelligence)
    {
        if (snapshot == null)
        {
            return string.Empty;
        }

        StringBuilder builder = new StringBuilder();
        builder.Append("INT=").Append(intelligence).Append(';');
        foreach (Item item in snapshot.AccessibleItems
                     .OrderBy(item => item.GetInstanceID()))
        {
            builder.Append(item.GetInstanceID()).Append(':')
                .Append(item.id).Append(':')
                .Append(Mathf.RoundToInt(item.condition * 1000f)).Append(':')
                .Append(item.favourited ? 'F' : '-');

            if (item.TryGetComponent(out Container container))
            {
                builder.Append(":C").Append(container.itemCount);
            }

            if (item.TryGetComponent(out WaterContainerItem water))
            {
                builder.Append(":W");
                foreach (LiquidStack stack in water.stack.OrderBy(stack => stack.liquidId))
                {
                    builder.Append(stack.liquidId).Append('=')
                        .Append(Mathf.RoundToInt(stack.amount * 10f)).Append(',');
                }
            }

            builder.Append(';');
        }

        return builder.ToString();
    }

    internal static string RequirementKey(RecipeItem ingredient)
    {
        if (ingredient == null)
        {
            return string.Empty;
        }

        string kind = ingredient.isLiquid ? "L" : "I";
        string damaged = RecipeCompatibility.RequiresDamagedItem(ingredient) ? "|D" : string.Empty;
        if (ingredient.specific)
        {
            return kind + "|S|" + ingredient.specificId + damaged;
        }

        return kind + "|Q|" + (ingredient.quality?.id ?? string.Empty) + "|" +
            (ingredient.quality?.amount ?? 0f).ToString("R") + damaged;
    }

    internal static float RequirementUseAmount(RecipeItem ingredient)
    {
        return ingredient != null && ingredient.isLiquid
            ? ingredient.minimumCondition
            : 1f;
    }

    internal static void BioChemTotals(Body body, out float amount, out float capacity,
        out Item representativeContainer)
    {
        amount = 0f;
        capacity = 0f;
        representativeContainer = null;
        float representativeAmount = 0f;
        foreach (Item item in InventoryItems(body))
        {
            if (!item.TryGetComponent(out WaterContainerItem container))
            {
                continue;
            }

            float inContainer = container.AmountOf("biochem");
            if (inContainer <= 0f)
            {
                continue;
            }

            amount += inContainer;
            capacity += container.Capacity;
            if (representativeContainer == null || inContainer > representativeAmount)
            {
                representativeContainer = item;
                representativeAmount = inContainer;
            }
        }
    }
}
