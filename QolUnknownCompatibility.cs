using System;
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
    private const string QolMiscOwner = "org.bepinex.plugins.qol.misc";
    private const string QolBulkOwner = "org.bepinex.plugins.qol.bulkcrafting";
    private const string QolPreviewOwner = "org.bepinex.plugins.qol.craftingpreview";
    private const string BulkModuleId = "qol_craft_bulk";
    private const string PreviewModuleId = "qol_ui_preview";

    internal static void Apply(Harmony harmony, ManualLogSource logger)
    {
        if (harmony == null)
        {
            return;
        }

        DisableQolCraftingModules(harmony, logger);

        Type recipeFilterPatch = FindQolType("QoL_Unknown.RecipeFilterPatch");
        if (recipeFilterPatch == null)
        {
            return;
        }

        MethodInfo refreshRecipeList = AccessTools.Method(typeof(PlayerCamera), "RefreshRecipeList");
        if (refreshRecipeList != null)
        {
            Patches patches = Harmony.GetPatchInfo(refreshRecipeList);
            bool hasQolPrefix = patches?.Prefixes.Any(patch => patch.owner == QolMiscOwner) == true;
            if (hasQolPrefix)
            {
                harmony.Unpatch(refreshRecipeList, HarmonyPatchType.Prefix, QolMiscOwner);
                logger?.LogInfo("QOL Unknown compatibility: removed its vanilla/direct-only RefreshRecipeList prefix; Crafting Tweaks owns the recipe list.");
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
    }

    private static void DisableQolCraftingModules(Harmony harmony, ManualLogSource logger)
    {
        PlayerPrefs.SetInt(BulkModuleId, 0);
        PlayerPrefs.SetInt(PreviewModuleId, 0);
        PlayerPrefs.Save();

        Harmony.UnpatchID(QolBulkOwner);
        Harmony.UnpatchID(QolPreviewOwner);
        logger?.LogInfo("QOL Unknown compatibility: disabled QOL Bulk Crafting and Crafting Preview modules; Crafting Tweaks supersedes them.");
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
    }

    private static void ApplyDisabledCraftingRow(GameObject optionsList, string moduleId,
        string title, string reason)
    {
        Transform row = optionsList.transform.Find("Toggle_" + moduleId) ??
                        FindRowByLabel(optionsList.transform, title);
        if (row == null || row.Find("CraftingTweaksCompatibilityHelp") != null)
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
        if (label != null)
        {
            label.text = $"<s>{title}</s> <color=#BBD7FF><size=80%>(Crafting Tweaks)</size></color>\n" +
                         "<color=#777777><size=80%>Superseded by Crafting Tweaks.</size></color>";
            label.color = new Color(0.72f, 0.72f, 0.72f, 1f);
            AddStrikeLine(label.transform);
        }

        AddHelpMarker(row, title, reason, label);
    }

    private static Transform FindRowByLabel(Transform optionsList, string title)
    {
        foreach (TextMeshProUGUI label in optionsList.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (label != null &&
                (label.text ?? string.Empty).IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return label.transform.parent;
            }
        }

        return null;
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
