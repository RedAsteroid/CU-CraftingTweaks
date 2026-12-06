using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace CraftingTweaks;

internal static class CraftingAvailabilityCache
{
    private sealed class PendingBuild
    {
        internal Task<Dictionary<int, ComponentCraftPlanner.CraftingAvailability>> Task;
        internal CraftingInventory.Snapshot Snapshot;
        internal int BodyId;
        internal int Intelligence;
        internal CraftingTweaksPlugin.AvailabilityBackend ScanMode;
        internal int PlannerDepth;
        internal string Signature;
    }

    private static PendingBuild pending;
    private static Dictionary<int, ComponentCraftPlanner.CraftingAvailability> cachedAvailability;
    private static CraftingInventory.Snapshot cachedSnapshot;
    private static int cachedBodyId = -1;
    private static int cachedIntelligence = -1;
    private static CraftingTweaksPlugin.AvailabilityBackend cachedScanMode;
    private static int cachedPlannerDepth = -1;
    private static string cachedSignature;
    private static float cachedAt = -999f;
    private static float nextBuildAt;
    private static int cachedGeneration;

    internal static int CachedGeneration => cachedGeneration;

    internal static void Tick(PlayerCamera camera)
    {
        PublishFinishedBuildInternal();

        // Together changes reach and sync state continuously. A worker-built
        // snapshot is not a reliable source for the live recipe list.
        if (MultiplayerCompat.IsSessionActive)
        {
            return;
        }

        if (CraftingTweaksPlugin.PrecomputeAvailabilityWhileClosed?.Value != true ||
            CraftingSequence.InProgress ||
            camera?.body == null ||
            Recipes.recipes == null ||
            Time.unscaledTime < nextBuildAt ||
            pending != null)
        {
            return;
        }

        if (camera.craftingPanel != null && camera.craftingPanel.activeInHierarchy)
        {
            return;
        }

        // Vanilla availability calls back into Unity/physics. Keep that mode as
        // an explicit synchronous debug comparison rather than doing it on a worker.
        if (CraftingTweaksPlugin.ScanMode == CraftingTweaksPlugin.AvailabilityBackend.Vanilla)
        {
            return;
        }

        float interval = Mathf.Clamp(
            CraftingTweaksPlugin.AvailabilityPrecomputeIntervalSeconds?.Value ?? 0.5f,
            0.1f, 10f);
        nextBuildAt = Time.unscaledTime + interval;

        int bodyId = camera.body.GetInstanceID();
        int intelligence = camera.body.skills.INT;
        CraftingTweaksPlugin.AvailabilityBackend scanMode = CraftingTweaksPlugin.ScanMode;
        int plannerDepth = CraftingTweaksPlugin.PlannerMaxDepth;

        if (IsCacheCurrent(bodyId, intelligence, scanMode, plannerDepth,
                Mathf.Max(interval, CraftingTweaksPlugin.AvailabilityCacheMaxAgeSeconds?.Value ?? 1.5f) * 0.5f))
        {
            return;
        }

        StartBuild(camera, bodyId, intelligence, scanMode, plannerDepth);
    }

    internal static bool TryGet(PlayerCamera camera,
        out CraftingInventory.Snapshot snapshot,
        out IReadOnlyDictionary<int, ComponentCraftPlanner.CraftingAvailability> availability)
    {
        return TryGet(camera, false, out snapshot, out availability, out _);
    }

    internal static bool TryGet(PlayerCamera camera, bool allowStale,
        out CraftingInventory.Snapshot snapshot,
        out IReadOnlyDictionary<int, ComponentCraftPlanner.CraftingAvailability> availability,
        out bool stale)
    {
        PublishFinishedBuildInternal();
        snapshot = null;
        availability = null;
        stale = false;

        if (MultiplayerCompat.IsSessionActive)
        {
            return false;
        }

        if (CraftingTweaksPlugin.PrecomputeAvailabilityWhileClosed?.Value != true ||
            camera?.body == null ||
            cachedAvailability == null ||
            cachedSnapshot == null)
        {
            return false;
        }

        float maxAge = Mathf.Clamp(
            CraftingTweaksPlugin.AvailabilityCacheMaxAgeSeconds?.Value ?? 1.5f,
            0.1f, 30f);
        bool fresh = IsCacheCurrent(camera.body.GetInstanceID(), camera.body.skills.INT,
            CraftingTweaksPlugin.ScanMode, CraftingTweaksPlugin.PlannerMaxDepth, maxAge);
        if (!fresh)
        {
            float staleMaxAge = Mathf.Max(maxAge, 10f);
            bool compatibleStale = allowStale && IsCacheCurrent(camera.body.GetInstanceID(),
                camera.body.skills.INT, CraftingTweaksPlugin.ScanMode,
                CraftingTweaksPlugin.PlannerMaxDepth, staleMaxAge);
            if (!compatibleStale)
            {
                return false;
            }

            stale = true;
        }

        snapshot = cachedSnapshot;
        availability = cachedAvailability;
        return true;
    }

    internal static void Invalidate()
    {
        pending = null;
        cachedAvailability = null;
        cachedSnapshot = null;
        cachedSignature = null;
        cachedAt = -999f;
        cachedGeneration++;
    }

    private static void StartBuild(PlayerCamera camera, int bodyId, int intelligence,
        CraftingTweaksPlugin.AvailabilityBackend scanMode, int plannerDepth)
    {
        CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
        string signature = CraftingInventory.AvailabilitySignature(snapshot, intelligence);
        ComponentCraftPlanner.PlanningContext planningContext = snapshot.PlanningContext;
        List<Recipe> recipes = Recipes.GetVisibleRecipes(null)
            .Where(recipe => recipe != null)
            .ToList();

        pending = new PendingBuild
        {
            Snapshot = snapshot,
            BodyId = bodyId,
            Intelligence = intelligence,
            ScanMode = scanMode,
            PlannerDepth = plannerDepth,
            Signature = signature,
            Task = Task.Run(() => BuildAvailabilityMap(recipes, planningContext, plannerDepth))
        };
    }

    private static Dictionary<int, ComponentCraftPlanner.CraftingAvailability> BuildAvailabilityMap(
        List<Recipe> recipes, ComponentCraftPlanner.PlanningContext planningContext, int plannerDepth)
    {
        Dictionary<int, ComponentCraftPlanner.CraftingAvailability> result =
            new Dictionary<int, ComponentCraftPlanner.CraftingAvailability>();
        if (recipes == null || planningContext == null)
        {
            return result;
        }

        foreach (Recipe recipe in recipes)
        {
            if (recipe == null)
            {
                continue;
            }

            result[recipe.index] =
                ComponentCraftPlanner.GetAvailability(recipe, planningContext, plannerDepth);
        }

        return result;
    }

    private static bool PublishFinishedBuildInternal()
    {
        if (pending == null || !pending.Task.IsCompleted)
        {
            return false;
        }

        PendingBuild finished = pending;
        pending = null;
        if (finished.Task.IsFaulted)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"Availability precompute failed; menu refresh will compute synchronously. {finished.Task.Exception?.GetBaseException().Message}");
            return false;
        }

        bool sameLogicalSnapshot = cachedAvailability != null &&
                                   cachedSnapshot != null &&
                                   cachedBodyId == finished.BodyId &&
                                   cachedIntelligence == finished.Intelligence &&
                                   cachedScanMode == finished.ScanMode &&
                                   cachedPlannerDepth == finished.PlannerDepth &&
                                   string.Equals(cachedSignature, finished.Signature,
                                       StringComparison.Ordinal);

        cachedAvailability = finished.Task.Result;
        cachedSnapshot = finished.Snapshot;
        cachedBodyId = finished.BodyId;
        cachedIntelligence = finished.Intelligence;
        cachedScanMode = finished.ScanMode;
        cachedPlannerDepth = finished.PlannerDepth;
        cachedSignature = finished.Signature;
        cachedAt = Time.unscaledTime;
        if (!sameLogicalSnapshot)
        {
            cachedGeneration++;
        }

        return true;
    }

    private static bool IsCacheCurrent(int bodyId, int intelligence,
        CraftingTweaksPlugin.AvailabilityBackend scanMode, int plannerDepth, float maxAge)
    {
        return cachedAvailability != null &&
               cachedSnapshot != null &&
               cachedBodyId == bodyId &&
               cachedIntelligence == intelligence &&
               cachedScanMode == scanMode &&
               cachedPlannerDepth == plannerDepth &&
               Time.unscaledTime - cachedAt <= maxAge;
    }
}
