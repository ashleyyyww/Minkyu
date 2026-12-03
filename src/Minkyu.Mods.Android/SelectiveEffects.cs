using HarmonyLib;
using Il2Cpp;
using Il2CppAssets.Scripts.Database;
using Il2CppAssets.Scripts.GameCore.HostComponent;
using Il2CppAssets.Scripts.GameCore.Managers;
using Il2CppAssets.Scripts.GameCore.GameObjectLogics.GameObjectManager;
using Il2CppAssets.Scripts.PeroTools.Managers;
using Il2CppAssets.Scripts.UI.Panels;
using Il2CppGameLogic;
using Il2CppAssets.Scripts.UI.GameMain;
using UnityEngine;
using UnityEngine.UI;

namespace Minkyu.Mods;

internal static class SelectiveEffects
{
    internal static bool InBattle;
    private static readonly Dictionary<int, (Renderer Renderer, bool Enabled)> renderers = new();
    private static readonly Dictionary<int, (Graphic Graphic, bool Enabled)> graphics = new();
    private static readonly Dictionary<int, (Graphic Graphic, Color Color)> colors = new();
    private static readonly Dictionary<int, (Transform Transform, Vector3 Original, Vector3 Applied)> scales = new();
    private static readonly Dictionary<int, (GameObject Object, bool Active)> objects = new();
    private static readonly Dictionary<int, (Il2CppSpine.Unity.SkeletonAnimation Animation, float Alpha)> enemyAlpha = new();
    private static bool snapshotHooked;
    private static bool enabled, all, judgement, perfect, great, pass, girlHit, hold, music, heart, boss, dust, hurt, elfin, stars, truePerfect;
    private static bool fever, feverBackground, feverStars, feverTransition, hit, hitAnimation;
    private static bool health, score, progress, pause, combo, background, floorOnly, hitPoints, girl, hideElfin;
    private static int judgementSize;

    private static void Snapshot()
    {
        if (Mod.Settings == null) return;
        enabled = Mod.On("Effects.Enabled");
        all = Mod.On("Effects.All");
        judgement = Mod.On("Effects.Judgement");
        perfect = Mod.On("Effects.Perfect");
        great = Mod.On("Effects.Great");
        pass = Mod.On("Effects.Pass");
        girlHit = Mod.On("Effects.GirlHit");
        hold = Mod.On("Effects.Hold");
        music = Mod.On("Effects.Music");
        heart = Mod.On("Effects.Heart");
        boss = Mod.On("Effects.Boss");
        dust = Mod.On("Effects.Dust");
        hurt = Mod.On("Effects.Hurt");
        elfin = Mod.On("Effects.Elfin");
        stars = Mod.On("Effects.Stars");
        truePerfect = Mod.On("Effects.TruePerfect");
        fever = Mod.On("Effects.Fever");
        feverBackground = Mod.On("Effects.FeverBackground");
        feverStars = Mod.On("Effects.FeverStars");
        feverTransition = Mod.On("Effects.FeverTransition");
        hit = Mod.On("Effects.Hit");
        hitAnimation = Mod.On("Effects.HitAnimation");
        health = Mod.On("Effects.Health");
        score = Mod.On("Effects.Score");
        progress = Mod.On("Effects.Progress");
        pause = Mod.On("Effects.Pause");
        combo = Mod.On("Effects.Combo");
        background = Mod.On("Effects.Background");
        floorOnly = Mod.On("Effects.FloorOnly");
        hitPoints = Mod.On("Effects.HitPoints");
        girl = Mod.On("Effects.Girl");
        hideElfin = Mod.On("Effects.HideElfin");
        judgementSize = Mod.Settings.Get<int>("Effects.JudgementSize");
        if (snapshotHooked) return;
        snapshotHooked = true;
        Mod.Settings.Changed += () => { if (InBattle) Snapshot(); };
    }

    internal static void HideVisuals(GameObject root)
    {
        if (root == null) return;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            renderers.TryAdd(renderer.GetInstanceID(), (renderer, renderer.enabled));
            renderer.enabled = false;
        }
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
        {
            graphics.TryAdd(graphic.GetInstanceID(), (graphic, graphic.enabled));
            graphic.enabled = false;
        }
    }
    private static void HideUi(GameObject root)
    {
        if (root == null) return;
        objects.TryAdd(root.GetInstanceID(), (root, root.activeSelf));
        root.SetActive(false);
    }
    internal static void RestoreVisuals(GameObject root)
    {
        if (root == null || renderers.Count == 0 && graphics.Count == 0) return;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            if (renderers.Remove(renderer.GetInstanceID(), out var state)) renderer.enabled = state.Enabled;
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            if (graphics.Remove(graphic.GetInstanceID(), out var state)) graphic.enabled = state.Enabled;
    }
    internal static void RestoreEnemy(BaseEnemyObjectController enemy)
    {
        RestoreVisuals(enemy.gameObject);
        if (enemyAlpha.Remove(enemy.GetInstanceID(), out var state) && state.Animation != null && state.Animation.skeleton != null) state.Animation.skeleton.a = state.Alpha;
    }
    internal static void HideEnemy(BaseEnemyObjectController enemy)
    {
        var skeleton = enemy.m_SkeletonAnimation?.skeleton;
        if (skeleton == null) return;
        enemyAlpha.TryAdd(enemy.GetInstanceID(), (enemy.m_SkeletonAnimation, skeleton.a));
        skeleton.a = 0;
    }
    internal static void End()
    {
        InBattle = false;
        foreach (var state in renderers.Values) if (state.Renderer != null) state.Renderer.enabled = state.Enabled;
        foreach (var state in graphics.Values) if (state.Graphic != null) state.Graphic.enabled = state.Enabled;
        foreach (var state in colors.Values) if (state.Graphic != null) state.Graphic.color = state.Color;
        foreach (var state in objects.Values) if (state.Object != null) state.Object.SetActive(state.Active);
        foreach (var state in scales.Values)
            if (state.Transform != null && state.Transform.localScale == state.Applied) state.Transform.localScale = state.Original;
        foreach (var state in enemyAlpha.Values)
            if (state.Animation != null && state.Animation.skeleton != null) state.Animation.skeleton.a = state.Alpha;
        renderers.Clear();
        graphics.Clear();
        colors.Clear();
        objects.Clear();
        scales.Clear();
        enemyAlpha.Clear();
    }
    internal static bool Enabled => InBattle && enabled;
    internal static bool HasHiddenVisuals => renderers.Count != 0 || graphics.Count != 0;
    internal static bool HasHiddenEnemies => HasHiddenVisuals || enemyAlpha.Count != 0;
    internal static bool Hide(string key) => Enabled && (all || key == "Hit" && hit);

    internal static bool Wants(string name) => name switch
    {
        "Fever" => fever, "FeverBackground" => feverBackground, "FeverStars" => feverStars, "FeverTransition" => feverTransition,
        "TruePerfect" => truePerfect, "All" => all, "HitAnimation" => hitAnimation, "Hit" => hit, "HitPoints" => hitPoints,
        _ => false
    };

    internal static bool Toggled(string name) => enabled && name switch
    {
        "HitPoints" => hitPoints,
        _ => false
    };
    internal static void EffectCreated(Effect effect, GameObject instance)
    {
        if (!Enabled || instance == null) return;
        if (all) { HideVisuals(instance); return; }
        var uid = effect?.uid ?? instance.name;
        var isPerfect = uid.Contains("Perfect", StringComparison.OrdinalIgnoreCase);
        var isGreat = uid.Contains("Great", StringComparison.OrdinalIgnoreCase);
        var isPass = uid.Contains("Pass", StringComparison.OrdinalIgnoreCase);
        var isJudgement = isPerfect || isGreat || isPass;
        var isGirlFx = uid.Contains("girl_fx_atk", StringComparison.OrdinalIgnoreCase);
        var hide = isJudgement && judgement
            || perfect && isPerfect
            || great && isGreat
            || pass && isPass
            || girlHit && isGirlFx
            || hold && uid.Contains("press_top_fx", StringComparison.OrdinalIgnoreCase)
            || music && (uid.Contains("fx_score", StringComparison.Ordinal) || uid.Contains("TxtScoreGet", StringComparison.Ordinal))
            || heart && (uid.Contains("fx_hp", StringComparison.Ordinal) || uid.Contains("TxtHpGet", StringComparison.Ordinal))
            || boss && uid.Contains("boss", StringComparison.OrdinalIgnoreCase)
            || dust && uid.Contains("dust_fx", StringComparison.OrdinalIgnoreCase)
            || hurt && uid.Contains("TxtHurt", StringComparison.OrdinalIgnoreCase)
            || elfin && uid.Contains("elfin", StringComparison.OrdinalIgnoreCase);
        if (hide) { HideVisuals(instance); return; }
        if (stars && isGirlFx)
        {
            var starRoot = instance.transform.Find("fx_star");
            if (starRoot != null) HideVisuals(starRoot.gameObject);
        }
        if (isJudgement && (judgementSize != 100 || scales.Count != 0))
        {
            var scale = judgementSize / 100f;
            var transform = instance.transform;
            var id = transform.GetInstanceID();
            var original = transform.localScale;
            // Pooled effects may still have our scale.
            if (scales.TryGetValue(id, out var old) && original == old.Applied) original = old.Original;
            var applied = original * scale;
            scales[id] = (transform, original, applied);
            transform.localScale = applied;
        }
    }
    internal static void BattleStart(PnlBattle panel)
    {
        End();
        InBattle = true;
        Snapshot();
        if (!Enabled) return;
        var comp = panel.CurrentBattleUIComp;
        if (comp != null)
        {
            if (health || score)
            {
                var before = panel.GetComponentsInChildren<RectTransform>(true)
                    .Select(t => (Object: t.gameObject, Active: t.gameObject.activeSelf)).ToArray();
                if (health) comp.HideHpAndFeverStateUI();
                if (score) comp.HideScoreValueUI();
                foreach (var state in before)
                    if (state.Object != null && state.Object.activeSelf != state.Active)
                        objects.TryAdd(state.Object.GetInstanceID(), state);
            }
            if (progress && comp.sldProgress != null) HideUi(comp.sldProgress.gameObject);
            if (pause)
            {
                // Keep the pause touch target; hide only its icon.
                var pause = panel.GetComponentsInChildren<Transform>(false)
                    .FirstOrDefault(t => t.name == "ImgPause" && t.parent?.name == "BtnPause");
                if (pause != null)
                    foreach (var graphic in pause.GetComponentsInChildren<Graphic>(true))
                    {
                        colors.TryAdd(graphic.GetInstanceID(), (graphic, graphic.color));
                        var color = graphic.color;
                        color.a = 0;
                        graphic.color = color;
                    }
            }
        }
        if (combo)
            foreach (var name in new[] { "PnlCommonUI", "PnlNewComboUI" })
                HideUi(GameObject.Find(name));
        if (background || floorOnly)
        {
            var scene = GameGlobal.gGameMusicScene;
            if (scene != null)
            {
                if (scene.scenes != null)
                {
                    foreach (var root in scene.scenes)
                        if (root != null) HideStageChildren(root.transform, floorOnly && !background);
                }
                else if (scene.scene != null) HideStageChildren(scene.scene.transform, floorOnly && !background);
            }
        }
        if (hitPoints)
            foreach (var point in Resources.FindObjectsOfTypeAll<HitPointSubControl>())
                if (point.gameObject.activeInHierarchy) HideVisuals(point.gameObject);
        if (girl)
            foreach (var controller in UnityEngine.Resources.FindObjectsOfTypeAll<GirlActionController>())
                if (controller.gameObject.activeInHierarchy)
                {
                    HideVisuals(controller.go);
                    if (controller.ghostSk != null) HideVisuals(controller.ghostSk.gameObject);
                }
        if (hideElfin)
            foreach (var elfin in UnityEngine.Resources.FindObjectsOfTypeAll<ElfinCreate>())
                if (elfin.gameObject.activeInHierarchy && elfin.m_SkeletonMecanim != null) HideVisuals(elfin.m_SkeletonMecanim.gameObject);
    }
    private static void HideStageChildren(Transform root, bool floorOnly)
    {
        // Disabling scene objects would also stop their gameplay scripts.
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var floor = false;
            for (var parent = renderer.transform; parent != null; parent = parent.parent)
            {
                if (parent.name.Contains("floor", StringComparison.OrdinalIgnoreCase) || parent.name.Contains("road", StringComparison.OrdinalIgnoreCase)) floor = true;
                if (parent == root) break;
            }
            if (floorOnly && floor) continue;
            renderers.TryAdd(renderer.GetInstanceID(), (renderer, renderer.enabled));
            renderer.enabled = false;
        }
    }
}

[HarmonyPatch(typeof(Effect), nameof(Effect.CreateInstance))]
internal static class EffectCreationPatch
{
    private static void Postfix(Effect __instance, GameObject __result)
    {
        if (SelectiveEffects.Enabled) Mod.Guard(() => SelectiveEffects.EffectCreated(__instance, __result));
    }
}
[HarmonyPatch(typeof(PnlBattle), nameof(PnlBattle.GameStart))]
internal static class EffectBattleStart
{
    private static void Postfix(PnlBattle __instance) => Mod.Guard(() => SelectiveEffects.BattleStart(__instance));
}
[HarmonyPatch(typeof(PnlBattle), nameof(PnlBattle.OnDestroy))]
internal static class EffectBattleEnd
{
    private static void Prefix() => Mod.Guard(SelectiveEffects.End);
}
[HarmonyPatch(typeof(FeverEffectManager), nameof(FeverEffectManager.ActivateFever))]
internal static class FeverStartPatch
{
    private static void Postfix(FeverEffectManager __instance)
    {
        if (!SelectiveEffects.Enabled || GlobalDataBase.dbTouhou?.isBadApple == true) return;
        Mod.Guard(() =>
        {
            SelectiveEffects.RestoreVisuals(__instance.gameObject);
            if (SelectiveEffects.Wants("Fever")) { SelectiveEffects.HideVisuals(__instance.gameObject); return; }
            if (SelectiveEffects.Wants("FeverBackground")) SelectiveEffects.HideVisuals(__instance.m_Background);
            if (SelectiveEffects.Wants("FeverStars") && __instance.m_Particles != null) foreach (var star in __instance.m_Particles) SelectiveEffects.HideVisuals(star);
        });
    }
}
[HarmonyPatch(typeof(FeverEffectManager), nameof(FeverEffectManager.CancelFeverEffect))]
internal static class FeverEndPatch
{
    private static void Postfix(FeverEffectManager __instance)
    {
        if (!SelectiveEffects.Enabled || !SelectiveEffects.Wants("FeverTransition") || GlobalDataBase.dbTouhou?.isBadApple == true) return;
        Mod.Guard(() =>
        {
            if (__instance.m_EndParticles != null) foreach (var particle in __instance.m_EndParticles) SelectiveEffects.HideVisuals(particle);
            SelectiveEffects.HideVisuals(__instance.gameObject);
        });
    }
}
[HarmonyPatch(typeof(JudgeDisplay), nameof(JudgeDisplay.OnEnable))]
internal static class PerfectJudgementPatch
{
    private static void Prefix(JudgeDisplay __instance)
    {
        if (SelectiveEffects.HasHiddenVisuals) Mod.Guard(() => SelectiveEffects.RestoreVisuals(__instance.gameObject));
    }
    private static void Postfix(JudgeDisplay __instance)
    {
        if (!SelectiveEffects.Enabled || !SelectiveEffects.Wants("TruePerfect")) return;
        Mod.Guard(() =>
        {
            if (BattleRoleAttributeComponent.instance?.judgeState == 0)
                SelectiveEffects.HideVisuals(__instance.gameObject);
        });
    }
}
[HarmonyPatch(typeof(AttackEffectManager), nameof(AttackEffectManager.PlayAttackEffect))]
internal static class HitEffectPatch
{
    private static void Postfix(AttackEffectManager __instance)
    {
        if (SelectiveEffects.Hide("Hit")) Mod.Guard(() => SelectiveEffects.HideVisuals(__instance.m_PlayResult));
    }
}
[HarmonyPatch(typeof(BaseEnemyObjectController), nameof(BaseEnemyObjectController.OnControllerAttacked))]
internal static class EnemyVisualPatch
{
    private static void Postfix(BaseEnemyObjectController __instance)
    {
        if (!SelectiveEffects.Enabled) return;
        Mod.Guard(() =>
        {
            if (SelectiveEffects.Wants("All") || SelectiveEffects.Wants("HitAnimation")) SelectiveEffects.HideEnemy(__instance);
            if (SelectiveEffects.Wants("Hit")) SelectiveEffects.HideVisuals(__instance.transform.Find("out_fx")?.gameObject);
        });
    }
}
[HarmonyPatch(typeof(HitPointSubControl), nameof(HitPointSubControl.Awake))]
internal static class HitPointPatch
{
    private static void Postfix(HitPointSubControl __instance)
    {
        Mod.Guard(() =>
        {
            if (SelectiveEffects.Toggled("HitPoints")) SelectiveEffects.HideVisuals(__instance.gameObject);
        });
    }
}

[HarmonyPatch(typeof(BaseEnemyObjectController), nameof(BaseEnemyObjectController.Init))]
internal static class EnemyReusePatch
{
    private static void Prefix(BaseEnemyObjectController __instance)
    {
        if (SelectiveEffects.HasHiddenEnemies) Mod.Guard(() => SelectiveEffects.RestoreEnemy(__instance));
    }
}

[HarmonyPatch(typeof(Effect), nameof(Effect.Reset))]
internal static class EffectReusePatch
{
    private static void Prefix(GameObject go)
    {
        if (SelectiveEffects.HasHiddenVisuals) Mod.Guard(() => SelectiveEffects.RestoreVisuals(go));
    }
}

[HarmonyPatch(typeof(StatisticsManager), nameof(StatisticsManager.OnBattleEnd))]
internal static class EffectResultsCleanup
{
    private static void Prefix() => Mod.Guard(SelectiveEffects.End);
}
