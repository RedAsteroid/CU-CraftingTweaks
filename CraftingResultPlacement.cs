using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CraftingTweaks;

/// <summary>
/// Matches QoL Unknown 1.1.9's crafted-result placement: bullets spawned by
/// RecipeResult.SpawnResult go into the crafter's bandolier when it can hold
/// them, instead of taking a normal inventory slot.
/// </summary>
[HarmonyPatch(typeof(RecipeResult), "SpawnResult")]
internal static class CraftedResultSpawnScopePatch
{
    [HarmonyPrefix]
    private static void Prefix()
    {
        PlayerCamera camera = PlayerCamera.main;
        CraftedResultPlacement.BeginSpawn(camera != null ? camera.body : null);
    }

    [HarmonyFinalizer]
    private static void Finalizer()
    {
        CraftedResultPlacement.EndSpawn();
    }
}

/// <summary>
/// Scope patch for Together's custom RecipeResult_SpawnResult(int, RecipeResult,
/// Body). Its third parameter identifies the crafting body on the server.
/// </summary>
internal static class TogetherCraftedResultSpawnScopePatch
{
    internal static void Prefix(Body __2)
    {
        CraftedResultPlacement.BeginSpawn(__2);
    }

    internal static void Finalizer()
    {
        CraftedResultPlacement.EndSpawn();
    }
}

[HarmonyPatch(typeof(Body), "AutoPickUpItem")]
internal static class CraftedResultAutoPickupPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Body __instance, Item item)
    {
        return !CraftedResultPlacement.TryLoadCraftedItem(__instance, item);
    }
}

internal static class CraftedResultPlacement
{
    private static readonly (string Tag, string WearSlotId)[] ContainerRoutes =
    {
        ("bullet", "bandolier")
    };

    private static readonly Stack<Body> SpawnBodies = new Stack<Body>();

    internal static void BeginSpawn(Body body)
    {
        SpawnBodies.Push(body);
    }

    internal static void EndSpawn()
    {
        if (SpawnBodies.Count > 0)
        {
            SpawnBodies.Pop();
        }
    }

    internal static bool TryLoadCraftedItem(Body body, Item item)
    {
        if (SpawnBodies.Count == 0 || body == null || item == null || item.Stats == null ||
            item.Stats.wearable || item.Stats.HasTag("noautopickup"))
        {
            return false;
        }

        Body scopedBody = SpawnBodies.Peek();
        if (scopedBody == null || body != scopedBody)
        {
            return false;
        }

        try
        {
            for (int i = 0; i < ContainerRoutes.Length; i++)
            {
                (string tag, string wearSlotId) = ContainerRoutes[i];
                if (!item.Stats.HasTag(tag))
                {
                    continue;
                }

                Item wearable = body.GetWearableBySlotID(wearSlotId);
                if (wearable != null && wearable.container != null &&
                    wearable.container.CanHoldItem(item))
                {
                    wearable.container.LoadItem(item);
                    if (item.transform.parent == wearable.container.transform)
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"Crafted-result placement failed for {item?.id ?? "<null>"}: {exception.Message}");
        }

        return false;
    }
}
