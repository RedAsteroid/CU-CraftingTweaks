using System;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace CraftingTweaks;

/// <summary>
/// Harmony calls every prefix on PlayerCamera.TryCraft even when one prefix
/// returns false. Together's prefix does not inspect __runOriginal, so it
/// still calls CraftCommit.TryClick after Crafting Tweaks redirects a click to
/// its own sequence. Suppress that duplicate Together click when Crafting
/// Tweaks already owns or cancels the action.
/// </summary>
internal static class TogetherCraftClickCompatibility
{
    private const string TogetherAssemblyName = "CasualtiesMP";
    private const string TogetherCraftCommitType = "Together.CraftCommit";
    private const string TogetherTryClickMethod = "TryClick";

    private static bool applied;
    private static bool missingLogged;

    internal static bool Applied => applied;

    internal static void Apply(Harmony harmony, ManualLogSource logger)
    {
        if (applied || harmony == null)
        {
            return;
        }

        Type craftCommitType = FindTogetherCraftCommitType();
        if (craftCommitType == null)
        {
            return;
        }

        MethodInfo target = craftCommitType.GetMethod(TogetherTryClickMethod,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(PlayerCamera) },
            modifiers: null);
        if (target == null)
        {
            if (!missingLogged)
            {
                missingLogged = true;
                logger?.LogWarning(
                    "Together TryCraft compatibility: Together.CraftCommit.TryClick(PlayerCamera) was not found; Together may still process redirected Craft clicks.");
            }

            return;
        }

        MethodInfo prefix = AccessTools.Method(typeof(TogetherCraftClickCompatibility),
            nameof(TryClickPrefix));
        if (prefix == null)
        {
            return;
        }

        Patches patches = Harmony.GetPatchInfo(target);
        if (patches?.Prefixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true)
        {
            applied = true;
            return;
        }

        harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        applied = true;
        logger?.LogInfo(
            "Together TryCraft compatibility: redirecting bulk/recursive/cancel clicks will not also invoke Together's duplicate TryClick.");
    }

    private static bool TryClickPrefix()
    {
        return !CraftingTweaksPlugin.SuppressTogetherTryClick;
    }

    private static Type FindTogetherCraftCommitType()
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

                return assembly.GetType(TogetherCraftCommitType, throwOnError: false);
            }
            catch (Exception)
            {
                // Dynamic assemblies without a usable name are not candidates.
            }
        }

        return null;
    }
}
