using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CraftingTweaks;

internal static class CraftingTweaksUi
{
    private const string QuickPanelName = "CraftingTweaksQuickCrafts";
    private const string GaugeName = "CraftingTweaksBioChemGauge";
    private const string RailName = "CraftingTweaksRecipeControls";
    private const string CountName = "CraftingTweaksInventoryCount";
    private const string IngredientCountName = "CraftingTweaksAvailableCount";
    private const string ConditionBarName = "CraftingTweaksConditionBar";
    private const string BulkControlsName = "CraftingTweaksBulkControls";

    private static readonly FieldInfo RecipePreviewObjectsField =
        AccessTools.Field(typeof(PlayerCamera), "recipeItemPreviewObjects");
    private static readonly FieldInfo RecipeObjectsField =
        AccessTools.Field(typeof(PlayerCamera), "recipeObjects");
    private static readonly FieldInfo RecipeItemFilterField =
        AccessTools.Field(typeof(PlayerCamera), "recipeItemFilter");
    private static readonly FieldInfo SelectedRecipeCategoryField =
        AccessTools.Field(typeof(PlayerCamera), "selectedRecipeCategory");

    private static PlayerCamera activeCamera;
    private static TextMeshProUGUI nativeText;
    private static Image nativePanel;
    private static GameObject quickRoot;
    private static RectTransform quickContent;
    private static GameObject gaugeRoot;
    private static TextMeshProUGUI gaugeText;
    private static Image gaugeFill;
    private static Image gaugeDrop;
    private static Image gaugeContainerIcon;
    private static Image gaugeContainerFill;
    private static GameObject controlRail;
    private static Image pinIcon;
    private static Image quickIcon;
    private static Image favoriteOverrideIcon;
    private static GameObject bulkControls;
    private static Sprite heartSprite;
    private static Sprite starSprite;
    private static readonly Dictionary<string, Sprite> favoriteSpriteVariants =
        new Dictionary<string, Sprite>(StringComparer.Ordinal);
    private static readonly List<GameObject> recipeRowPool = new List<GameObject>();
    private static Coroutine recipeBuildCoroutine;
    private static int recipeBuildGeneration;
    private static PlayerCamera cachedRecipeListCamera;
    private static string cachedRecipeListKey;
    private static bool cachedRecipeListReady;
    private static float cachedRecipeListHeight;
    private static int cachedRecipeListRowCount;
    private static string cachedRecipeListSignature;
    private static string cachedRecipeListSettingsKey;
    private static bool rebuildingRecipeList;
    private static float nextMultiplayerRecipeRefreshAt;
    private static bool multiplayerRecipeRefreshPending;
    private static Item pendingMultiplayerItemFilter;
    private static string lastRecipeFilterText;
    private static int lastRecipeCategoryKey = int.MinValue;
    private static int lastRecipeItemFilterId = int.MinValue;
    private static bool recipeListDirty;
    private static float lastCraftCompletedAt = -999f;
    private static int craftAttemptFrame = -1;
    private static int craftAttemptCameraId;
    private static bool craftAttemptChangesInventory;
    private const float MultiplayerRecipeRefreshIntervalSeconds = 0.2f;
    private const float CraftBurstQuietSeconds = 0.2f;

    internal static void Ensure(PlayerCamera camera)
    {
        if (camera == null || camera.craftingPanel == null || camera.craftingPanel.transform.childCount <= 14)
        {
            return;
        }

        if (ReferenceEquals(activeCamera, camera) && quickRoot && gaugeRoot && controlRail)
        {
            return;
        }

        activeCamera = camera;
        nativeText = camera.craftingPanel.transform.GetChild(5).GetComponent<TextMeshProUGUI>();
        nativePanel = camera.craftingPanel.GetComponent<Image>();
        if (nativeText == null || nativePanel == null)
        {
            CraftingTweaksPlugin.Log?.LogWarning("Native crafting styles were unavailable; Crafting Tweaks UI was not created.");
            return;
        }

        Transform oldQuick = camera.craftingPanel.transform.Find(QuickPanelName);
        Transform oldGauge = camera.craftingPanel.transform.Find(GaugeName);
        Transform oldRail = camera.craftingPanel.transform.Find(RailName);
        if (oldQuick != null) UnityEngine.Object.Destroy(oldQuick.gameObject);
        if (oldGauge != null) UnityEngine.Object.Destroy(oldGauge.gameObject);
        if (oldRail != null) UnityEngine.Object.Destroy(oldRail.gameObject);

        CreateQuickPanel(camera);
        CreateBioChemGauge(camera);
        CreateControlRail(camera);
        CreateBulkControls(camera);
        RefreshQuickCrafts(camera);
        RefreshDynamic(camera);
    }

    private static void CreateQuickPanel(PlayerCamera camera)
    {
        quickRoot = new GameObject(QuickPanelName, typeof(RectTransform));
        quickRoot.layer = camera.craftingPanel.layer;
        quickRoot.transform.SetParent(camera.craftingPanel.transform, false);
        RectTransform rect = quickRoot.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 0.76f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = new Vector2(1f, 1f);
        rect.anchoredPosition = new Vector2(-18f, 0f);
        rect.sizeDelta = new Vector2(220f, 42f);

        GameObject titlePanel = CreateThinPanelObject("TitleBar", quickRoot.transform, true);
        RectTransform titlePanelRect = titlePanel.GetComponent<RectTransform>();
        titlePanelRect.anchorMin = new Vector2(0f, 1f);
        titlePanelRect.anchorMax = new Vector2(1f, 1f);
        titlePanelRect.pivot = new Vector2(0.5f, 1f);
        titlePanelRect.anchoredPosition = Vector2.zero;
        titlePanelRect.sizeDelta = new Vector2(0f, 40f);

        TextMeshProUGUI title = CreateText("Title", titlePanel.transform, "Favorites", 25f,
            TextAlignmentOptions.Center);
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = Vector2.zero;
        titleRect.anchorMax = Vector2.one;
        titleRect.offsetMin = new Vector2(4f, 3f);
        titleRect.offsetMax = new Vector2(-4f, -3f);

        GameObject content = new GameObject("Content", typeof(RectTransform));
        content.layer = quickRoot.layer;
        content.transform.SetParent(quickRoot.transform, false);
        quickContent = content.GetComponent<RectTransform>();
        quickContent.anchorMin = new Vector2(0f, 1f);
        quickContent.anchorMax = new Vector2(1f, 1f);
        quickContent.pivot = new Vector2(0.5f, 1f);
        quickContent.anchoredPosition = new Vector2(0f, -46f);
        quickContent.sizeDelta = new Vector2(0f, 0f);

        UITooltip tooltip = titlePanel.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = "Favorites";
        tooltip.tipDesc = "Heart recipes to save them here. Click a favorite to craft it without changing the selected recipe page.";
    }

    private static void CreateBioChemGauge(PlayerCamera camera)
    {
        gaugeRoot = CreateThinPanelObject(GaugeName, camera.craftingPanel.transform, true);
        RectTransform gaugeRect = gaugeRoot.GetComponent<RectTransform>();
        RectTransform infoHeader = camera.craftingPanel.transform.GetChild(9).GetComponent<RectTransform>();
        // Filler2 is vertically stretched. Copying both of its Y anchors made
        // sizeDelta.y additive to that entire stretch and produced a huge panel.
        // Pin this bar to Filler2's top edge instead, while preserving its
        // horizontal stretch and offsets.
        float topAnchor = infoHeader.anchorMax.y;
        gaugeRect.anchorMin = new Vector2(infoHeader.anchorMin.x, topAnchor);
        gaugeRect.anchorMax = new Vector2(infoHeader.anchorMax.x, topAnchor);
        gaugeRect.pivot = new Vector2(infoHeader.pivot.x, 0f);
        gaugeRect.anchoredPosition = new Vector2(
            infoHeader.anchoredPosition.x,
            infoHeader.offsetMax.y + 3f);
        gaugeRect.sizeDelta = new Vector2(infoHeader.sizeDelta.x, 32f);

        GameObject fillBackObject = new GameObject("FillBackground", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        fillBackObject.layer = gaugeRoot.layer;
        fillBackObject.transform.SetParent(gaugeRoot.transform, false);
        RectTransform fillBackRect = fillBackObject.GetComponent<RectTransform>();
        fillBackRect.anchorMin = new Vector2(0f, 0f);
        fillBackRect.anchorMax = new Vector2(1f, 0f);
        fillBackRect.pivot = new Vector2(0.5f, 0f);
        fillBackRect.offsetMin = new Vector2(2f, 2f);
        fillBackRect.offsetMax = new Vector2(-2f, 5f);
        fillBackObject.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.1f, 0.9f);
        fillBackObject.GetComponent<Image>().raycastTarget = false;

        GameObject fillObject = new GameObject("Fill", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        fillObject.layer = gaugeRoot.layer;
        fillObject.transform.SetParent(fillBackObject.transform, false);
        RectTransform fillRect = fillObject.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        gaugeFill = fillObject.GetComponent<Image>();
        gaugeFill.raycastTarget = false;

        GameObject dropObject = new GameObject("Drop", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        dropObject.layer = gaugeRoot.layer;
        dropObject.transform.SetParent(gaugeRoot.transform, false);
        RectTransform dropRect = dropObject.GetComponent<RectTransform>();
        dropRect.anchorMin = new Vector2(0f, 0.5f);
        dropRect.anchorMax = dropRect.anchorMin;
        dropRect.pivot = new Vector2(0f, 0.5f);
        dropRect.anchoredPosition = new Vector2(7f, 1f);
        dropRect.sizeDelta = new Vector2(20f, 20f);
        gaugeDrop = dropObject.GetComponent<Image>();
        gaugeDrop.sprite = Resources.Load<Sprite>("Sprites/droplet");
        gaugeDrop.preserveAspect = true;
        gaugeDrop.raycastTarget = false;

        gaugeText = CreateText("Label", gaugeRoot.transform, string.Empty, 20f,
            TextAlignmentOptions.MidlineLeft);
        gaugeText.rectTransform.anchorMin = Vector2.zero;
        gaugeText.rectTransform.anchorMax = Vector2.one;
        gaugeText.rectTransform.offsetMin = new Vector2(31f, 4f);
        gaugeText.rectTransform.offsetMax = new Vector2(-42f, -2f);

        GameObject containerObject = new GameObject("Container", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        containerObject.layer = gaugeRoot.layer;
        containerObject.transform.SetParent(gaugeRoot.transform, false);
        RectTransform containerRect = containerObject.GetComponent<RectTransform>();
        containerRect.anchorMin = new Vector2(1f, 0.5f);
        containerRect.anchorMax = containerRect.anchorMin;
        containerRect.pivot = new Vector2(1f, 0.5f);
        containerRect.anchoredPosition = new Vector2(-6f, 1f);
        containerRect.sizeDelta = new Vector2(28f, 28f);
        gaugeContainerIcon = containerObject.GetComponent<Image>();
        gaugeContainerIcon.preserveAspect = true;
        gaugeContainerIcon.raycastTarget = false;

        GameObject containerCondition = new GameObject("Condition", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        containerCondition.layer = gaugeRoot.layer;
        containerCondition.transform.SetParent(containerObject.transform, false);
        RectTransform conditionRect = containerCondition.GetComponent<RectTransform>();
        conditionRect.anchorMin = new Vector2(0f, 0f);
        conditionRect.anchorMax = new Vector2(1f, 0f);
        conditionRect.pivot = new Vector2(0.5f, 0f);
        conditionRect.anchoredPosition = new Vector2(0f, -1f);
        conditionRect.sizeDelta = new Vector2(0f, 3f);
        containerCondition.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.1f, 0.9f);
        containerCondition.GetComponent<Image>().raycastTarget = false;

        GameObject containerFillObject = new GameObject("Fill", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        containerFillObject.layer = gaugeRoot.layer;
        containerFillObject.transform.SetParent(containerCondition.transform, false);
        RectTransform containerFillRect = containerFillObject.GetComponent<RectTransform>();
        containerFillRect.anchorMin = Vector2.zero;
        containerFillRect.anchorMax = Vector2.one;
        containerFillRect.offsetMin = Vector2.zero;
        containerFillRect.offsetMax = Vector2.zero;
        gaugeContainerFill = containerFillObject.GetComponent<Image>();
        gaugeContainerFill.raycastTarget = false;

        gaugeRoot.GetComponent<Image>().raycastTarget = true;

        UITooltip tooltip = gaugeRoot.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = "Bio-chem fluid";
        tooltip.tipDesc = "Total Bio-chem fluid in your inventory / total capacity of inventory containers currently holding Bio-chem fluid.";
    }

    private static void CreateControlRail(PlayerCamera camera)
    {
        Transform recipeInfoTransform = camera.craftingPanel.transform.GetChild(10);
        GameObject rail = new GameObject(RailName, typeof(RectTransform));
        rail.layer = camera.craftingPanel.layer;
        rail.transform.SetParent(camera.craftingPanel.transform, false);
        controlRail = rail;

        RectTransform railRect = rail.GetComponent<RectTransform>();
        PositionRailOverInfoBox(camera, railRect);

        TextMeshProUGUI infoText = recipeInfoTransform.GetComponent<TextMeshProUGUI>();
        if (infoText != null)
        {
            Vector4 margin = infoText.margin;
            margin.z = Mathf.Max(margin.z, 70f);
            infoText.margin = margin;
        }

        GameObject originalPin = camera.craftingPanel.transform.GetChild(14).gameObject;
        Sprite pinSprite = originalPin.GetComponent<Image>()?.sprite;

        pinIcon = CreateRailButton("Pin", rail.transform, 2, pinSprite, Color.white,
            "Pin recipe", "Pin or unpin the selected recipe.", () =>
            {
                camera.PinRecipe();
                RefreshRail(camera);
            });

        quickIcon = CreateRailButton("QuickCraft", rail.transform, 1, HeartSprite(),
            new Color(1f, 0.15f, 0.2f), "Save favorite",
            "Add or remove the selected recipe from Favorites.", () =>
            {
                Recipe selected = SelectedRecipe(camera);
                if (selected != null && QuickCraftStore.Toggle(selected))
                {
                    camera.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    RefreshQuickCrafts(camera);
                    RefreshRail(camera);
                }
            });

        favoriteOverrideIcon = CreateRailButton("FavoriteOverride", rail.transform, 0, StarSprite(),
            new Color(1f, 0.68f, 0.08f), "Favorited-item override",
            "Arm one craft of the selected recipe to allow favorited ingredients. Intermediate component auto-crafts never receive this override.", () =>
            {
                Recipe selected = SelectedRecipe(camera);
                if (selected != null)
                {
                    FavoriteCraftOverride.Toggle(selected);
                    camera.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                    RefreshRail(camera);
                }
            });

        // The native button remains in the hierarchy for compatibility with
        // other patches, but the visible/clickable control now lives in the rail.
        originalPin.SetActive(false);
    }

    private static Image CreateRailButton(string name, Transform parent, int slot, Sprite sprite,
        Color iconColor, string tipName, string tipDesc, Action action)
    {
        GameObject buttonObject = CreateThinButtonObject(name, parent, action);
        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, slot / 3f);
        rect.anchorMax = new Vector2(1f, (slot + 1f) / 3f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        GameObject iconObject = new GameObject("Icon", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        iconObject.layer = buttonObject.layer;
        iconObject.transform.SetParent(buttonObject.transform, false);
        RectTransform iconRect = iconObject.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0.5f, 0.5f);
        iconRect.anchorMax = iconRect.anchorMin;
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        iconRect.anchoredPosition = Vector2.zero;
        iconRect.sizeDelta = new Vector2(42f, 42f);
        Image icon = iconObject.GetComponent<Image>();
        icon.sprite = sprite;
        icon.color = iconColor;
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        UITooltip tooltip = buttonObject.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = tipName;
        tooltip.tipDesc = tipDesc;
        return icon;
    }

    private static void CreateBulkControls(PlayerCamera camera)
    {
        Transform filler = camera.craftingPanel.transform.Find("Filler1");
        if (filler == null)
        {
            return;
        }

        Transform old = filler.Find(BulkControlsName);
        if (old != null)
        {
            UnityEngine.Object.Destroy(old.gameObject);
        }

        bulkControls = new GameObject(BulkControlsName, typeof(RectTransform));
        bulkControls.layer = filler.gameObject.layer;
        bulkControls.transform.SetParent(filler, false);
        RectTransform root = bulkControls.GetComponent<RectTransform>();
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        CreateBulkTextButton("Minus", bulkControls.transform, "-", new Vector2(0f, 0.5f),
            new Vector2(22f, 0f), () =>
            {
                BulkCraftSelection.Adjust(camera, -1);
                camera.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                RefreshBulkControls(camera);
            });
        CreateBulkTextButton("Plus", bulkControls.transform, "+", new Vector2(1f, 0.5f),
            new Vector2(-22f, 0f), () =>
            {
                BulkCraftSelection.Adjust(camera, 1);
                camera.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                RefreshBulkControls(camera);
            });

        UITooltip tooltip = bulkControls.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = "Bulk crafting";
        tooltip.tipDesc = "Use +/- to choose how many times the selected recipe should craft. Each craft still uses the normal safe craft path.";
    }

    private static void CreateBulkTextButton(string name, Transform parent, string label,
        Vector2 anchor, Vector2 anchoredPosition, Action action)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(TextMeshProUGUI), typeof(Button));
        obj.layer = parent.gameObject.layer;
        obj.transform.SetParent(parent, false);
        RectTransform rect = obj.GetComponent<RectTransform>();
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = new Vector2(34f, 28f);

        TextMeshProUGUI text = obj.GetComponent<TextMeshProUGUI>();
        text.text = label;
        text.font = nativeText.font;
        text.fontSharedMaterial = nativeText.fontSharedMaterial;
        text.fontSize = 24f;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.white;
        text.raycastTarget = true;

        Button button = obj.GetComponent<Button>();
        button.targetGraphic = text;
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => action());
    }

    internal static void RefreshSelectedRecipe(PlayerCamera camera)
    {
        Ensure(camera);
        if (camera == null || Recipes.recipes == null || camera.selectedRecipe < 0 ||
            camera.selectedRecipe >= Recipes.recipes.Count)
        {
            return;
        }

        EnhanceIngredientPreviews(camera, Recipes.recipes[camera.selectedRecipe]);
        RefreshIngredientText(camera, Recipes.recipes[camera.selectedRecipe]);
        RefreshRail(camera);
        RefreshBulkControls(camera);
        UpdateBioChemGauge(camera);
    }

    private static void RefreshBulkControls(PlayerCamera camera)
    {
        Transform filler = camera?.craftingPanel != null
            ? camera.craftingPanel.transform.Find("Filler1")
            : null;
        if (filler == null)
        {
            return;
        }

        TextMeshProUGUI fillerText = filler.GetComponent<TextMeshProUGUI>();
        bool enabled = CraftingTweaksPlugin.BulkCrafting?.Value == true &&
                       camera.selectedRecipe >= 0 &&
                       Recipes.recipes != null &&
                       camera.selectedRecipe < Recipes.recipes.Count;
        if (bulkControls)
        {
            bulkControls.SetActive(enabled);
        }

        if (fillerText == null)
        {
            return;
        }

        if (!enabled)
        {
            return;
        }

        int amount = BulkCraftSelection.AmountFor(camera);
        fillerText.text = amount > 1 ? $"Crafting x{amount}" : "Crafting";
    }

    internal static bool TryRefreshRecipeListWithAutoCrafts(PlayerCamera camera)
    {
        return TryRefreshRecipeListWithAutoCrafts(camera, null);
    }

    internal static bool TryRefreshRecipeListWithAutoCrafts(PlayerCamera camera, Item itemFilterOverride)
    {
        if (rebuildingRecipeList)
        {
            return true;
        }

        bool multiplayer = MultiplayerCompat.IsSessionActive;
        bool panelOpen = camera != null && camera.craftingPanel != null &&
                         camera.craftingPanel.activeInHierarchy;
        bool forceRefresh = ShouldForceMultiplayerRefresh(camera, itemFilterOverride);

        if (panelOpen && recipeListDirty &&
            !forceRefresh &&
            Time.unscaledTime - lastCraftCompletedAt < CraftBurstQuietSeconds)
        {
            return true;
        }

        if (multiplayer && panelOpen &&
            !forceRefresh &&
            Time.unscaledTime < nextMultiplayerRecipeRefreshAt)
        {
            multiplayerRecipeRefreshPending = true;
            if (itemFilterOverride != null)
            {
                pendingMultiplayerItemFilter = itemFilterOverride;
            }

            return true;
        }

        if (multiplayer)
        {
            multiplayerRecipeRefreshPending = false;
            pendingMultiplayerItemFilter = null;
        }

        rebuildingRecipeList = true;
        try
        {
            bool handled = TryRefreshRecipeListWithAutoCraftsCore(camera, itemFilterOverride);
            if (handled)
            {
                recipeListDirty = false;
            }

            if (handled && multiplayer)
            {
                nextMultiplayerRecipeRefreshAt =
                    Time.unscaledTime + MultiplayerRecipeRefreshIntervalSeconds;
            }

            return handled;
        }
        finally
        {
            rebuildingRecipeList = false;
        }
    }

    internal static void TickMultiplayerRecipeRefresh(PlayerCamera camera)
    {
        if (!multiplayerRecipeRefreshPending)
        {
            return;
        }

        if (!MultiplayerCompat.IsSessionActive ||
            camera == null || camera.craftingPanel == null ||
            !camera.craftingPanel.activeInHierarchy)
        {
            ResetMultiplayerRecipeRefresh();
            return;
        }

        if (Time.unscaledTime < nextMultiplayerRecipeRefreshAt)
        {
            return;
        }

        Item itemFilter = pendingMultiplayerItemFilter;
        multiplayerRecipeRefreshPending = false;
        pendingMultiplayerItemFilter = null;
        TryRefreshRecipeListWithAutoCrafts(camera, itemFilter);
    }

    internal static void ResetMultiplayerRecipeRefresh()
    {
        multiplayerRecipeRefreshPending = false;
        pendingMultiplayerItemFilter = null;
    }

    internal static void NotifyCraftStarted()
    {
        lastCraftCompletedAt = Time.unscaledTime;
        recipeListDirty = true;
    }

    internal static void NotifyCraftCompleted()
    {
        NotifyCraftStarted();
    }

    /// <summary>
    /// Records the outcome of an external PlayerCamera.TryCraft attempt. A
    /// denied craft consumes nothing, so it must not dirty the recipe list or
    /// invalidate caches; otherwise every failed click pays for a full
    /// availability and row refresh.
    /// </summary>
    internal static void NotifyCraftAttempt(PlayerCamera camera, bool changesInventory)
    {
        craftAttemptFrame = Time.frameCount;
        craftAttemptCameraId = camera != null ? camera.GetInstanceID() : 0;
        craftAttemptChangesInventory = changesInventory;
        if (changesInventory)
        {
            NotifyCraftStarted();
        }
    }

    internal static bool ConsumeCraftAttemptChanges(PlayerCamera camera)
    {
        if (!IsCurrentCraftAttempt(camera))
        {
            return false;
        }

        bool changesInventory = craftAttemptChangesInventory;
        craftAttemptFrame = -1;
        craftAttemptChangesInventory = false;
        return changesInventory;
    }

    /// <summary>
    /// The game calls RefreshRecipeList unconditionally after TryCraft. When
    /// the craft was denied nothing changed, so skip that refresh entirely.
    /// </summary>
    internal static bool ShouldSuppressRecipeListRefresh(PlayerCamera camera)
    {
        if (!IsCurrentCraftAttempt(camera) || craftAttemptChangesInventory ||
            ShouldForceMultiplayerRefresh(camera, null))
        {
            return false;
        }

        craftAttemptFrame = -1;
        craftAttemptChangesInventory = false;
        return true;
    }

    private static bool IsCurrentCraftAttempt(PlayerCamera camera)
    {
        int cameraId = camera != null ? camera.GetInstanceID() : 0;
        return craftAttemptFrame == Time.frameCount &&
               craftAttemptCameraId == cameraId;
    }

    internal static void RefreshAfterCraft(PlayerCamera camera)
    {
        if (camera == null || CraftingSequence.InProgress || Recipes.recipes == null ||
            camera.selectedRecipe < 0 || camera.selectedRecipe >= Recipes.recipes.Count)
        {
            return;
        }

        // Rebuild the vanilla preview objects too; RefreshSelectedRecipe alone
        // only updates counters/text on the pre-craft preview objects.
        camera.RefreshCurrentlySelectedRecipe();
    }

    internal static void TickDeferredRecipeListRefresh(PlayerCamera camera)
    {
        if (!recipeListDirty || camera == null || camera.craftingPanel == null ||
            !camera.craftingPanel.activeInHierarchy ||
            CraftingSequence.InProgress ||
            Time.unscaledTime - lastCraftCompletedAt < CraftBurstQuietSeconds)
        {
            return;
        }

        // A failed craft sequence can dirty the list without changing the
        // inventory. Replanning every visible recipe in that case is pure
        // waste, so skip the rebuild while the accessibility signature holds.
        if (ReferenceEquals(camera, cachedRecipeListCamera) &&
            cachedRecipeListReady &&
            !ShouldForceMultiplayerRefresh(camera, null) &&
            string.Equals(cachedRecipeListSettingsKey, RecipeListSettingsKey(),
                StringComparison.Ordinal) &&
            string.Equals(cachedRecipeListSignature,
                camera.body != null
                    ? CraftingInventory.AvailabilitySignature(camera.body)
                    : string.Empty,
                StringComparison.Ordinal))
        {
            recipeListDirty = false;
            return;
        }

        recipeListDirty = false;
        if (!TryRefreshRecipeListIncremental(camera))
        {
            camera.RefreshRecipeList();
        }
    }

    private static bool ShouldForceMultiplayerRefresh(PlayerCamera camera, Item itemFilterOverride)
    {
        if (itemFilterOverride != null)
        {
            return true;
        }

        if (camera == null)
        {
            return false;
        }

        if (!string.Equals(lastRecipeFilterText ?? string.Empty,
                camera.recipeFilter ?? string.Empty, StringComparison.Ordinal))
        {
            return true;
        }

        if (lastRecipeCategoryKey != CurrentRecipeCategoryKey(camera))
        {
            return true;
        }

        return lastRecipeItemFilterId != CurrentRecipeItemFilterId(camera, null);
    }

    private static int CurrentRecipeCategoryKey(PlayerCamera camera)
    {
        object value = SelectedRecipeCategoryField?.GetValue(camera);
        return value is Recipes.RecipeCategory category ? (int)category : -1;
    }

    private static int CurrentRecipeItemFilterId(PlayerCamera camera, Item itemFilterOverride)
    {
        Item itemFilter = itemFilterOverride;
        if (itemFilter == null && camera != null)
        {
            itemFilter = RecipeItemFilterField?.GetValue(camera) as Item;
        }

        return itemFilter != null ? itemFilter.GetInstanceID() : 0;
    }

    private static void RememberRecipeListQuery(PlayerCamera camera, Item itemFilter)
    {
        lastRecipeFilterText = camera != null ? camera.recipeFilter ?? string.Empty : string.Empty;
        lastRecipeCategoryKey = camera != null ? CurrentRecipeCategoryKey(camera) : -1;
        lastRecipeItemFilterId = itemFilter != null ? itemFilter.GetInstanceID() : 0;
    }

    private static bool TryRefreshRecipeListWithAutoCraftsCore(PlayerCamera camera,
        Item itemFilterOverride)
    {
        if (camera == null || camera.recipeListContent == null || Recipes.recipes == null)
        {
            return false;
        }

        Color availableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 1f, 0.5f)
            : Color.white;
        Color unavailableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 0f, 0f)
            : new Color(0.3f, 0.3f, 0.3f);

        Item itemFilter = itemFilterOverride != null
            ? itemFilterOverride
            : RecipeItemFilterField?.GetValue(camera) as Item;
        object selectedCategoryValue = SelectedRecipeCategoryField?.GetValue(camera);
        Recipes.RecipeCategory? selectedCategory = selectedCategoryValue is Recipes.RecipeCategory category
            ? category
            : null;

        bool isMultiplayer = MultiplayerCompat.IsSessionActive;
        CraftingInventory.Snapshot cachedSnapshot = null;
        IReadOnlyDictionary<int, ComponentCraftPlanner.CraftingAvailability> cachedAvailability = null;
        bool usingAvailabilityCache = false;
        if (!isMultiplayer)
        {
            usingAvailabilityCache = CraftingAvailabilityCache.TryGet(camera,
                out cachedSnapshot, out cachedAvailability);
        }

        string recipeListCacheKey = RecipeListCacheKey(camera, itemFilter, selectedCategory,
            usingAvailabilityCache);
        if (TryReuseCachedRecipeRows(camera, recipeListCacheKey))
        {
            RememberRecipeListQuery(camera, itemFilter);
            RecipeItemFilterField?.SetValue(camera, null);
            RefreshDynamic(camera);
            return true;
        }

        CancelRecipeRowBuild();
        InvalidateRecipeListCache();
        int buildGeneration = ++recipeBuildGeneration;
        if (RecipeObjectsField?.GetValue(camera) is List<GameObject> oldRows)
        {
            foreach (GameObject row in oldRows)
            {
                ReleaseRecipeRow(row);
            }
        }

        List<GameObject> rows = new List<GameObject>();
        RecipeObjectsField?.SetValue(camera, rows);

        CraftingInventory.Snapshot snapshot = usingAvailabilityCache
            ? cachedSnapshot
            : CraftingTweaksPlugin.ScanMode == CraftingTweaksPlugin.AvailabilityBackend.Vanilla
                ? null
                : CraftingInventory.CaptureSnapshot(camera.body);
        ComponentCraftPlanner.PlanningContext planningContext = snapshot?.PlanningContext;
        IEnumerable<Recipe> visibleRecipes = Recipes.GetVisibleRecipes(itemFilter)
            .OrderBy(recipe => recipe.INT);

        if (selectedCategory.HasValue && string.IsNullOrEmpty(camera.recipeFilter) && itemFilter == null)
        {
            visibleRecipes = visibleRecipes.Where(recipe => recipe.category == selectedCategory.Value);
        }

        if (!string.IsNullOrEmpty(camera.recipeFilter) && itemFilter == null)
        {
            visibleRecipes = visibleRecipes.Where(recipe => RecipeMatchesFilter(recipe, camera.recipeFilter));
        }

        List<(Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability)> source =
            visibleRecipes
                .Select(recipe => (recipe, CachedOrLiveAvailability(recipe, camera.body,
                    planningContext, cachedAvailability)))
                .ToList();

        List<(Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability)> list =
            source.Where(row => row.availability.CanCraft).ToList();
        list.AddRange(source.Where(row => !row.availability.CanCraft));

        CraftingInventory.Snapshot counterSnapshot = snapshot;
        if (CraftingTweaksPlugin.InventoryCounters.Value && counterSnapshot == null)
        {
            counterSnapshot = CraftingInventory.CaptureSnapshot(camera.body);
        }

        // Together calls RefreshRecipeList from several sync paths. A
        // time-sliced builder can be cancelled midway and leave a partially
        // populated list, so multiplayer builds the page synchronously.
        int initialRows = isMultiplayer
            ? list.Count
            : Mathf.Min(list.Count, CraftingTweaksPlugin.RecipeRowsPerFrame);
        for (int i = 0; i < initialRows; i++)
        {
            BuildRecipeRow(camera, rows, list[i].recipe, list[i].availability, i,
                availableColor, unavailableColor, counterSnapshot);
        }

        camera.recipeListContent.sizeDelta = new Vector2(1f, list.Count * 64f);
        RecipeItemFilterField?.SetValue(camera, null);
        camera.RefreshCurrentlySelectedRecipe();
        SetRecipeListCache(camera, recipeListCacheKey, list.Count, initialRows >= list.Count);
        if (!isMultiplayer && initialRows < list.Count && CraftingTweaksPlugin.IsLoaded)
        {
            recipeBuildCoroutine = CraftingTweaksRuntime.StartCoroutine(
                BuildRecipeRowsOverTime(camera, rows, list, initialRows,
                    availableColor, unavailableColor, counterSnapshot, buildGeneration));
        }

        RememberRecipeListQuery(camera, itemFilter);
        return true;
    }

    private static IEnumerator BuildRecipeRowsOverTime(PlayerCamera camera, List<GameObject> rows,
        List<(Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability)> list,
        int startIndex, Color availableColor, Color unavailableColor,
        CraftingInventory.Snapshot counterSnapshot, int buildGeneration)
    {
        int rowsThisFrame = 0;
        for (int i = startIndex; i < list.Count; i++)
        {
            if (buildGeneration != recipeBuildGeneration || camera == null)
            {
                yield break;
            }

            BuildRecipeRow(camera, rows, list[i].recipe, list[i].availability, i,
                availableColor, unavailableColor, counterSnapshot);
            rowsThisFrame++;
            if (rowsThisFrame >= CraftingTweaksPlugin.RecipeRowsPerFrame)
            {
                rowsThisFrame = 0;
                yield return null;
            }
        }

        recipeBuildCoroutine = null;
        if (buildGeneration == recipeBuildGeneration)
        {
            cachedRecipeListReady = true;
        }
    }

    private static void BuildRecipeRow(PlayerCamera camera, List<GameObject> rows, Recipe recipe,
        ComponentCraftPlanner.CraftingAvailability availability, int index, Color availableColor,
        Color unavailableColor, CraftingInventory.Snapshot counterSnapshot)
    {
        GameObject row = AcquireRecipeRow(camera);
        PopulateRecipeRow(camera, row, recipe, availability, index, availableColor,
            unavailableColor, counterSnapshot);
        rows.Add(row);
    }

    private static void PopulateRecipeRow(PlayerCamera camera, GameObject row, Recipe recipe,
        ComponentCraftPlanner.CraftingAvailability availability, int index, Color availableColor,
        Color unavailableColor, CraftingInventory.Snapshot counterSnapshot)
    {
        row.GetComponent<RectTransform>().anchoredPosition = new Vector2(-9f, -index * 64f);
        row.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = recipe.fullName;
        row.transform.GetChild(0).GetComponent<TextMeshProUGUI>().color =
            availability.CanCraft ? availableColor : unavailableColor;
        row.transform.GetChild(1).GetComponent<TextMeshProUGUI>().text = recipe.INT.ToString();
        row.transform.GetChild(1).GetComponent<TextMeshProUGUI>().color = camera.RecipeINTToColor(recipe.INT);

        (Sprite sprite, Color color) = recipe.resultSprite;
        Image icon = row.transform.GetChild(2).GetComponent<Image>();
        icon.sprite = sprite;
        icon.color = RecipeIconColor(camera, recipe, availability, color);
        icon.GetComponent<RectTransform>().sizeDelta =
            PlayerCamera.ImageSizeDelta(sprite.texture, 3f, 42f);

        row.GetComponent<Image>().color = availability.CanCraft ? availableColor : unavailableColor;
        int recipeIndex = recipe.index;
        Button button = row.GetComponent<Button>();
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(() => camera.SelectRecipe(recipeIndex));

        UITooltip tooltip = row.GetComponent<UITooltip>() ?? row.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        tooltip.tipName = recipe.simpleName;
        tooltip.tipDesc = recipe.description;

        RecipeRowBinding binding = row.GetComponent<RecipeRowBinding>() ?? row.AddComponent<RecipeRowBinding>();
        binding.RecipeIndex = recipe.index;
        binding.Availability = availability;

        RefreshRecipeRowCounter(row, recipe, counterSnapshot);
    }

    private static GameObject AcquireRecipeRow(PlayerCamera camera)
    {
        for (int i = recipeRowPool.Count - 1; i >= 0; i--)
        {
            GameObject row = recipeRowPool[i];
            recipeRowPool.RemoveAt(i);
            if (row == null)
            {
                continue;
            }

            row.transform.SetParent(camera.recipeListContent, false);
            row.SetActive(true);
            return row;
        }

        return Utils.Create("Special/RecipeBox", camera.recipeListContent);
    }

    internal static void PrewarmRecipeRowPool(PlayerCamera camera)
    {
        if (CraftingTweaksPlugin.PrewarmRecipeRowsWhileClosed?.Value != true ||
            camera?.recipeListContent == null ||
            camera.craftingPanel == null ||
            camera.craftingPanel.activeInHierarchy)
        {
            return;
        }

        int target = Mathf.Clamp(CraftingTweaksPlugin.PrewarmedRecipeRowPoolSize?.Value ?? 18,
            0, 100);
        int perTick = Mathf.Clamp(CraftingTweaksPlugin.RecipeRowsPrewarmedPerTick?.Value ?? 2,
            0, 20);
        if (perTick <= 0)
        {
            return;
        }

        PruneNullRecipeRows();
        int toCreate = Mathf.Min(perTick, target - recipeRowPool.Count);
        for (int i = 0; i < toCreate; i++)
        {
            GameObject row = Utils.Create("Special/RecipeBox", camera.recipeListContent);
            row.SetActive(false);
            recipeRowPool.Add(row);
        }
    }

    private static void PruneNullRecipeRows()
    {
        for (int i = recipeRowPool.Count - 1; i >= 0; i--)
        {
            if (recipeRowPool[i] == null)
            {
                recipeRowPool.RemoveAt(i);
            }
        }
    }

    private static void ReleaseRecipeRow(GameObject row)
    {
        if (row == null)
        {
            return;
        }

        row.SetActive(false);
        recipeRowPool.Add(row);
    }

    internal static void InvalidateRecipeListCache()
    {
        cachedRecipeListCamera = null;
        cachedRecipeListKey = null;
        cachedRecipeListReady = false;
        cachedRecipeListHeight = 0f;
        cachedRecipeListRowCount = 0;
        cachedRecipeListSignature = null;
        cachedRecipeListSettingsKey = null;
    }

    private static void SetRecipeListCache(PlayerCamera camera, string key, int rowCount,
        bool ready)
    {
        if (string.IsNullOrEmpty(key))
        {
            InvalidateRecipeListCache();
            return;
        }

        cachedRecipeListCamera = camera;
        cachedRecipeListKey = key;
        cachedRecipeListReady = ready;
        cachedRecipeListHeight = rowCount * 64f;
        cachedRecipeListRowCount = rowCount;
        cachedRecipeListSignature = camera != null && camera.body != null
            ? CraftingInventory.AvailabilitySignature(camera.body)
            : string.Empty;
        cachedRecipeListSettingsKey = RecipeListSettingsKey();
    }

    private static string RecipeListSettingsKey()
    {
        return string.Join("|",
            PlayerCamera.clearerRecipes ? "C" : "D",
            CraftingTweaksPlugin.ScanMode.ToString(),
            CraftingTweaksPlugin.PlannerMaxDepth.ToString(),
            CraftingTweaksPlugin.InventoryCounters?.Value == true ? "I" : "-",
            CraftingTweaksPlugin.ComponentAutoCraft?.Value == true ? "A" : "-",
            MultiplayerCompat.IsSessionActive ? "MP" : "SP",
            (Recipes.recipes?.Count ?? 0).ToString(),
            RecipeVisibilityKey());
    }

    private static bool TryReuseCachedRecipeRows(PlayerCamera camera, string key)
    {
        if (CraftingTweaksPlugin.CacheRecipeListRowsWhileClosed?.Value != true ||
            camera == null ||
            string.IsNullOrEmpty(key) ||
            !ReferenceEquals(camera, cachedRecipeListCamera) ||
            !cachedRecipeListReady ||
            key != cachedRecipeListKey ||
            RecipeObjectsField?.GetValue(camera) is not List<GameObject> rows ||
            rows.Count != cachedRecipeListRowCount ||
            !string.Equals(cachedRecipeListSignature,
                camera.body != null ? CraftingInventory.AvailabilitySignature(camera.body) : string.Empty,
                StringComparison.Ordinal))
        {
            return false;
        }

        foreach (GameObject row in rows)
        {
            if (row == null)
            {
                InvalidateRecipeListCache();
                return false;
            }

            if (row.transform.parent != camera.recipeListContent)
            {
                row.transform.SetParent(camera.recipeListContent, false);
            }

            row.SetActive(true);
        }

        camera.recipeListContent.sizeDelta = new Vector2(1f, cachedRecipeListHeight);
        return true;
    }

    private static string RecipeListCacheKey(PlayerCamera camera, Item itemFilter,
        Recipes.RecipeCategory? selectedCategory, bool usingAvailabilityCache)
    {
        if (camera == null)
        {
            return null;
        }

        int bodyId = camera.body != null ? camera.body.GetInstanceID() : 0;
        int itemFilterId = itemFilter != null ? itemFilter.GetInstanceID() : 0;
        int availabilityGeneration = usingAvailabilityCache
            ? CraftingAvailabilityCache.CachedGeneration
            : -1;
        string category = selectedCategory.HasValue
            ? selectedCategory.Value.ToString()
            : string.Empty;
        return string.Join("|",
            camera.GetInstanceID().ToString(),
            bodyId.ToString(),
            (camera.body != null ? camera.body.skills.INT : 0).ToString(),
            itemFilterId.ToString(),
            category,
            camera.recipeFilter ?? string.Empty,
            PlayerCamera.clearerRecipes ? "C" : "D",
            CraftingTweaksPlugin.ScanMode.ToString(),
            CraftingTweaksPlugin.PlannerMaxDepth.ToString(),
            CraftingTweaksPlugin.InventoryCounters?.Value == true ? "I" : "-",
            CraftingTweaksPlugin.ComponentAutoCraft?.Value == true ? "A" : "-",
            availabilityGeneration.ToString(),
            MultiplayerCompat.IsSessionActive ? "MP" : "SP",
            (Recipes.recipes?.Count ?? 0).ToString(),
            RecipeVisibilityKey());
    }

    private static string RecipeVisibilityKey()
    {
        if (Recipes.recipes == null)
        {
            return "0:0";
        }

        int count = 0;
        int hash = 17;
        foreach (Recipe recipe in Recipes.recipes)
        {
            if (recipe == null || !recipe.visible)
            {
                continue;
            }

            count++;
            unchecked
            {
                hash = hash * 31 + recipe.index;
            }
        }

        return count.ToString() + ":" + hash.ToString();
    }

    private static void CancelRecipeRowBuild()
    {
        if (recipeBuildCoroutine != null)
        {
            CraftingTweaksRuntime.StopCoroutine(recipeBuildCoroutine);
        }

        recipeBuildCoroutine = null;
    }

    private static bool RecipeMatchesFilter(Recipe recipe, string filter)
    {
        if (recipe == null || string.IsNullOrEmpty(filter))
        {
            return true;
        }

        if (ContainsIgnoreCase(recipe.simpleName, filter))
        {
            return true;
        }

        foreach (RecipeItem ingredient in recipe.items)
        {
            if (ingredient == null)
            {
                continue;
            }

            if (ingredient.specific && !string.IsNullOrEmpty(ingredient.specificId))
            {
                string localized = SafeIngredientSpecificName(ingredient);
                if (ContainsIgnoreCase(localized, filter) ||
                    ContainsIgnoreCase(ingredient.specificId, filter))
                {
                    return true;
                }
            }

            if (ingredient.quality != null &&
                (ContainsIgnoreCase(ingredient.quality.id, filter) ||
                 ContainsIgnoreCase(ingredient.quality.LocaleName, filter)))
            {
                return true;
            }
        }

        return false;
    }

    private static string SafeIngredientSpecificName(RecipeItem ingredient)
    {
        try
        {
            return ingredient.isLiquid
                ? Locale.GetOther(ingredient.specificId)
                : Locale.GetItem(ingredient.specificId);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool ContainsIgnoreCase(string source, string value)
    {
        return !string.IsNullOrEmpty(source) &&
               !string.IsNullOrEmpty(value) &&
               source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static ComponentCraftPlanner.CraftingAvailability UiAvailability(Recipe recipe,
        Body body, ComponentCraftPlanner.PlanningContext planningContext)
    {
        return CraftingTweaksPlugin.ScanMode == CraftingTweaksPlugin.AvailabilityBackend.Vanilla ||
               planningContext == null
            ? ComponentCraftPlanner.GetAvailability(recipe, body)
            : ComponentCraftPlanner.GetAvailability(recipe, planningContext);
    }

    private static ComponentCraftPlanner.CraftingAvailability CachedOrLiveAvailability(Recipe recipe,
        Body body, ComponentCraftPlanner.PlanningContext planningContext,
        IReadOnlyDictionary<int, ComponentCraftPlanner.CraftingAvailability> cachedAvailability)
    {
        if (recipe != null &&
            cachedAvailability != null &&
            cachedAvailability.TryGetValue(recipe.index, out ComponentCraftPlanner.CraftingAvailability cached))
        {
            return cached;
        }

        return UiAvailability(recipe, body, planningContext);
    }

    internal static void RefreshRecipeRows(PlayerCamera camera)
    {
        Ensure(camera);
        if (!CraftingTweaksPlugin.InventoryCounters.Value || camera?.body == null ||
            RecipeObjectsField?.GetValue(camera) is not List<GameObject> rows || Recipes.recipes == null)
        {
            return;
        }

        CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
        ComponentCraftPlanner.PlanningContext planningContext = snapshot.PlanningContext;
        Dictionary<string, Queue<Recipe>> byName = Recipes.recipes
            .Where(recipe => recipe != null && recipe.visible)
            .GroupBy(recipe => recipe.simpleName)
            .ToDictionary(group => group.Key, group => new Queue<Recipe>(group));

        foreach (GameObject row in rows)
        {
            if (row == null)
            {
                continue;
            }

            UITooltip tooltip = row.GetComponent<UITooltip>();
            if (tooltip == null || !byName.TryGetValue(tooltip.tipName, out Queue<Recipe> candidates) ||
                candidates.Count == 0)
            {
                continue;
            }

            Recipe recipe = TryGetBoundRecipe(row) ?? candidates.Dequeue();
            if (row.transform.childCount <= 2)
            {
                continue;
            }

            ApplyRecipeAvailabilityStyle(camera, row, recipe, planningContext);

            RefreshRecipeRowCounter(row, recipe, snapshot);
        }

        RefreshSelectedRecipe(camera);
    }

    private static bool TryRefreshRecipeListIncremental(PlayerCamera camera)
    {
        if (camera == null || camera.recipeListContent == null || Recipes.recipes == null ||
            RecipeItemFilterField?.GetValue(camera) != null)
        {
            return false;
        }

        if (RecipeObjectsField?.GetValue(camera) is not List<GameObject> rows || rows.Count == 0)
        {
            return false;
        }

        object categoryValue = SelectedRecipeCategoryField?.GetValue(camera);
        Recipes.RecipeCategory? selectedCategory = categoryValue is Recipes.RecipeCategory category
            ? category
            : null;

        IEnumerable<Recipe> visibleRecipes = Recipes.GetVisibleRecipes(null)
            .OrderBy(recipe => recipe.INT);
        if (selectedCategory.HasValue && string.IsNullOrEmpty(camera.recipeFilter))
        {
            visibleRecipes = visibleRecipes.Where(recipe => recipe.category == selectedCategory.Value);
        }

        if (!string.IsNullOrEmpty(camera.recipeFilter))
        {
            visibleRecipes = visibleRecipes.Where(recipe => RecipeMatchesFilter(recipe,
                camera.recipeFilter));
        }

        CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
        ComponentCraftPlanner.PlanningContext planningContext = snapshot?.PlanningContext;
        IReadOnlyDictionary<int, ComponentCraftPlanner.CraftingAvailability> cachedAvailability = null;
        if (!MultiplayerCompat.IsSessionActive)
        {
            CraftingAvailabilityCache.TryGet(camera, out _, out cachedAvailability);
        }

        List<(Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability)> source =
            visibleRecipes
                .Select(recipe => (recipe, CachedOrLiveAvailability(recipe, camera.body,
                    planningContext, cachedAvailability)))
                .ToList();

        List<(Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability)> list =
            source.Where(row => row.availability.CanCraft).ToList();
        list.AddRange(source.Where(row => !row.availability.CanCraft));
        if (list.Count != rows.Count)
        {
            return false;
        }

        Dictionary<int, GameObject> byRecipe = new Dictionary<int, GameObject>();
        foreach (GameObject row in rows)
        {
            RecipeRowBinding binding = row != null ? row.GetComponent<RecipeRowBinding>() : null;
            if (binding == null || binding.RecipeIndex < 0 ||
                !byRecipe.TryAdd(binding.RecipeIndex, row))
            {
                return false;
            }
        }

        foreach ((Recipe recipe, _) in list)
        {
            if (recipe == null || !byRecipe.ContainsKey(recipe.index))
            {
                return false;
            }
        }

        Color availableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 1f, 0.5f)
            : Color.white;
        Color unavailableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 0f, 0f)
            : new Color(0.3f, 0.3f, 0.3f);

        rows.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            (Recipe recipe, ComponentCraftPlanner.CraftingAvailability availability) = list[i];
            GameObject row = byRecipe[recipe.index];
            PopulateRecipeRow(camera, row, recipe, availability, i, availableColor,
                unavailableColor, snapshot);
            rows.Add(row);
        }

        camera.recipeListContent.sizeDelta = new Vector2(1f, list.Count * 64f);
        RecipeItemFilterField?.SetValue(camera, null);
        camera.RefreshCurrentlySelectedRecipe();
        SetRecipeListCache(camera, RecipeListCacheKey(camera, null, selectedCategory, false),
            list.Count, true);
        RememberRecipeListQuery(camera, null);
        return true;
    }

    private static void RefreshRecipeRowCounter(GameObject row, Recipe recipe,
        CraftingInventory.Snapshot snapshot)
    {
        if (!CraftingTweaksPlugin.InventoryCounters.Value || row == null || recipe == null ||
            snapshot == null || row.transform.childCount <= 2)
        {
            return;
        }

        Transform spriteSquare = row.transform.GetChild(2);
        TextMeshProUGUI count = spriteSquare.Find(CountName)?.GetComponent<TextMeshProUGUI>();
        if (count == null)
        {
            count = CreateText(CountName, spriteSquare, string.Empty, 14f,
                TextAlignmentOptions.BottomRight);
            RectTransform rect = count.rectTransform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = rect.anchorMin;
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-4f, -3f);
            rect.sizeDelta = new Vector2(72f, 20f);
        }

        float amount = CraftingInventory.ResultCountAvailable(snapshot.AccessibleItems, recipe.result);
        count.text = amount > 0.01f ? $"({FormatAmount(amount)})" : string.Empty;
        TextMeshProUGUI rowName = row.transform.childCount > 0
            ? row.transform.GetChild(0).GetComponent<TextMeshProUGUI>()
            : null;
        if (rowName != null)
        {
            count.color = rowName.color;
        }
    }

    private static Recipe TryGetBoundRecipe(GameObject row)
    {
        RecipeRowBinding binding = row != null ? row.GetComponent<RecipeRowBinding>() : null;
        if (binding == null || Recipes.recipes == null ||
            binding.RecipeIndex < 0 || binding.RecipeIndex >= Recipes.recipes.Count)
        {
            return null;
        }

        return Recipes.recipes[binding.RecipeIndex];
    }

    private static void ApplyRecipeAvailabilityStyle(PlayerCamera camera, GameObject row, Recipe recipe,
        ComponentCraftPlanner.PlanningContext planningContext = null)
    {
        if (camera == null || row == null || recipe == null)
        {
            return;
        }

        ComponentCraftPlanner.CraftingAvailability availability =
            UiAvailability(recipe, camera.body,
                planningContext ?? ComponentCraftPlanner.CaptureContext(camera.body));
        RecipeRowBinding binding = row.GetComponent<RecipeRowBinding>();
        if (binding != null)
        {
            binding.Availability = availability;
        }
        Color availableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 1f, 0.5f)
            : Color.white;
        Color unavailableColor = PlayerCamera.clearerRecipes
            ? new Color(0.5f, 0f, 0f)
            : new Color(0.3f, 0.3f, 0.3f);
        Color rowColor = availability.CanCraft ? availableColor : unavailableColor;

        if (row.transform.childCount > 0 &&
            row.transform.GetChild(0).TryGetComponent(out TextMeshProUGUI nameText))
        {
            nameText.color = rowColor;
        }

        if (row.TryGetComponent(out Image rowImage))
        {
            rowImage.color = rowColor;
        }

        if (row.transform.childCount > 2 &&
            row.transform.GetChild(2).TryGetComponent(out Image icon))
        {
            (Sprite _, Color resultColor) = recipe.resultSprite;
            icon.color = RecipeIconColor(camera, recipe, availability, resultColor);
        }
    }

    private static void EnhanceIngredientPreviews(PlayerCamera camera, Recipe recipe)
    {
        if (recipe == null || RecipePreviewObjectsField?.GetValue(camera) is not List<GameObject> previews)
        {
            return;
        }

        List<Item> matches = CraftingInventory.GetItemsForRecipeThorough(camera.body, recipe);
        List<(RecipeItem ingredient, Item item)> visible = new List<(RecipeItem, Item)>();
        Dictionary<string, float> neededByRequirement = new Dictionary<string, float>();
        foreach (RecipeItem recipeItem in recipe.items)
        {
            string key = CraftingInventory.RequirementKey(recipeItem);
            float used = CraftingInventory.RequirementUseAmount(recipeItem);
            neededByRequirement[key] = neededByRequirement.TryGetValue(key, out float existing)
                ? existing + used
                : used;
        }

        for (int i = 0; i < matches.Count && i < recipe.items.Count; i++)
        {
            if (matches[i] != null)
            {
                visible.Add((recipe.items[i], matches[i]));
            }
        }

        CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
        HashSet<string> labeledRequirements = new HashSet<string>();
        int visibleIndex = 0;
        for (int i = 0; i < previews.Count && visibleIndex < visible.Count; i++)
        {
            GameObject preview = previews[i];
            if (preview == null || IsContainerPreview(preview))
            {
                continue;
            }

            GameObject containerPreview = FindFollowingContainerPreview(previews, i);
            RecipeItem ingredient;
            Item item;
            (ingredient, item) = visible[visibleIndex++];
            if (CraftingTweaksPlugin.ConditionBars.Value &&
                preview.transform.Find("ConditionBar") == null &&
                preview.transform.Find(ConditionBarName) == null)
            {
                CreateConditionBar(preview.transform, Mathf.Clamp01(item.condition));
            }

            if (!CraftingTweaksPlugin.InventoryCounters.Value)
            {
                continue;
            }

            TextMeshProUGUI counter = preview.transform.Find(IngredientCountName)
                ?.GetComponent<TextMeshProUGUI>();
            if (counter == null)
            {
                counter = CreateText(IngredientCountName, preview.transform, string.Empty, 13f,
                    TextAlignmentOptions.MidlineRight);
                RectTransform rect = counter.rectTransform;
                rect.anchorMin = new Vector2(0f, 0.5f);
                rect.anchorMax = rect.anchorMin;
                rect.pivot = new Vector2(1f, 0.5f);
                rect.anchoredPosition = new Vector2(-5f, 0f);
                rect.sizeDelta = new Vector2(80f, 22f);
            }

            PositionIngredientCounter(preview, containerPreview, counter);

            string requirementKey = CraftingInventory.RequirementKey(ingredient);
            if (!labeledRequirements.Add(requirementKey))
            {
                counter.text = string.Empty;
                continue;
            }

            float available = CraftingInventory.IngredientCountAvailable(snapshot.AccessibleItems, ingredient);
            float used = neededByRequirement.TryGetValue(requirementKey, out float required)
                ? required
                : CraftingInventory.RequirementUseAmount(ingredient);
            counter.text = $"({FormatAmount(available)}/{FormatAmount(used)})";
            counter.color = Color.white;
        }
    }

    private static bool IsContainerPreview(GameObject preview)
    {
        return preview != null &&
               preview.name.StartsWith("RecipeContainerPreview", StringComparison.Ordinal);
    }

    private static GameObject FindFollowingContainerPreview(List<GameObject> previews, int previewIndex)
    {
        if (previews == null)
        {
            return null;
        }

        for (int next = previewIndex + 1; next < previews.Count; next++)
        {
            GameObject candidate = previews[next];
            if (candidate == null)
            {
                continue;
            }

            return IsContainerPreview(candidate) ? candidate : null;
        }

        return null;
    }

    private static void PositionIngredientCounter(GameObject preview, GameObject containerPreview,
        TextMeshProUGUI counter)
    {
        if (counter == null)
        {
            return;
        }

        if (containerPreview != null &&
            preview != null &&
            preview.TryGetComponent(out RectTransform previewRect) &&
            containerPreview.TryGetComponent(out RectTransform containerRect) &&
            previewRect.rect.width > 0f &&
            containerRect.rect.width > 0f &&
            Mathf.Abs(containerRect.anchoredPosition.x - previewRect.anchoredPosition.x) > 0.01f)
        {
            float containerLeft = containerRect.anchoredPosition.x - previewRect.anchoredPosition.x +
                                  containerRect.rect.xMin;
            float offsetX = containerLeft - 5f - previewRect.rect.xMin;
            counter.rectTransform.anchoredPosition = new Vector2(offsetX, 0f);
            return;
        }

        counter.rectTransform.anchoredPosition = new Vector2(containerPreview != null ? -45f : -5f, 0f);
    }

    private static void RefreshIngredientText(PlayerCamera camera, Recipe recipe)
    {
        if (camera?.craftingPanel == null || recipe == null || camera.craftingPanel.transform.childCount <= 8)
        {
            return;
        }

        TextMeshProUGUI ingredientText = camera.craftingPanel.transform
            .GetChild(8).GetComponent<TextMeshProUGUI>();
        if (ingredientText != null)
        {
            ingredientText.text = BuildIngredientTextWithAutoCrafts(recipe, camera.body);
        }
    }

    private static string BuildIngredientTextWithAutoCrafts(Recipe recipe, Body body)
    {
        return BuildIngredientTextWithAutoCrafts(recipe,
            ComponentCraftPlanner.CreateIngredientDisplayContext(body));
    }

    private static string BuildIngredientTextWithAutoCrafts(Recipe recipe,
        ComponentCraftPlanner.PlanningContext planningContext)
    {
        return BuildIngredientTextWithAutoCrafts(recipe,
            ComponentCraftPlanner.CreateIngredientDisplayContext(planningContext));
    }

    private static string BuildIngredientTextWithAutoCrafts(Recipe recipe,
        ComponentCraftPlanner.IngredientDisplayContext context)
    {
        if (recipe == null)
        {
            return string.Empty;
        }

        string text = string.Empty;

        foreach (RecipeItem recit in recipe.items)
        {
            ComponentCraftPlanner.CraftingIngredientAvailability availability =
                ComponentCraftPlanner.TryConsumeIngredientForDisplay(recit, context);
            text += "<color=#FFFFFF>";
            text += IngredientMarker(availability);
            text += IngredientDisplayName(recit) + "\n";
            text += "<color=#666666>";

            if (recit.isLiquid)
            {
                if (!recit.specific)
                {
                    text += Locale.GetOther("craftliquidquality")
                        .Replace("<1>", recit.quality.amount.ToString("0.#"))
                        .Replace("<2>", recit.quality.LocaleName) + "\n";
                }
                else if (recit.minimumCondition > 0f)
                {
                    text += Locale.GetOther("craftml")
                        .Replace("<>", recit.minimumCondition.ToString("0.#")) + "\n";
                }

                continue;
            }

            if (!recit.specific)
            {
                text += Locale.GetOther("craftitemquality")
                    .Replace("<1>", recit.quality.amount.ToString("0.#"))
                    .Replace("<2>", recit.quality.LocaleName);
                KeyValuePair<CraftingQuality, string> example =
                    Recipes.QualityExamples.FirstOrDefault(entry =>
                        entry.Key.id == recit.quality.id &&
                        Math.Abs(entry.Key.amount - recit.quality.amount) < 0.001f);
                if (example.Value != null)
                {
                    text += Locale.GetOther("craftexample").Replace("<>", Locale.GetItem(example.Value));
                }

                text += "\n";
            }

            if (recit.minimumCondition > 0f)
            {
                text += Locale.GetOther("craftcondition")
                    .Replace("<>", (recit.minimumCondition * 100f).ToString("0.#")) + "\n";
            }
        }

        return text;
    }

    private static string IngredientMarker(ComponentCraftPlanner.CraftingIngredientAvailability availability)
    {
        return availability switch
        {
            ComponentCraftPlanner.CraftingIngredientAvailability.Available => "<sprite index=23>",
            ComponentCraftPlanner.CraftingIngredientAvailability.AutoCraftable =>
                "<color=#ffa500><sprite index=17 tint=1></color>",
            _ => "<sprite index=24>"
        };
    }

    private static string IngredientDisplayName(RecipeItem recit)
    {
        if (recit == null)
        {
            return string.Empty;
        }

        if (recit.specific)
        {
            return recit.isLiquid ? Locale.GetOther(recit.specificId) : Locale.GetItem(recit.specificId);
        }

        return recit.isLiquid
            ? Locale.GetOther("craftanyliquid")
            : Locale.GetOther((recit.quality.id == "hammering" || recit.quality.id == "cutting")
                ? "craftanytool"
                : "craftanyitem");
    }

    private static void CreateConditionBar(Transform parent, float condition)
    {
        GameObject root = new GameObject(ConditionBarName, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        root.transform.SetParent(parent, false);
        RectTransform rect = root.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = rect.anchorMin;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, -18f);
        rect.sizeDelta = new Vector2(24f, 4f);
        Image background = root.GetComponent<Image>();
        background.color = new Color(0.1f, 0.1f, 0.1f, 0.85f);
        background.raycastTarget = false;

        GameObject fillObject = new GameObject("Fill", typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        fillObject.transform.SetParent(root.transform, false);
        RectTransform fillRect = fillObject.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(condition, 1f);
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        Image fill = fillObject.GetComponent<Image>();
        fill.color = PlayerCamera.ConditionToColor(condition);
        fill.raycastTarget = false;
    }

    internal static void RefreshRail(PlayerCamera camera)
    {
        if (camera == null || !controlRail)
        {
            return;
        }

        Recipe selected = SelectedRecipe(camera);
        bool isQuick = selected != null && QuickCraftStore.Contains(selected);
        bool overrideArmed = selected != null && FavoriteCraftOverride.IsArmed(selected);
        bool pinned = selected != null && camera.pinnedRecipe != null &&
            camera.pinnedRecipe.Value == selected.index;

        if (pinIcon) pinIcon.color = pinned ? Color.white : new Color(0.55f, 0.55f, 0.55f, 1f);
        if (quickIcon) quickIcon.color = isQuick
            ? new Color(1f, 0.08f, 0.12f, 1f)
            : new Color(0.78f, 0.16f, 0.2f, 1f);
        if (favoriteOverrideIcon) favoriteOverrideIcon.color = overrideArmed
            ? new Color(1f, 0.68f, 0.08f, 1f)
            : new Color(0.78f, 0.5f, 0.08f, 1f);
    }

    internal static void RefreshQuickCrafts(PlayerCamera camera)
    {
        if (camera == null)
        {
            return;
        }

        Ensure(camera);
        if (!quickContent)
        {
            return;
        }

        for (int i = quickContent.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(quickContent.GetChild(i).gameObject);
        }

        CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
        ComponentCraftPlanner.PlanningContext planningContext = snapshot.PlanningContext;
        List<Recipe> recipes = QuickCraftStore.ResolveRecipes();
        int rowCount = (recipes.Count + 2) / 3;
        quickRoot.GetComponent<RectTransform>().sizeDelta =
            new Vector2(220f, 44f + rowCount * 70f);
        quickContent.sizeDelta = new Vector2(0f, rowCount * 70f);
        for (int i = 0; i < recipes.Count; i++)
        {
            Recipe recipe = recipes[i];
            ComponentCraftPlanner.CraftingAvailability availability =
                UiAvailability(recipe, camera.body, planningContext);
            GameObject buttonObject = CreateThinButtonObject($"Recipe_{i}", quickContent, () =>
            {
                if (CraftingSequence.InProgress)
                {
                    camera.PlayUISound(PlayerCamera.UISoundType.Deny);
                    return;
                }

                int displayRecipeIndex = camera.selectedRecipe;
                camera.PlayUISound(PlayerCamera.UISoundType.MiniClick);
                CraftingTweaksPlugin.StartComponentSequence(
                    camera, recipe.index, displayRecipeIndex);
            });

            int column = i % 3;
            int row = i / 3;
            RectTransform rect = buttonObject.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = rect.anchorMin;
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(8f + column * 70f, -row * 70f);
            rect.sizeDelta = new Vector2(64f, 64f);

            GameObject iconObject = new GameObject("Icon", typeof(RectTransform),
                typeof(CanvasRenderer), typeof(Image));
            iconObject.layer = buttonObject.layer;
            iconObject.transform.SetParent(buttonObject.transform, false);
            RectTransform iconRect = iconObject.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.5f, 0.5f);
            iconRect.anchorMax = iconRect.anchorMin;
            iconRect.pivot = new Vector2(0.5f, 0.5f);
            iconRect.anchoredPosition = Vector2.zero;
            iconRect.sizeDelta = new Vector2(48f, 48f);
            Image icon = iconObject.GetComponent<Image>();
            (Sprite resultSprite, Color resultColor) = recipe.resultSprite;
            ApplyFavoriteIconStyle(icon, camera, recipe, availability, resultSprite, resultColor);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            iconRect.sizeDelta = PlayerCamera.ImageSizeDelta(icon.sprite.texture, 4f, 52f);

            UITooltip tooltip = buttonObject.AddComponent<UITooltip>();
            tooltip.skipLocale = true;
            tooltip.tipName = recipe.simpleName;
            tooltip.tipDesc = FavoriteTooltip(camera, recipe, availability, planningContext);
            FavoriteTooltipRefresher refresher = buttonObject.AddComponent<FavoriteTooltipRefresher>();
            refresher.Camera = camera;
            refresher.Recipe = recipe;
            refresher.Icon = icon;
            refresher.IconRect = iconRect;
            refresher.BaseSprite = resultSprite;
            refresher.BaseColor = resultColor;
            refresher.Tooltip = tooltip;
            refresher.Refresh(availability, planningContext);
        }

    }

    private static Color RecipeIconColor(PlayerCamera camera, Recipe recipe,
        ComponentCraftPlanner.CraftingAvailability availability, Color baseColor)
    {
        if (camera?.body != null && recipe != null && camera.body.skills.INT < recipe.INT)
        {
            return new Color(0.42f, 0.42f, 0.42f, 0.95f);
        }

        if (availability == null || !availability.CanCraft)
        {
            return Desaturate(baseColor, 0f, 0.92f);
        }

        return baseColor;
    }

    private static Color Desaturate(Color color, float saturation, float alpha)
    {
        float gray = color.r * 0.299f + color.g * 0.587f + color.b * 0.114f;
        return new Color(
            Mathf.Lerp(gray, color.r, saturation),
            Mathf.Lerp(gray, color.g, saturation),
            Mathf.Lerp(gray, color.b, saturation),
            alpha);
    }

    private static void ApplyFavoriteIconStyle(Image icon, PlayerCamera camera, Recipe recipe,
        ComponentCraftPlanner.CraftingAvailability availability, Sprite baseSprite, Color baseColor)
    {
        if (icon == null || baseSprite == null)
        {
            return;
        }

        bool tooSkilled = camera?.body != null && recipe != null &&
                          camera.body.skills.INT < recipe.INT;
        if (tooSkilled)
        {
            icon.sprite = FavoriteVariantSprite(baseSprite, baseColor, true);
            icon.color = Color.white;
            return;
        }

        if (availability == null || !availability.CanCraft)
        {
            icon.sprite = FavoriteVariantSprite(baseSprite, baseColor, false);
            icon.color = Color.white;
            return;
        }

        icon.sprite = baseSprite;
        icon.color = baseColor;
    }

    private static Sprite FavoriteVariantSprite(Sprite source, Color tint, bool stencil)
    {
        if (source == null || source.texture == null)
        {
            return source;
        }

        Color32 tint32 = tint;
        string key = string.Join("|",
            source.GetInstanceID().ToString(),
            stencil ? "stencil" : "gray",
            tint32.r.ToString(),
            tint32.g.ToString(),
            tint32.b.ToString(),
            tint32.a.ToString());
        if (favoriteSpriteVariants.TryGetValue(key, out Sprite cached) && cached)
        {
            return cached;
        }

        try
        {
            Sprite variant = CreateFavoriteVariantSprite(source, tint, stencil);
            favoriteSpriteVariants[key] = variant;
            return variant;
        }
        catch (Exception exception)
        {
            CraftingTweaksPlugin.Log?.LogDebug(
                $"Could not build favorite icon variant for {source.name}: {exception.Message}");
            return source;
        }
    }

    private static Sprite CreateFavoriteVariantSprite(Sprite source, Color tint, bool stencil)
    {
        Rect textureRect = source.textureRect;
        int width = Mathf.Max(1, Mathf.RoundToInt(textureRect.width));
        int height = Mathf.Max(1, Mathf.RoundToInt(textureRect.height));

        Texture2D readable = ReadSpriteTexture(source, textureRect, width, height);
        Color32[] sourcePixels = readable.GetPixels32();
        UnityEngine.Object.Destroy(readable);

        Color32[] outputPixels = new Color32[sourcePixels.Length];
        for (int i = 0; i < sourcePixels.Length; i++)
        {
            Color pixel = sourcePixels[i];
            float alpha = pixel.a * tint.a;
            if (alpha <= 0.001f)
            {
                outputPixels[i] = new Color32(255, 255, 255, 0);
                continue;
            }

            if (stencil)
            {
                outputPixels[i] = new Color(0.46f, 0.46f, 0.46f, Mathf.Min(alpha, 0.98f));
                continue;
            }

            Color tinted = new Color(pixel.r * tint.r, pixel.g * tint.g,
                pixel.b * tint.b, alpha);
            float gray = tinted.r * 0.299f + tinted.g * 0.587f + tinted.b * 0.114f;
            outputPixels[i] = new Color(gray, gray, gray, Mathf.Min(alpha, 0.96f));
        }

        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = source.name + (stencil ? "_CraftingTweaksStencil" : "_CraftingTweaksGray"),
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixels32(outputPixels);
        texture.Apply(false, true);

        Vector2 pivot = new Vector2(
            source.rect.width > 0f ? source.pivot.x / source.rect.width : 0.5f,
            source.rect.height > 0f ? source.pivot.y / source.rect.height : 0.5f);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height),
            pivot, source.pixelsPerUnit);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Texture2D ReadSpriteTexture(Sprite source, Rect textureRect, int width, int height)
    {
        RenderTexture previous = RenderTexture.active;
        RenderTexture renderTexture = RenderTexture.GetTemporary(source.texture.width,
            source.texture.height, 0, RenderTextureFormat.ARGB32);
        try
        {
            Graphics.Blit(source.texture, renderTexture);
            RenderTexture.active = renderTexture;
            Texture2D readable = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            readable.ReadPixels(new Rect(Mathf.RoundToInt(textureRect.x),
                Mathf.RoundToInt(textureRect.y), width, height), 0, 0);
            readable.Apply(false, false);
            return readable;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(renderTexture);
        }
    }

    private static string FavoriteTooltip(PlayerCamera camera, Recipe recipe,
        ComponentCraftPlanner.CraftingAvailability availability,
        ComponentCraftPlanner.PlanningContext planningContext = null)
    {
        string ingredients = (planningContext == null
            ? BuildIngredientTextWithAutoCrafts(recipe, camera?.body)
            : BuildIngredientTextWithAutoCrafts(recipe, planningContext)).TrimEnd();
        string craftState = availability?.CanCraft == true
            ? (availability.UsesAutoCraft
                ? "\n<color=#ffa500><sprite index=17 tint=1></color> Missing components can be auto-crafted."
                : "\n<sprite index=23> Craftable now.")
            : "\n<sprite index=24> Missing ingredients.";

        return "<color=#FFFFFF>Ingredients</color>\n" +
               ingredients +
               craftState +
               "\n\n<color=#FFFFFF>Description</color>\n" +
               recipe.description +
               "\n\nClick to craft once.";
    }

    private sealed class FavoriteTooltipRefresher : MonoBehaviour, IPointerEnterHandler
    {
        internal PlayerCamera Camera;
        internal Recipe Recipe;
        internal Image Icon;
        internal RectTransform IconRect;
        internal Sprite BaseSprite;
        internal Color BaseColor;
        internal UITooltip Tooltip;

        public void OnPointerEnter(PointerEventData eventData)
        {
            Refresh();
        }

        private void OnEnable()
        {
            Refresh();
        }

        internal void Refresh()
        {
            ComponentCraftPlanner.PlanningContext planningContext = Camera?.body == null
                ? null
                : ComponentCraftPlanner.CaptureContext(Camera.body);
            Refresh(planningContext);
        }

        internal void Refresh(ComponentCraftPlanner.PlanningContext planningContext)
        {
            ComponentCraftPlanner.CraftingAvailability availability =
                UiAvailability(Recipe, Camera?.body, planningContext);
            Refresh(availability, planningContext);
        }

        internal void Refresh(ComponentCraftPlanner.CraftingAvailability availability,
            ComponentCraftPlanner.PlanningContext planningContext = null)
        {
            if (Tooltip == null || Recipe == null)
            {
                return;
            }

            if (Icon != null && BaseSprite != null)
            {
                ApplyFavoriteIconStyle(Icon, Camera, Recipe, availability, BaseSprite, BaseColor);
                if (IconRect != null && Icon.sprite != null && Icon.sprite.texture != null)
                {
                    IconRect.sizeDelta = PlayerCamera.ImageSizeDelta(Icon.sprite.texture, 4f, 52f);
                }
            }

            Tooltip.tipName = Recipe.simpleName;
            Tooltip.tipDesc = FavoriteTooltip(Camera, Recipe, availability, planningContext);
        }
    }

    private sealed class RecipeRowBinding : MonoBehaviour
    {
        internal int RecipeIndex = -1;
        internal ComponentCraftPlanner.CraftingAvailability Availability;
    }

    internal static void RefreshDynamic(PlayerCamera camera)
    {
        Ensure(camera);
        UpdateBioChemGauge(camera);
        RefreshRail(camera);

        // Avoid the extra snapshot/row-counter pass during a craft burst.
        if (!CraftingSequence.InProgress &&
            Time.unscaledTime - lastCraftCompletedAt >= CraftBurstQuietSeconds &&
            camera != null && camera.body != null)
        {
            CraftingInventory.Snapshot snapshot = CraftingInventory.CaptureSnapshot(camera.body);
            RefreshQuickCraftAvailability(camera, snapshot);
            RefreshRecipeRowCounters(camera, snapshot);
        }
    }

    private static void RefreshQuickCraftAvailability(PlayerCamera camera,
        CraftingInventory.Snapshot snapshot)
    {
        if (camera == null || camera.body == null || !quickContent || snapshot == null)
        {
            return;
        }

        ComponentCraftPlanner.PlanningContext planningContext = snapshot.PlanningContext;
        for (int i = 0; i < quickContent.childCount; i++)
        {
            FavoriteTooltipRefresher refresher =
                quickContent.GetChild(i).GetComponent<FavoriteTooltipRefresher>();
            if (refresher == null)
            {
                continue;
            }

            refresher.Camera = camera;
            refresher.Refresh(planningContext);
        }
    }

    private static void RefreshRecipeRowCounters(PlayerCamera camera,
        CraftingInventory.Snapshot snapshot)
    {
        if (!CraftingTweaksPlugin.InventoryCounters.Value || camera == null ||
            snapshot == null || RecipeObjectsField?.GetValue(camera) is not List<GameObject> rows)
        {
            return;
        }

        Dictionary<string, Queue<Recipe>> byName = null;
        foreach (GameObject row in rows)
        {
            if (row == null || row.transform.childCount <= 2)
            {
                continue;
            }

            Recipe recipe = TryGetBoundRecipe(row);
            if (recipe == null)
            {
                if (byName == null)
                {
                    byName = Recipes.recipes
                        .Where(candidate => candidate != null && candidate.visible)
                        .GroupBy(candidate => candidate.simpleName)
                        .ToDictionary(group => group.Key, group => new Queue<Recipe>(group));
                }

                UITooltip tooltip = row.GetComponent<UITooltip>();
                if (tooltip == null ||
                    !byName.TryGetValue(tooltip.tipName, out Queue<Recipe> candidates) ||
                    candidates.Count == 0)
                {
                    continue;
                }

                recipe = candidates.Dequeue();
            }

            RefreshRecipeRowCounter(row, recipe, snapshot);
        }
    }

    private static void UpdateBioChemGauge(PlayerCamera camera)
    {
        if (!gaugeRoot || camera?.body == null)
        {
            return;
        }

        gaugeRoot.SetActive(CraftingTweaksPlugin.BioChemGauge.Value);
        if (!gaugeRoot.activeSelf)
        {
            return;
        }

        CraftingInventory.BioChemTotals(camera.body, out float amount, out float capacity,
            out Item representativeContainer);
        float fill = capacity <= 0f ? 0f : Mathf.Clamp01(amount / capacity);
        RectTransform fillRect = gaugeFill.rectTransform;
        fillRect.anchorMax = new Vector2(fill, 1f);

        Color color = new Color(0.65f, 1f, 0f, 1f);
        if (Liquids.Registry != null && Liquids.Registry.TryGetValue("biochem", out LiquidType liquid))
        {
            color = liquid.color;
        }

        gaugeFill.color = color;
        gaugeDrop.color = color;
        if (representativeContainer != null &&
            representativeContainer.TryGetComponent(out SpriteRenderer renderer) && renderer.sprite != null)
        {
            gaugeContainerIcon.gameObject.SetActive(true);
            gaugeContainerIcon.sprite = renderer.sprite;
            gaugeContainerIcon.color = Color.white;
            float condition = Mathf.Clamp01(representativeContainer.condition);
            gaugeContainerFill.rectTransform.anchorMax = new Vector2(condition, 1f);
            gaugeContainerFill.color = PlayerCamera.ConditionToColor(condition);
        }
        else
        {
            gaugeContainerIcon.gameObject.SetActive(false);
        }

        string name;
        try
        {
            name = Locale.GetOther("biochem");
        }
        catch
        {
            name = "Bio-chem fluid";
        }

        gaugeText.text = $"{name}  {FormatAmount(amount)} / {FormatAmount(capacity)} mL";
    }

    private static Recipe SelectedRecipe(PlayerCamera camera)
    {
        if (camera == null || Recipes.recipes == null || camera.selectedRecipe < 0 ||
            camera.selectedRecipe >= Recipes.recipes.Count)
        {
            return null;
        }

        return Recipes.recipes[camera.selectedRecipe];
    }

    private static void PositionRailOverInfoBox(PlayerCamera camera, RectTransform railRect)
    {
        RectTransform panelRect = camera.craftingPanel.GetComponent<RectTransform>();
        RectTransform infoHeader = camera.craftingPanel.transform.GetChild(9).GetComponent<RectTransform>();
        RectTransform infoBody = camera.craftingPanel.transform.GetChild(10).GetComponent<RectTransform>();
        Vector3[] corners = new Vector3[4];
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        float maxX = float.NegativeInfinity;

        foreach (RectTransform source in new[] { infoHeader, infoBody })
        {
            source.GetWorldCorners(corners);
            foreach (Vector3 worldCorner in corners)
            {
                Vector3 local = panelRect.InverseTransformPoint(worldCorner);
                minY = Mathf.Min(minY, local.y);
                maxY = Mathf.Max(maxY, local.y);
                maxX = Mathf.Max(maxX, local.x);
            }
        }

        const float width = 64f;
        const float inset = 3f;
        railRect.anchorMin = Vector2.zero;
        railRect.anchorMax = Vector2.zero;
        railRect.pivot = Vector2.zero;
        railRect.anchoredPosition = new Vector2(
            maxX - width - inset - panelRect.rect.xMin,
            minY + inset - panelRect.rect.yMin);
        railRect.sizeDelta = new Vector2(width, Mathf.Max(90f, maxY - minY - inset * 2f));
    }

    private static GameObject CreateThinPanelObject(string name, Transform parent, bool raycastTarget)
    {
        GameObject root = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        root.layer = parent.gameObject.layer;
        root.transform.SetParent(parent, false);
        Image image = root.GetComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = raycastTarget;
        AddThinBorder(root.transform, 3f);
        return root;
    }

    private static GameObject CreateThinButtonObject(string name, Transform parent, Action action)
    {
        GameObject root = CreateThinPanelObject(name, parent, true);
        Button button = root.AddComponent<Button>();
        button.targetGraphic = root.GetComponent<Image>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => action());
        return root;
    }

    private static void AddThinBorder(Transform parent, float thickness)
    {
        CreateBorderStrip("Top", parent, new Vector2(0f, 1f), new Vector2(1f, 1f),
            new Vector2(0f, 1f), new Vector2(0f, thickness));
        CreateBorderStrip("Bottom", parent, new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(0f, 0f), new Vector2(0f, thickness));
        CreateBorderStrip("Left", parent, new Vector2(0f, 0f), new Vector2(0f, 1f),
            new Vector2(0f, 0f), new Vector2(thickness, 0f));
        CreateBorderStrip("Right", parent, new Vector2(1f, 0f), new Vector2(1f, 1f),
            new Vector2(1f, 0f), new Vector2(thickness, 0f));
    }

    private static void CreateBorderStrip(string name, Transform parent, Vector2 anchorMin,
        Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta)
    {
        GameObject strip = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(Image));
        strip.layer = parent.gameObject.layer;
        strip.transform.SetParent(parent, false);
        RectTransform rect = strip.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = sizeDelta;
        Image image = strip.GetComponent<Image>();
        image.color = Color.white;
        image.raycastTarget = false;
    }

    private static TextMeshProUGUI CreateText(string name, Transform parent, string text,
        float fontSize, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform),
            typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textObject.layer = parent.gameObject.layer;
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI label = textObject.GetComponent<TextMeshProUGUI>();
        label.text = text;
        label.font = nativeText.font;
        label.fontSharedMaterial = nativeText.fontSharedMaterial;
        label.fontSize = fontSize;
        label.enableAutoSizing = true;
        label.fontSizeMin = Mathf.Max(8f, fontSize * 0.58f);
        label.fontSizeMax = fontSize;
        label.alignment = alignment;
        label.enableWordWrapping = false;
        label.raycastTarget = false;
        return label;
    }

    private static string FormatAmount(float amount)
    {
        return Mathf.Abs(amount - Mathf.Round(amount)) < 0.05f
            ? Mathf.RoundToInt(amount).ToString()
            : amount.ToString("0.#");
    }

    private static Sprite HeartSprite()
    {
        return heartSprite ??= CreatePixelSprite(new[]
        {
            "..###...###..",
            ".#####.#####.",
            "#############",
            "#############",
            ".###########.",
            "..#########..",
            "...#######...",
            "....#####....",
            ".....###.....",
            "......#......"
        }, "CraftingTweaksHeart");
    }

    private static Sprite StarSprite()
    {
        return starSprite ??= CreatePixelSprite(new[]
        {
            ".....###.....",
            ".....###.....",
            "....#####....",
            "#############",
            ".###########.",
            "...#######...",
            "...#######...",
            "..###...###..",
            ".##.......##."
        }, "CraftingTweaksStar");
    }

    private static Sprite CreatePixelSprite(string[] rows, string name)
    {
        int width = rows.Max(row => row.Length);
        int height = rows.Length;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name + "Texture",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        Color32 clear = new Color32(255, 255, 255, 0);
        Color32 solid = new Color32(255, 255, 255, 255);
        Color32[] pixels = Enumerable.Repeat(clear, width * height).ToArray();
        for (int y = 0; y < height; y++)
        {
            string row = rows[height - 1 - y];
            for (int x = 0; x < row.Length; x++)
            {
                pixels[y * width + x] = row[x] == '#' ? solid : clear;
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height),
            new Vector2(0.5f, 0.5f), 16f);
        sprite.name = name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    internal static void DestroyRuntimeSprites()
    {
        DestroySprite(ref heartSprite);
        DestroySprite(ref starSprite);
        foreach (Sprite sprite in favoriteSpriteVariants.Values)
        {
            DestroySprite(sprite);
        }

        favoriteSpriteVariants.Clear();
    }

    private static void DestroySprite(ref Sprite sprite)
    {
        if (!sprite)
        {
            return;
        }

        Texture texture = sprite.texture;
        UnityEngine.Object.Destroy(sprite);
        if (texture)
        {
            UnityEngine.Object.Destroy(texture);
        }

        sprite = null;
    }

    private static void DestroySprite(Sprite sprite)
    {
        if (!sprite)
        {
            return;
        }

        Texture texture = sprite.texture;
        UnityEngine.Object.Destroy(sprite);
        if (texture)
        {
            UnityEngine.Object.Destroy(texture);
        }
    }
}
