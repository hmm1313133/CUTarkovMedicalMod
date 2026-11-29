using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// M.U.L.E. 兴奋剂注射器系统。
/// 核心机制：增加负重上限 +10，代价是持续肌肉损伤和患病。
///
/// 负重系统（反编译确认）：
/// - Body.maxEncumberance（float, public）— 负重上限，初始值 11
///   HandlePeriodicChecks 每 0.5 秒重算：基础11 ± 饥饿/渴惩罚 + 技能加成 × encumbrancecap
///   ⚠ 直接设置会被重算覆盖 → 新架构由 Core/MedicalFormula 通过 CCLBody.MaxEncumberance 表达加成
/// - Body.totalEncumberance — 当前总负重（所有物品 totalWeight 之和）
/// - Body.overEncumberance — 超重比例 = totalEncumberance / maxEncumberance - 1，Clamp01
/// - encumbered moodle（读 overEncumberance）：>0.85→4, >0.55→3, >0.3→2, >0→1
/// - overEncumberance 影响移动速度（get_legSpeedMult）、跳跃（Jump）、攻击速度（Attack）、体力恢复
///
/// 减益：立即 +10 患病，每秒各肢体肌肉健康 -0.2，持续 25 分钟；效果期间意识清醒度限制在 90 以下。
/// </summary>
public static class MuleItemSystem
{
    public const string ItemKey = "mule";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("mule.name");
    public static string Description => I18n.Tr("mule.desc");

    private static Sprite? _cachedIcon;

    public static bool IsMuleRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的 M.U.L.E. 物品实例。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsMuleRequest(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<MuleItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<MuleItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "mule-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }
    }

    /// <summary>
    /// M.U.L.E. 使用效果 — 由游戏原生 UseItem 系统通过 useAction 委托调用。
    /// 激活效果控制器，负重上限 +10 持续 40 分钟，肌肉损伤 + 患病持续 25 分钟。
    /// </summary>
    [MedicalUse("mule")]
    private static void MuleUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("M.U.L.E. useAction invoked by game native system.");

        MuleEffectController.Attach(body).ActivateOrRefresh();

        // 消耗物品
        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo($"Applied M.U.L.E.: encumberance boost +{MuleEffectController.CarryWeightBonus} for {MuleEffectController.BuffDuration}s.");
    }

    #region Helper Methods

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "mule.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "M.U.L.E.webp");
                if (!File.Exists(iconPath)) return null;
            }

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "mule-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load M.U.L.E. icon: {ex.Message}");
            return null;
        }
    }

    private static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite? baseSprite)
    {
        if (texture == null) return null;
        if (baseSprite == null)
        {
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
        }

        var baseRect = baseSprite.rect;
        var basePpu = baseSprite.pixelsPerUnit > 0f ? baseSprite.pixelsPerUnit : 32f;
        var widthScale = baseRect.width > 0f ? texture.width / baseRect.width : 1f;
        var heightScale = baseRect.height > 0f ? texture.height / baseRect.height : 1f;
        var dominantScale = Mathf.Max(1f, Mathf.Max(widthScale, heightScale));
        return Sprite.Create(texture,
            new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), basePpu * dominantScale);
    }

    #endregion
}

/// <summary>
/// M.U.L.E. 物品标记组件。
/// </summary>
public sealed class MuleItemMarker : MonoBehaviour
{
    public string itemKey = MuleItemSystem.ItemKey;
    public string displayName = MuleItemSystem.DisplayName;
    public string description = MuleItemSystem.Description;
}

/// <summary>
/// M.U.L.E. 效果控制器：
/// 增益持续 40 分钟，减益持续 25 分钟（同时生效）。
///
/// 增益（负重上限 +10）：
/// Body.maxEncumberance 在 HandlePeriodicChecks 中每 0.5 秒被重算覆盖。
/// 新架构不再做 IL 注入，改由 Core/MedicalFormula 通过 CCLBody.MaxEncumberance 汇总加成，
/// 从而正确减轻 encumbered moodle 和移动惩罚。
///
/// 减益（立即 +10 患病，每秒 -0.1 肌肉健康/肢体，意识清醒度 < 90）：
/// 全部非断肢部位每秒同时扣除 muscleHealth 0.1，模拟药物对全身肌肉的损伤。
/// 效果期间意识清醒度（conscious）被限制在 90 以下。
/// 25 分钟后减益结束，仅剩负重加成持续到 40 分钟。同时意识上限恢复。
/// </summary>
[MedicalEffect("mule")]
public sealed class MuleEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "mule";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    internal const float ActivationDelay = 1f;            // 生效延迟
    internal const float BuffDuration = 2400f;            // 增益持续 40 分钟
    internal const float DebuffDuration = 1500f;           // 减益持续 25 分钟
    internal const float CarryWeightBonus = 10f;          // 负重上限 +10
    internal const float MuscleDrainPerSecond = 0.1f;      // 每秒每个肢体肌肉健康减少
    internal const float SicknessOnUse = 10f;              // 立即增加患病
    internal const float ConsciousLimit = 90f;             // 意识清醒度上限（效果期间）

    private Body? _body;
    private float _buffRemaining;
    private float _debuffRemaining;
    private float _delayTimer;
    private float _drainAccumulator;
    private float _clampTimer;
    private bool _active;
    private static FieldInfo? _consciousField;
    private static bool _consciousFieldWarned;

    /// <summary>
    /// 当前活跃的 M.U.L.E. 控制器实例（静态），供 Harmony 补丁读取。
    /// </summary>
    internal bool IsEncumberanceActive => _active && _delayTimer <= 0f && _buffRemaining > 0f;

    public static MuleEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<MuleEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<MuleEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;

        if (isRefresh)
        {
            StimBuffIndicator.ShowOneTimeEffect(MuleItemSystem.ItemKey, I18n.Tr("mule.ot.0"));
            Plugin.Log.LogInfo("[MULE] Refresh: timer reset, negatives re-trigger.");
        }

        _delayTimer = ActivationDelay;
        _buffRemaining = BuffDuration;
        _debuffRemaining = DebuffDuration;
        _drainAccumulator = 0f;
        _active = true;
        enabled = true;

        // 立即 +10 患病（每次注射都触发）
        if (_body != null)
            _body.sicknessAmount += SicknessOnUse;

        StimBuffIndicator.ShowOneTimeEffect(MuleItemSystem.ItemKey, I18n.Tr("mule.ot.1"), isNegative: true);

        StimBuffIndicator.ShowBuff(
            MuleItemSystem.ItemKey,
            I18n.Tr("mule.buff"),
            TryGetMuleIcon(),
            _delayTimer + _buffRemaining,
            _delayTimer + BuffDuration,
            new Color(0.95f, 0.75f, 0.2f), // 金黄色（负重）
            positiveDescs: I18n.TrAll("mule.pos.0", "mule.pos.1", "mule.pos.2"),
            negativeDescs: I18n.TrAll("mule.neg.0", "mule.neg.1"));
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null || !_active)
        {
            StimBuffIndicator.HideBuff(MuleItemSystem.ItemKey);
            enabled = false;
            return;
        }

        // 延迟期
        if (_delayTimer > 0f)
        {
            _delayTimer -= Time.deltaTime;
            StimBuffIndicator.ShowBuff(
                MuleItemSystem.ItemKey,
                I18n.Tr("mule.buff"),
                TryGetMuleIcon(),
                _delayTimer + _buffRemaining,
                ActivationDelay + BuffDuration,
                new Color(0.95f, 0.75f, 0.2f),
                positiveDescs: I18n.TrAll("mule.pos.0", "mule.pos.1", "mule.pos.2"),
                negativeDescs: I18n.TrAll("mule.neg.0", "mule.neg.1"));
            if (_delayTimer <= 0f)
                Plugin.Log.LogInfo($"[M.U.L.E.] Effect active: +{CarryWeightBonus} encumberance for {BuffDuration}s, muscle drain {MuscleDrainPerSecond}/s per limb for {DebuffDuration}s");
            return;
        }

        // 效果期
        _buffRemaining -= Time.deltaTime;
        _debuffRemaining -= Time.deltaTime;

        // 肌肉健康持续扣除（减益期）
        if (_debuffRemaining > 0f)
        {
            _drainAccumulator += Time.deltaTime;
            while (_drainAccumulator >= 1f)
            {
                _drainAccumulator -= 1f;
                DrainAllLimbsMuscle();
            }
        }

        // 意识清醒度限制在 90 以下（整个效果期间）— 节流到 0.5s
        _clampTimer += Time.deltaTime;
        if (_clampTimer >= 0.5f)
        {
            _clampTimer = 0f;
            ClampConscious();
        }

        StimBuffIndicator.ShowBuff(
            MuleItemSystem.ItemKey,
            I18n.Tr("mule.buff"),
            TryGetMuleIcon(),
            _buffRemaining,
            BuffDuration,
            new Color(0.95f, 0.75f, 0.2f),
            positiveDescs: I18n.TrAll("mule.pos.0", "mule.pos.1", "mule.pos.2"),
            negativeDescs: _debuffRemaining > 0f
                ? I18n.TrAll("mule.neg.0", "mule.neg.1")
                : I18n.TrAll("mule.neg.1"));

        if (_buffRemaining <= 0f)
        {
            _active = false;
            StimBuffIndicator.HideBuff(MuleItemSystem.ItemKey);
            enabled = false;
            Plugin.Log.LogInfo("[M.U.L.E.] Effect ended. Encumberance bonus removed.");
        }
    }

    /// <summary>
    /// 每秒对所有非断肢部位扣除 muscleHealth。
    /// </summary>
    private void DrainAllLimbsMuscle()
    {
        if (_body == null || _body.limbs == null) return;

        foreach (var limb in _body.limbs)
        {
            if (limb == null || limb.dismembered) continue;
            limb.muscleHealth = Mathf.Max(0f, limb.muscleHealth - MuscleDrainPerSecond);
        }
    }

    /// <summary>
    /// 限制意识清醒度（Body.consciousness，0~100）在 90 以下，模拟药物对神经系统的抑制。
    ///
    /// 注意：Body.conscious 是只读属性（consciousness > 30f），不是可写字段；
    /// 旧实现按 "conscious" 反射永远取不到，导致该效果完全失效且被空 catch 吞掉。
    /// </summary>
    private void ClampConscious()
    {
        if (_body == null) return;

        try
        {
            if (_consciousField == null)
            {
                _consciousField = typeof(Body).GetField("consciousness",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                if (_consciousField == null)
                {
                    if (!_consciousFieldWarned)
                    {
                        _consciousFieldWarned = true;
                        Plugin.Log.LogWarning("[MULE] Body.consciousness field not found; consciousness clamp disabled.");
                    }
                    return;
                }
            }

            if (_consciousField.GetValue(_body) is float current && current > ConsciousLimit)
                _consciousField.SetValue(_body, ConsciousLimit);
        }
        catch (Exception ex)
        {
            if (!_consciousFieldWarned)
            {
                _consciousFieldWarned = true;
                Plugin.Log.LogWarning($"[MULE] consciousness clamp failed: {ex.Message}");
            }
        }
    }

    private void OnDisable()
    {
    }

    private void OnDestroy()
    {
    }

    private static Sprite? _iconSprite;
        private static Sprite? TryGetMuleIcon()
    {
        if (_iconSprite != null) return _iconSprite; var method = typeof(MuleItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }
}

/// <summary>
/// 汇总指定 Body 的负重加成值，供 Core/MedicalFormula 通过 CCLBody.MaxEncumberance 表达。
/// 不再是 Harmony 补丁类（不再做 IL 注入）。
/// </summary>
public static class MuleEncumberancePatch
{
    /// <summary>
    /// 返回指定 Body 的负重加成值。通过 GetComponent 查找控制器，避免 static 字段在多人模式中跨玩家覆盖。
    /// </summary>
    public static float GetEncumberanceBonus(Body body)
    {
        if (body == null) return 0f;
        var bonus = 0f;
        var mule = body.GetComponent<MuleEffectController>();
        if (mule != null && mule.IsEncumberanceActive)
            bonus += MuleEffectController.CarryWeightBonus;
        var twoA = body.GetComponent<TwoATwoBTGEffectController>();
        if (twoA != null && twoA.IsCarryWeightActive)
            bonus += TwoATwoBTGEffectController.CarryWeightBonus;
        var obd2 = body.GetComponent<Obdolbos2EffectController>();
        if (obd2 != null && obd2.IsCarryWeightActive)
            bonus += Obdolbos2EffectController.CarryWeightBonus;
        return bonus;
    }
}

/// <summary>
/// 修改 M.U.L.E. 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class MuleHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<MuleItemMarker>();
        if (marker == null) return;

        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
