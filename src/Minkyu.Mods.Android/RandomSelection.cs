using HarmonyLib;
using Il2Cpp;
using Il2CppAssets.Scripts.Database;
using Il2CppAssets.Scripts.Helpers;
using Il2CppAssets.Scripts.UI.Panels;
using Il2CppAssets.Scripts.UI.Panels.PnlRole;
using Il2CppInterop.Runtime;
using Il2CppPeroTools2.Resources;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Minkyu.Mods;

// Edits the game's character and elfin random pools.
internal static class RandomSelection
{
    private static PnlRole rolePanel;
    private static PnlElfin elfinPanel;
    private static Button roleButton, elfinButton;
    private static Sprite includedSprite, excludedSprite;
    private static float nextRefresh;

    internal static void Open(PnlRole panel)
    {
        if (rolePanel != panel) roleButton = null;
        rolePanel = panel;
        RefreshRole();
    }

    internal static void Open(PnlElfin panel)
    {
        if (elfinPanel != panel) elfinButton = null;
        elfinPanel = panel;
        RefreshElfin();
    }

    internal static void Tick()
    {
        if (rolePanel == null && elfinPanel == null) return;
        if (Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .1f;
        if (rolePanel != null && rolePanel.isActiveAndEnabled) RefreshRole();
        if (elfinPanel != null && elfinPanel.isActiveAndEnabled) RefreshElfin();
    }

    private static Button Create(Transform parent, SelectableFancyPanel fancy, Action click)
    {
        const string name = "Minkyu.RandomSelection";
        var applyParent = fancy?.applyButton?.m_BtnApply?.transform.parent;
        var existing = (applyParent?.Find(name) ?? parent.Find(name))?.GetComponent<Button>();
        if (existing != null) return existing;
        if (includedSprite == null || excludedSprite == null)
        {
            var data = ResourcesManager.instance.LoadFromName<GlobalScriptableObjectData>("GlobalScriptableObjectData");
            includedSprite = PnlElfin.GetSprite(data.btnRandomOn);
            excludedSprite = PnlElfin.GetSprite(data.btnRandomOff);
            if (includedSprite == null || excludedSprite == null) throw new InvalidOperationException("Native random-selection icons unavailable");
        }
        var go = new GameObject(name, Il2CppType.Of<RectTransform>(), Il2CppType.Of<CanvasRenderer>(), Il2CppType.Of<Image>(), Il2CppType.Of<Button>());
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        var image = go.GetComponent<Image>();
        image.preserveAspect = true;
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
        button.onClick.AddListener((UnityAction)(Action)(() => Mod.Guard(click)));
        return button;
    }

    private static void AnchorToApply(Button button, SelectableFancyPanel fancy)
    {
        var apply = fancy?.applyButton?.m_BtnApply;
        if (apply == null) return;
        var applyRect = apply.transform.TryCast<RectTransform>();
        var parent = applyRect != null ? applyRect.parent : apply.transform.parent;
        if (parent == null) return;
        if (button.transform.parent != parent)
        {
            button.transform.SetParent(parent, false);
            button.transform.SetAsLastSibling();
        }
        var rect = button.GetComponent<RectTransform>();
        if (applyRect == null) return;
        rect.anchorMin = applyRect.anchorMin;
        rect.anchorMax = applyRect.anchorMax;
        rect.pivot = applyRect.pivot;
        rect.sizeDelta = new Vector2(76, 76);
        rect.anchoredPosition = applyRect.anchoredPosition - new Vector2(applyRect.rect.width * .5f + 54, 0);
        rect.localScale = Vector3.one;
    }

    private static void RefreshRole()
    {
        if (rolePanel == null || !rolePanel.isActiveAndEnabled) return;
        var fancy = rolePanel.fancyPanel;
        if (roleButton == null) roleButton = Create(rolePanel.transform, fancy, ToggleRole);
        AnchorToApply(roleButton, fancy);
        var info = rolePanel.currCharacterInfo;
        var pool = DBLevelConfig.roleRandomSetting;
        var valid = info != null && pool != null && info.listIndex >= 0 && info.listIndex < pool.Count;
        roleButton.gameObject.SetActive(!rolePanel.isNavigationShowActive);
        roleButton.interactable = valid && IAPHelper.CheckRoleIsUnlocked(info);
        roleButton.image.sprite = valid && pool[info.listIndex] ? includedSprite : excludedSprite;
    }

    private static void RefreshElfin()
    {
        if (elfinPanel == null || !elfinPanel.isActiveAndEnabled) return;
        var fancy = elfinPanel.fancyPanel;
        if (elfinButton == null) elfinButton = Create(elfinPanel.transform, fancy, ToggleElfin);
        AnchorToApply(elfinButton, fancy);
        // Replace the desktop button on Android.
        if (elfinPanel.btnChangeRandom != null && elfinPanel.btnChangeRandom.gameObject.activeSelf) elfinPanel.btnChangeRandom.gameObject.SetActive(false);
        var info = elfinPanel.m_CurElfineInfo;
        var database = GlobalDataBase.dbLevelConfig;
        var pool = DBLevelConfig.elfinRandomSetting;
        var valid = info != null && pool != null && info.listIndex >= 0 && info.listIndex < pool.Count;
        elfinButton.gameObject.SetActive(true);
        elfinButton.interactable = valid && database != null && database.IsDataUnlock(info.listIndex, "elfin");
        elfinButton.image.sprite = valid && pool[info.listIndex] ? includedSprite : excludedSprite;
    }

    private static void ToggleRole()
    {
        RefreshRole();
        if (roleButton == null || !roleButton.isActiveAndEnabled || !roleButton.interactable) return;
        // The 6.9.0 role handler has this legacy name but edits the displayed role's pool flag.
        rolePanel.OnClickSetElfinRandom();
        GlobalDataBase.dbLevelConfig.CheckStageRandomConfig();
        RefreshRole();
    }

    private static void ToggleElfin()
    {
        RefreshElfin();
        if (elfinButton == null || !elfinButton.isActiveAndEnabled || !elfinButton.interactable) return;
        elfinPanel.OnClickSetElfinRandom();
        RefreshElfin();
    }
}

[HarmonyPatch(typeof(PnlRole), nameof(PnlRole.OnEnable))]
internal static class RoleRandomSelectionOpen
{
    private static void Postfix(PnlRole __instance) => Mod.Guard(() => RandomSelection.Open(__instance));
}

[HarmonyPatch(typeof(PnlElfin), nameof(PnlElfin.OnEnable))]
internal static class ElfinRandomSelectionOpen
{
    private static void Postfix(PnlElfin __instance) => Mod.Guard(() => RandomSelection.Open(__instance));
}
