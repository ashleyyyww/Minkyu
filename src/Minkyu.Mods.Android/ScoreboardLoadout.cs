using Il2Cpp;
using Il2CppAssets.Scripts.Database;
using Il2CppAssets.Scripts.UI.Panels;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Minkyu.Mods;

internal static class ScoreboardLoadout
{
    private sealed record Pose(RectTransform Rect, Vector2 Min, Vector2 Max, Vector2 Pivot, Vector2 Size, Vector3 Position, Vector3 Scale)
    {
        internal void Restore()
        {
            if (Rect == null) return;
            Rect.anchorMin = Min;
            Rect.anchorMax = Max;
            Rect.pivot = Pivot;
            Rect.sizeDelta = Size;
            Rect.localPosition = Position;
            Rect.localScale = Scale;
        }
    }

    private static Transform group, root;
    private static Image characterPortrait, elfinPortrait;
    private static GameObject portraits;
    private static bool rootActive;
    private static bool modified;
    private static PnlPreparation preparationOwner;
    private static Transform layoutHeader, layoutRefresh;
    private static Button selectButton;
    private static Button.ButtonClickedEvent nativeSelect;
    private static Button.ButtonClickedEvent directSelect;
    private static readonly Dictionary<int, Pose> original = new();
    private static GameObject dice, artistLabel;
    private static PnlPreparation controlsOwner;
    private static float nextCheck, nextLayoutCheck;

    internal static void HidePreparationControls(PnlPreparation preparation)
    {
        if (preparation == null) return;
        if (controlsOwner != preparation)
        {
            controlsOwner = preparation;
            dice = artistLabel = null;
        }
        if (dice == null) dice = preparation.transform.Find("RightRoot/Top/ImgRandomBg")?.gameObject;
        if (artistLabel == null) artistLabel = preparation.transform.Find("RightRoot/Top/RootLevelConfigShow/ImgArtistMask")?.gameObject;
        HideControls();
    }

    private static void HideControls()
    {
        if (dice != null && dice.activeSelf) dice.SetActive(false);
        if (artistLabel != null && artistLabel.activeSelf) artistLabel.SetActive(false);
    }

    internal static void Tick()
    {
        if (controlsOwner == null || Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + .1f;
        if (controlsOwner.isActiveAndEnabled) HideControls();
    }

    internal static void Refresh(PnlRank panel)
    {
        if (CustomLeaderboards.MenuClosing || panel == null || !panel.isActiveAndEnabled) return;
        var preparation = panel.GetComponentInParent<PnlPreparation>();
        HidePreparationControls(preparation);
        var top = preparation?.transform.Find("RightRoot/Top");
        if (top == null) return;
        if (group != top)
        {
            Restore();
            original.Clear();
            group = top;
            preparationOwner = preparation;
            layoutHeader = layoutRefresh = null;
            root = top.Find("RootLevelConfigShow");
            rootActive = root?.gameObject.activeSelf == true;
            portraits = null;
            selectButton = FindSelectButton(top);
            nativeSelect = selectButton?.onClick;
            directSelect = null;
        }
        if (!Mod.On("Characters.Enabled"))
        {
            Restore();
            HidePreparationControls(preparation);
            return;
        }
        var header = panel.transform.Find("Mask/ImgBaseDarkP/ImgTittleBaseP");
        var refresh = header?.Find("BtnRefresh");
        if (root == null) root = group.Find("RootLevelConfigShow");
        if (header == null || refresh == null || root == null) return;
        if (!modified)
        {
            rootActive = root.gameObject.activeSelf;
            nativeSelect = selectButton?.onClick;
        }
        layoutHeader = header;
        layoutRefresh = refresh;
        modified = true;
        root.gameObject.SetActive(true);

        Remember(group);
        group.localPosition = group.parent.InverseTransformPoint(header.TransformPoint(new Vector3(refresh.localPosition.x - 220, refresh.localPosition.y, 0)));
        SetRect(root, new Vector2(-40, 0), new Vector2(180, 40));
        SetRect(root.Find("ImgLevelLockBg"), new Vector2(-65, 0), new Vector2(32, 32));
        SetRect(root.Find("BtnLockLevelConfig"), new Vector2(-65, 0), new Vector2(44, 48));
        SetRect(root.Find("BtnOpenPnllevelConfig"), new Vector2(20, 0), new Vector2(125, 48));
        if (selectButton != null)
        {
            if (directSelect == null)
            {
                directSelect = new Button.ButtonClickedEvent();
                directSelect.AddListener((UnityAction)(Action)(() => Mod.Guard(OpenSelection)));
            }
            selectButton.onClick = directSelect;
        }
        HideControls();

        if (portraits == null)
        {
            portraits = new GameObject("Minkyu.Loadout", Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>());
            portraits.transform.SetParent(root, false);
            characterPortrait = AddImage("Character");
            elfinPortrait = AddImage("Elfin");
            SetRect(portraits.transform, new Vector2(8, 0), new Vector2(104, 44), remember: false);
        }
        portraits.SetActive(true);
        characterPortrait.sprite = ScoreboardCharacters.Portrait(true, DataHelper.selectedRoleIndex);
        elfinPortrait.sprite = ScoreboardCharacters.Portrait(false, DataHelper.selectedElfinIndex);
        characterPortrait.enabled = characterPortrait.sprite != null;
        elfinPortrait.enabled = elfinPortrait.sprite != null;
    }

    private static Button FindSelectButton(Transform top) => top.Find("RootLevelConfigShow/BtnOpenPnllevelConfig")?.GetComponent<Button>();

    internal static void EnsureVisible(PnlRank panel)
    {
        if (!Mod.On("Characters.Enabled") || Time.unscaledTime < nextLayoutCheck) return;
        nextLayoutCheck = Time.unscaledTime + .1f;
        var preparation = panel.GetComponentInParent<PnlPreparation>();
        if (!IsRelocated(preparation) || root == null || !root.gameObject.activeSelf) Refresh(panel);
    }

    private static bool IsRelocated(PnlPreparation preparation) =>
        Mod.On("Characters.Enabled") && modified && preparation != null && preparationOwner == preparation &&
        group != null && layoutHeader != null && layoutRefresh != null && layoutHeader.gameObject.activeInHierarchy &&
        Vector3.Distance(group.position, layoutHeader.TransformPoint(new Vector3(layoutRefresh.localPosition.x - 220, layoutRefresh.localPosition.y, 0))) < .5f;

    private static void OpenSelection()
    {
        // The native preset popup can open empty on Android; use its Custom action.
        PnlLevelConfig.ShowLevelConfigSelect(new LevelConfigSelectionData
        {
            selectionType = LevelConfigSelectionData.SelectionType.StageSelect,
            isSetSelectInfo = false,
            selectedCharacterIndex = DataHelper.selectedRoleIndex,
            selectedElfinIndex = DataHelper.selectedElfinIndex
        });
    }

    private static Image AddImage(string name)
    {
        var imageObject = new GameObject(name, Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>(), Il2CppInterop.Runtime.Il2CppType.Of<CanvasRenderer>(), Il2CppInterop.Runtime.Il2CppType.Of<Image>());
        imageObject.transform.SetParent(portraits.transform, false);
        var image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        SetRect(image.transform, new Vector2(name == "Character" ? -26 : 26, 0), new Vector2(44, 44), remember: false);
        return image;
    }

    private static void Remember(Transform transform)
    {
        var rect = transform?.TryCast<RectTransform>();
        if (rect == null) return;
        var id = rect.GetInstanceID();
        if (!original.ContainsKey(id))
            original.Add(id, new(rect, rect.anchorMin, rect.anchorMax, rect.pivot, rect.sizeDelta, rect.localPosition, rect.localScale));
    }

    private static void SetRect(Transform transform, Vector2 position, Vector2 size, bool remember = true)
    {
        var rect = transform?.TryCast<RectTransform>();
        if (rect == null) return;
        if (remember) Remember(transform);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one;
    }

    private static void Restore()
    {
        if (!modified) return;
        foreach (var pose in original.Values) pose.Restore();
        if (portraits != null) portraits.SetActive(false);
        if (root != null) root.gameObject.SetActive(rootActive);
        if (selectButton != null && nativeSelect != null) selectButton.onClick = nativeSelect;
        original.Clear();
        modified = false;
    }
}
