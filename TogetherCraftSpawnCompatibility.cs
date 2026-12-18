using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace CraftingTweaks;

/// <summary>
/// Together 5.5.9 replaces RecipeResult.SpawnResult with its own
/// PlayerCamera_TryCraft_MultiplayerPatch.RecipeResult_SpawnResult copy during
/// multiplayer sessions. Patch that copy at runtime so crafted-result
/// placement covers both single-player and multiplayer (host/client) crafts.
/// </summary>
internal static class TogetherCraftSpawnCompatibility
{
    private const string TogetherAssemblyName = "CasualtiesMP";
    private const string TogetherCraftPatchType = "Together.PlayerCamera_TryCraft_MultiplayerPatch";
    private const string TogetherSpawnMethod = "RecipeResult_SpawnResult";

    private static bool applied;
    private static bool missingLogged;

    internal static bool Applied => applied;

    internal static void Apply(Harmony harmony, ManualLogSource logger)
    {
        if (applied || harmony == null)
        {
            return;
        }

        Type patchType = FindTogetherCraftPatchType();
        if (patchType == null)
        {
            return;
        }

        MethodInfo target = patchType.GetMethod(TogetherSpawnMethod,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(int), typeof(RecipeResult), typeof(Body) },
            modifiers: null);
        if (target == null)
        {
            if (!missingLogged)
            {
                missingLogged = true;
                logger?.LogWarning(
                    "Together crafted-result placement: Together.PlayerCamera_TryCraft_MultiplayerPatch.RecipeResult_SpawnResult was not found; multiplayer placement falls back to Together's default pickup.");
            }

            return;
        }

        MethodInfo prefix = AccessTools.Method(typeof(TogetherCraftedResultSpawnScopePatch), "Prefix");
        MethodInfo finalizer = AccessTools.Method(typeof(TogetherCraftedResultSpawnScopePatch), "Finalizer");
        if (prefix == null || finalizer == null)
        {
            return;
        }

        Patches patches = Harmony.GetPatchInfo(target);
        if (patches?.Prefixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true)
        {
            applied = true;
            return;
        }

        harmony.Patch(target,
            prefix: new HarmonyMethod(prefix),
            finalizer: new HarmonyMethod(finalizer));
        applied = true;
        logger?.LogInfo(
            "Crafted-result placement: hooked Together's multiplayer RecipeResult_SpawnResult so bandolier placement works for host and client crafts.");
    }

    private static Type FindTogetherCraftPatchType()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (!string.Equals(assembly.GetName().Name, TogetherAssemblyName,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                return assembly.GetType(TogetherCraftPatchType, throwOnError: false);
            }
            catch (Exception)
            {
                // Dynamic assemblies without a usable name are not candidates.
            }
        }

        return null;
    }
}
