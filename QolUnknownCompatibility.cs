using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CraftingTweaks;

internal static class QolUnknownCompatibility
{
    private const string QolBulkOwner = "org.bepinex.plugins.qol.bulkcrafting";
    private const string QolPreviewOwner = "org.bepinex.plugins.qol.craftingpreview";
    private const string QolIngredientLookupOwner = "org.bepinex.plugins.qol.ingredientlookup";
    private const string QolCraftFavouritesOwner = "org.bepinex.plugins.qol.craftfavourites";
    private const string QolUncraftedFilterOwner = "org.bepinex.plugins.qol.uncraftedfilter";
    private const string QolPinnedRecipeOwner = "org.bepinex.plugins.qol.pinnedrecipe";
    private const string BulkModuleId = "qol_craft_bulk";
    private const string PreviewModuleId = "qol_ui_preview";
    private const string AdditionalRecipeOptionsModuleId = "qol_craft_uncrafted";
    private const string AdditionalRecipeOptionsSettingId = "qol.game.additionalrecipes";
    private const string AdditionalRecipeOptionsTitle = "Additional Recipe Options";
    private const string AdditionalRecipeOptionsReason =
        "QOL Unknown's Additional Recipe Options module is disabled because Crafting Tweaks owns crafting favorites and recipe list behavior. Use Crafting Tweaks' Favorites panel and heart button instead.";

    private static readonly string[] QolRecipeListPrefixOwners =
    {
        "org.bepinex.plugins.qol.misc.recipefilter",
        "org.bepinex.plugins.qol.misc"
    };

    private static readonly string[] DisabledModuleIds =
    {
        BulkModuleId,
        PreviewModuleId,
        AdditionalRecipeOptionsModuleId
    };

    private static readonly string[] DisabledHarmonyOwners =
    {
        QolBulkOwner,
        QolPreviewOwner,
        QolIngredientLookupOwner,
        QolCraftFavouritesOwner,
        QolUncraftedFilterOwner,
        QolPinnedRecipeOwner
    };

    private static MethodInfo qolEnsureRegisteredDefinitions;

    internal static void DisableQolCraftingModulesEarly(ManualLogSource logger = null)
    {
        foreach (string moduleId in DisabledModuleIds)
        {
            PlayerPrefs.SetInt(moduleId, 0);
        }

        PlayerPrefs.Save();
        UpdateLoadedQolModules(logger);
    }

    internal static void Apply(Harmony harmony, ManualLogSource logger)
    {
        if (harmony == null)
        {
            return;
        }

        DisableQolCraftingModules(logger);

        Type recipeFilterPatch = FindQolType("QoL_Unknown.RecipeFilterPatch");
        if (recipeFilterPatch == null)
        {
            return;
        }

        MethodInfo refreshRecipeList = AccessTools.Method(typeof(PlayerCamera), "RefreshRecipeList");
        if (refreshRecipeList != null)
        {
            Patches patches = Harmony.GetPatchInfo(refreshRecipeList);
            if (patches != null)
            {
                foreach (string owner in QolRecipeListPrefixOwners)
                {
                    bool hasQolPrefix = patches.Prefixes.Any(patch => patch.owner == owner);
                    if (!hasQolPrefix)
                    {
                        continue;
                    }

                    harmony.Unpatch(refreshRecipeList, HarmonyPatchType.Prefix, owner);
                    logger?.LogInfo(
                        $"QOL Unknown compatibility: removed its vanilla/direct-only RefreshRecipeList prefix ({owner}); Crafting Tweaks owns the recipe list.");
                }
            }
        }

        MethodInfo refreshRecipeListForItem =
            AccessTools.Method(recipeFilterPatch, "RefreshRecipeListForItem");
        MethodInfo prefix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(RefreshRecipeListForItemPrefix));

        if (refreshRecipeListForItem == null || prefix == null)
        {
            logger?.LogWarning("QOL Unknown compatibility: RecipeFilterPatch.RefreshRecipeListForItem was not found.");
            return;
        }

        Patches directPatches = Harmony.GetPatchInfo(refreshRecipeListForItem);
        if (directPatches?.Prefixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true)
        {
            return;
        }

        harmony.Patch(refreshRecipeListForItem,
            prefix: new HarmonyMethod(prefix)
            {
                priority = Priority.First
            });
        logger?.LogInfo("QOL Unknown compatibility: routed RecipeFilterPatch.RefreshRecipeListForItem through Crafting Tweaks.");

        PatchQolSettingsMenu(harmony, logger);
        PatchQolModOptionsMenu(harmony, logger);
    }

    private static void DisableQolCraftingModules(ManualLogSource logger)
    {
        DisableQolCraftingModulesEarly(logger);
        foreach (string owner in DisabledHarmonyOwners)
        {
            Harmony.UnpatchID(owner);
        }

        logger?.LogInfo(
            "QOL Unknown compatibility: disabled QOL Bulk Crafting, Crafting Preview, and Additional Recipe Options modules; Crafting Tweaks supersedes them.");
    }

    private static void UpdateLoadedQolModules(ManualLogSource logger)
    {
        Type moduleManager = FindQolType("QoL_Unknown.QoLModuleManager");
        if (moduleManager == null)
        {
            return;
        }

        try
        {
            MethodInfo setEnabled = moduleManager.GetMethod("SetEnabled",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                binder: null,
                types: new[] { typeof(string), typeof(bool) },
                modifiers: null);
            if (setEnabled != null)
            {
                foreach (string moduleId in DisabledModuleIds)
                {
                    setEnabled.Invoke(null, new object[] { moduleId, false });
                }

                return;
            }

            FieldInfo cacheField = moduleManager.GetField("EnabledCache",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (cacheField?.GetValue(null) is IDictionary cache)
            {
                cache.Clear();
            }
        }
        catch (Exception ex)
        {
            logger?.LogDebug(
                $"QOL Unknown compatibility: could not update loaded QoL module state immediately: {ex.Message}");
        }
    }

    private static void PatchQolSettingsMenu(Harmony harmony, ManualLogSource logger)
    {
        Type settingsMenu = FindQolType("QoL_Unknown.QoLSettingsMenu");
        MethodInfo setActive = settingsMenu != null
            ? AccessTools.Method(settingsMenu, "SetGeofruitMenuActive")
            : null;
        MethodInfo postfix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(SetGeofruitMenuActivePostfix));

        if (setActive == null || postfix == null)
        {
            logger?.LogWarning("QOL Unknown compatibility: QoL settings menu hook was not found.");
            return;
        }

        Patches patches = Harmony.GetPatchInfo(setActive);
        if (patches?.Postfixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true)
        {
            return;
        }

        harmony.Patch(setActive, postfix: new HarmonyMethod(postfix)
        {
            priority = Priority.Last
        });
        logger?.LogInfo("QOL Unknown compatibility: settings menu rows will show Crafting Tweaks supersession notices.");
    }

    private static void PatchQolModOptionsMenu(Harmony harmony, ManualLogSource logger)
    {
        Type modOptionsMenu = FindQolType("QoL_Unknown.ModOptionsMenu");
        if (modOptionsMenu == null)
        {
            return;
        }

        MethodInfo selectTab = AccessTools.Method(typeof(SettingsMenu), "SelectTab",
            new[] { typeof(Setting.SettingCategory) });
        MethodInfo prefix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(SettingsMenuSelectTabPrefix));
        MethodInfo postfix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(SettingsMenuSelectTabPostfix));

        if (selectTab == null || prefix == null || postfix == null)
        {
            logger?.LogWarning("QOL Unknown compatibility: QoL mod options menu hook was not found.");
            return;
        }

        qolEnsureRegisteredDefinitions = modOptionsMenu.GetMethod(
            "EnsureRegisteredDefinitionsInLiveSettings",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(bool), typeof(bool) },
            modifiers: null);
        if (qolEnsureRegisteredDefinitions == null)
        {
            logger?.LogWarning(
                "QOL Unknown compatibility: QoL ModOptions definition sync method was not found; settings row lookup relies on startup registration.");
        }

        Patches patches = Harmony.GetPatchInfo(selectTab);
        if (patches?.Postfixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true)
        {
            return;
        }

        harmony.Patch(selectTab,
            prefix: new HarmonyMethod(prefix)
            {
                priority = Priority.First
            },
            postfix: new HarmonyMethod(postfix)
            {
                priority = Priority.Last
            });
        PatchQolSettingStateGuards(harmony);
        logger?.LogInfo("QOL Unknown compatibility: QoL mod options setting rows will show Crafting Tweaks supersession notices.");
    }

    private static void PatchQolSettingStateGuards(Harmony harmony)
    {
        MethodInfo applyAll = AccessTools.Method(typeof(Settings), "ApplyAll");
        MethodInfo loadSettings = AccessTools.Method(typeof(Settings), "LoadSettings");
        MethodInfo saveSettings = AccessTools.Method(typeof(Settings), "SaveSettings");
        MethodInfo postfix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(QolSettingStateGuardPostfix));
        MethodInfo savePrefix = AccessTools.Method(typeof(QolUnknownCompatibility),
            nameof(QolSettingStateGuardSavePrefix));

        if (postfix == null || savePrefix == null)
        {
            return;
        }

        PatchQolSettingStateGuard(harmony, applyAll, null, postfix);
        PatchQolSettingStateGuard(harmony, loadSettings, null, postfix);
        PatchQolSettingStateGuard(harmony, saveSettings, savePrefix, null);
    }

    private static void PatchQolSettingStateGuard(Harmony harmony, MethodInfo target,
        MethodInfo prefix, MethodInfo postfix)
    {
        if (target == null)
        {
            return;
        }

        Patches patches = Harmony.GetPatchInfo(target);
        bool alreadyPatched = prefix != null
            ? patches?.Prefixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true
            : patches?.Postfixes.Any(patch => patch.owner == CraftingTweaksPlugin.PluginGuid) == true;
        if (alreadyPatched)
        {
            return;
        }

        harmony.Patch(target,
            prefix: prefix != null
                ? new HarmonyMethod(prefix) { priority = Priority.First }
                : null,
            postfix: postfix != null
                ? new HarmonyMethod(postfix) { priority = Priority.Last }
                : null);
    }

    private static void QolSettingStateGuardPostfix()
    {
        EnforceQolCraftingSettingsDisabled();
    }

    private static void QolSettingStateGuardSavePrefix()
    {
        EnforceQolCraftingSettingsDisabled();
    }

    private static void EnforceQolCraftingSettingsDisabled()
    {
        try
        {
            if (Settings.settings != null)
            {
                foreach (Setting setting in Settings.settings)
                {
                    if (setting is SettingBool settingBool &&
                        string.Equals(setting.name, AdditionalRecipeOptionsSettingId,
                            StringComparison.Ordinal))
                    {
                        settingBool.value = false;
                        break;
                    }
                }
            }

            UpdateLoadedQolModules(CraftingTweaksPlugin.Log);
        }
        catch (Exception ex)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"QOL Unknown compatibility: failed to keep Additional Recipe Options disabled: {ex.Message}");
        }
    }

    private static void SettingsMenuSelectTabPrefix()
    {
        try
        {
            qolEnsureRegisteredDefinitions?.Invoke(null, new object[] { false, false });
        }
        catch (Exception ex)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"QOL Unknown compatibility: failed to sync QoL setting definitions before opening a settings tab: {ex.Message}");
        }
    }

    private static void SettingsMenuSelectTabPostfix(SettingsMenu __instance,
        Setting.SettingCategory category)
    {
        try
        {
            ApplyQolModOptionsOverrides(__instance, category);
        }
        catch (Exception ex)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"QOL Unknown compatibility: failed to mark QoL mod options row: {ex.Message}");
        }
    }

    private static void ApplyQolModOptionsOverrides(SettingsMenu menu,
        Setting.SettingCategory category)
    {
        if (menu == null)
        {
            return;
        }

        IList spawnedSettings = AccessTools.Field(typeof(SettingsMenu), "spawnedSettings")
            ?.GetValue(menu) as IList;
        if (spawnedSettings == null || spawnedSettings.Count == 0)
        {
            return;
        }

        int rowIndex = 0;
        int targetIndex = -1;
        Setting targetSetting = null;
        foreach (Setting setting in Settings.GetAllSettings())
        {
            if (setting == null || setting.category != category)
            {
                continue;
            }

            if (string.Equals(setting.name, AdditionalRecipeOptionsSettingId,
                    StringComparison.Ordinal))
            {
                targetIndex = rowIndex;
                targetSetting = setting;
                break;
            }

            rowIndex++;
        }

        if (targetSetting == null)
        {
            // The Additional Recipe Options setting lives in a single category;
            // other tabs have nothing to mark and should not emit diagnostics.
            return;
        }

        if (targetSetting is SettingBool settingBool)
        {
            settingBool.value = false;
            UpdateLoadedQolModules(CraftingTweaksPlugin.Log);
        }

        GameObject row = targetIndex >= 0 && targetIndex < spawnedSettings.Count
            ? spawnedSettings[targetIndex] as GameObject
            : null;
        if (!IsBoolSettingsRow(row))
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                "QOL Unknown compatibility: could not identify the standard Additional Recipe Options settings row by setting index.");
            return;
        }

        ApplyDisabledSettingsMenuRow(row, AdditionalRecipeOptionsTitle,
            AdditionalRecipeOptionsReason);
    }

    private static bool IsBoolSettingsRow(GameObject row)
    {
        return row != null &&
               row.transform.childCount > 1 &&
               row.transform.GetChild(0).GetComponent<TextMeshProUGUI>() != null &&
               row.transform.GetChild(1).GetComponent<Toggle>() != null;
    }

    private static void ApplyDisabledSettingsMenuRow(GameObject row, string title, string reason)
    {
        if (row == null || row.transform.Find("CraftingTweaksCompatibilityHelp") != null)
        {
            return;
        }

        Toggle toggle = row.transform.childCount > 1
            ? row.transform.GetChild(1).GetComponent<Toggle>()
            : null;
        if (toggle == null)
        {
            toggle = row.GetComponentInChildren<Toggle>(true);
        }

        if (toggle != null)
        {
            toggle.SetIsOnWithoutNotify(false);
            toggle.interactable = false;
        }

        TextMeshProUGUI label = row.transform.childCount > 0
            ? row.transform.GetChild(0).GetComponent<TextMeshProUGUI>()
            : null;
        if (label == null)
        {
            label = row.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        ApplySupersededLabel(label, title);
        AddHelpMarker(row.transform, title, reason, label);
    }

    private static Type FindQolType(string fullName)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type type = assembly.GetType(fullName, throwOnError: false);
            if (type != null)
            {
                return type;
            }
        }

        return null;
    }

    private static bool RefreshRecipeListForItemPrefix(PlayerCamera camera, Item itemFilter,
        ref bool __result)
    {
        try
        {
            __result = CraftingTweaksUi.TryRefreshRecipeListWithAutoCrafts(camera, itemFilter);
            return !__result;
        }
        catch (Exception ex)
        {
            CraftingTweaksPlugin.Log?.LogWarning(
                $"QOL Unknown compatibility: item-filter recipe refresh failed; falling back to QOL Unknown. {ex.Message}");
            return true;
        }
    }

    private static void SetGeofruitMenuActivePostfix(GameObject optionsList)
    {
        ApplyQolSettingsMenuOverrides(optionsList);
    }

    private static void ApplyQolSettingsMenuOverrides(GameObject optionsList)
    {
        if (optionsList == null)
        {
            return;
        }

        ApplyDisabledCraftingRow(optionsList, BulkModuleId, "Bulk Crafting",
            "QOL Unknown's bulk crafting is disabled because Crafting Tweaks owns the crafting list and craft execution path. Use Crafting Tweaks' +/- amount control in the crafting panel instead.");
        ApplyDisabledCraftingRow(optionsList, PreviewModuleId, "Crafting Preview",
            "QOL Unknown's crafting preview is disabled because Crafting Tweaks supplies the preview bars, ingredient markers, counters, and auto-craft-aware display.");

        // QoL 1.1.9 hides qol_craft_uncrafted from the Geofruit list
        // (QoLSettingsMenu.GeofruitBlacklist); its ModOptions settings row is
        // handled by PatchQolModOptionsMenu instead. Keep this fallback only
        // for older QoL builds that still expose Toggle_qol_craft_uncrafted here.
        if (optionsList.transform.Find("Toggle_" + AdditionalRecipeOptionsModuleId) != null)
        {
            ApplyDisabledCraftingRow(optionsList, AdditionalRecipeOptionsModuleId,
                AdditionalRecipeOptionsTitle, AdditionalRecipeOptionsReason);
        }
    }

    private static void ApplyDisabledCraftingRow(GameObject optionsList, string moduleId,
        string title, string reason)
    {
        Transform row = optionsList.transform.Find("Toggle_" + moduleId);
        if (row == null)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"QOL Unknown compatibility: Geofruit settings row Toggle_{moduleId} was not found.");
            return;
        }

        if (row.Find("CraftingTweaksCompatibilityHelp") != null)
        {
            return;
        }

        if (row.TryGetComponent(out Toggle toggle))
        {
            toggle.SetIsOnWithoutNotify(false);
            toggle.interactable = false;
        }

        Transform background = row.Find("Background");
        if (background != null && background.TryGetComponent(out Image backgroundImage))
        {
            backgroundImage.color = new Color(0.45f, 0.45f, 0.45f, 0.75f);
        }

        Transform checkmark = background?.Find("Checkmark");
        if (checkmark != null)
        {
            checkmark.gameObject.SetActive(false);
        }

        TextMeshProUGUI label = row.Find("Label")?.GetComponent<TextMeshProUGUI>();
        ApplySupersededLabel(label, title);
        AddHelpMarker(row, title, reason, label);
    }

    private static void ApplySupersededLabel(TextMeshProUGUI label, string title)
    {
        if (label == null)
        {
            return;
        }

        label.text = $"<s>{title}</s> <color=#BBD7FF><size=80%>(Crafting Tweaks)</size></color>\n" +
                     "<color=#777777><size=80%>Superseded by Crafting Tweaks.</size></color>";
        label.color = new Color(0.72f, 0.72f, 0.72f, 1f);
        AddStrikeLine(label.transform);
    }

    private static void AddStrikeLine(Transform labelTransform)
    {
        if (labelTransform.Find("CraftingTweaksStrike") != null)
        {
            return;
        }

        GameObject line = new GameObject("CraftingTweaksStrike", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        line.transform.SetParent(labelTransform, false);
        RectTransform rect = line.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 0.72f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, 0f);
        rect.sizeDelta = new Vector2(185f, 2f);
        Image image = line.GetComponent<Image>();
        image.color = new Color(0.7f, 0.7f, 0.7f, 0.9f);
        image.raycastTarget = false;
    }

    private static void AddHelpMarker(Transform row, string title, string reason,
        TextMeshProUGUI sourceStyle)
    {
        GameObject help = new GameObject("CraftingTweaksCompatibilityHelp", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(Button),
            typeof(LayoutElement));
        help.transform.SetParent(row, false);
        LayoutElement layout = help.GetComponent<LayoutElement>();
        layout.ignoreLayout = true;

        RectTransform rect = help.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(1f, 0.5f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-2f, 2f);
        rect.sizeDelta = new Vector2(28f, 28f);

        TextMeshProUGUI text = help.GetComponent<TextMeshProUGUI>();
        text.text = "?";
        if (sourceStyle != null)
        {
            text.font = sourceStyle.font;
            text.fontSharedMaterial = sourceStyle.fontSharedMaterial;
        }

        text.fontSize = 18f;
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(1f, 0.9f, 0.35f, 1f);
        text.raycastTarget = true;

        Button button = help.GetComponent<Button>();
        button.targetGraphic = text;
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        UITooltip tooltip = help.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = title + " disabled";
        tooltip.tipDesc = reason;
    }
}
