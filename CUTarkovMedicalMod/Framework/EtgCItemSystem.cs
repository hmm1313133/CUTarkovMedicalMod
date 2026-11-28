using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// ETG-c 再生兴奋剂系统。
/// 核心机制：由 Core/MedicalRegistrar 通过 CUCoreLib 官方注册表注册；
/// [MedicalUse] 标记的 EtgUseAction 由注册器绑定 useAction 委托。
/// </summary>
public static class EtgCItemSystem
{
    public const string EtgItemKey = "etg_c";
    public const string EtgBaseGameItemId = "syringe";

    public static string EtgDisplayName => I18n.Tr("etg_c.name");
    public static string EtgDescription => I18n.Tr("etg_c.desc");

    private static Sprite? _cachedIcon;

    public static bool IsEtgRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(EtgItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的 ETG-c 物品实例。
    /// 关键：修改 item.id 为 "etg_c"，使 Item.Stats 自动从 GlobalItems 查询到我们注册的 ItemInfo。
    /// 必须在 AutoPickUpItem 之后调用。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsEtgRequest(request)) return;

        // 修改 id — Item.Stats 属性会自动从 GlobalItems["etg_c"] 查询
        item.id = EtgItemKey;

        // 满耐久
        item.SetCondition(1f);

        // 标记组件
        var marker = item.gameObject.GetComponent<EtgStimItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<EtgStimItemMarker>();
        marker.itemKey = EtgItemKey;
        marker.displayName = EtgDisplayName;
        marker.description = EtgDescription;

        // 自定义图标
        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "etg-c-icon";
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
    /// ETG-c 使用效果 — 由游戏原生 UseItem 系统通过 useAction 委托调用。
    /// 签名必须匹配 ItemInfo.Use 委托: void(Body body, Item item)
    /// </summary>
    [MedicalUse("etg_c")]
    private static void EtgUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("ETG-c useAction invoked by game native system.");

        // 激活 60 秒再生效果
        EtgStimEffectController.Attach(body).ActivateOrRefresh();

        // 消耗物品
        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied ETG-c stim effect for 60 seconds.");
    }

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "etg.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "etg.webp");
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
            _cachedIcon.name = "etg-c-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load ETG icon: {ex.Message}");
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
}

/// <summary>
/// ETG-c 物品标记组件。
/// </summary>
public sealed class EtgStimItemMarker : MonoBehaviour
{
    public string itemKey = EtgCItemSystem.EtgItemKey;
    public string displayName = EtgCItemSystem.EtgDisplayName;
    public string description = EtgCItemSystem.EtgDescription;
}

/// <summary>
/// ETG-c 效果控制器：每秒每部位恢复 2 点肌肉健康度，血容量向 5.00L 移动 50ml，持续 60 秒。
/// 60 秒后进入 20 秒负面效果：每秒 -1 饱食度与水份，胸口 +15 疼痛，力量经验 -200 永久。
/// </summary>
[MedicalEffect("etg_c")]
public sealed class EtgStimEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "etg_c";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    private const float HealPerSecondPerLimb = 1f;
    private const float DurationSeconds = 60f;
    private const float TargetBloodVolume = 100f;           // 100 = 5升满血（游戏单位：-100=0升, 100=5升）
    private const float BloodAdjustPerSecond = 0.8f;         // 20ml/s（0.8单位/s = 0.02升/s）
    private const float MaxLimbHealth = 100f;

    private const float DebuffDurationSeconds = 20f;
    private const float DebuffHungerDrain = 1f;
    private const float DebuffThirstDrain = 1f;
    private const float DebuffChestPain = 40f;
    private const float StrengthExpPenalty = 200f;         // 副作用：STR 经验值永久 -200

    private Body? _body;
    private float _remaining;
    private float _accumulator;
    private bool _isDebuffPhase;
    private float _debuffRemaining;

    public static EtgStimEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<EtgStimEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<EtgStimEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;

        if (isRefresh)
        {
            StimBuffIndicator.ShowOneTimeEffect(EtgCItemSystem.EtgItemKey, I18n.Tr("etg_c.ot.0"));
            Plugin.Log.LogInfo("[eTG-c] Refresh: timer reset, negatives re-trigger.");
        }

        _remaining = DurationSeconds;
        _accumulator = 0f;
        _isDebuffPhase = false;
        enabled = true;

        // 显示 buff 图标
        StimBuffIndicator.ShowBuff(
            EtgCItemSystem.EtgItemKey,
            I18n.Tr("etg_c.buff"),
            TryGetEtgIcon(),
            _remaining,
            DurationSeconds,
            new Color(0.4f, 1f, 0.6f), // 绿色（再生）
            positiveDescs: I18n.TrAll("etg_c.pos.0", "etg_c.pos.1"));
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null)
        {
            StimBuffIndicator.HideBuff(EtgCItemSystem.EtgItemKey);
            enabled = false;
            return;
        }

        if (!_isDebuffPhase)
        {
            // === 正面 buff 阶段 ===
            if (_remaining <= 0f)
            {
                StimBuffIndicator.HideBuff(EtgCItemSystem.EtgItemKey);
                StartDebuffPhase();
                return;
            }

            _accumulator += Time.deltaTime;
            while (_accumulator >= 1f && _remaining > 0f)
            {
                _accumulator -= 1f;
                _remaining -= 1f;
                TickEffect();
            }

            StimBuffIndicator.ShowBuff(
                EtgCItemSystem.EtgItemKey,
                I18n.Tr("etg_c.buff"),
                TryGetEtgIcon(),
                _remaining,
                DurationSeconds,
                new Color(0.4f, 1f, 0.6f),
                positiveDescs: I18n.TrAll("etg_c.pos.0", "etg_c.pos.1"));

            if (_remaining <= 0f)
            {
                StimBuffIndicator.HideBuff(EtgCItemSystem.EtgItemKey);
                StartDebuffPhase();
            }
        }
        else
        {
            // === 负面 debuff 阶段 ===
            // 显示负面效果
            StimBuffIndicator.ShowBuff(
                EtgCItemSystem.EtgItemKey,
                I18n.Tr("etg_c.buff_side"),
                TryGetEtgIcon(),
                _debuffRemaining,
                DebuffDurationSeconds,
                new Color(1f, 0.3f, 0.3f), // 红色（副作用警告）
                positiveDescs: Array.Empty<string>(),
                negativeDescs: I18n.TrAll("etg_c.neg.0"));

            if (_debuffRemaining <= 0f)
            {
                StimBuffIndicator.HideBuff(EtgCItemSystem.EtgItemKey);
                enabled = false;
                return;
            }

            _accumulator += Time.deltaTime;
            while (_accumulator >= 1f && _debuffRemaining > 0f)
            {
                _accumulator -= 1f;
                _debuffRemaining -= 1f;
                DebuffTick();
            }

            if (_debuffRemaining <= 0f)
            {
                StimBuffIndicator.HideBuff(EtgCItemSystem.EtgItemKey);
                enabled = false;
            }
        }
    }

    private void StartDebuffPhase()
    {
        _isDebuffPhase = true;
        _debuffRemaining = DebuffDurationSeconds;
        _accumulator = 0f;
        ApplyChestPain();
        SkillEffectHelper.ReduceExpDirect(_body, SkillEffectHelper.StatSTR, StrengthExpPenalty);
        StimBuffIndicator.ShowOneTimeEffect(EtgCItemSystem.EtgItemKey, I18n.TrFmt("etg_c.ot.2", StrengthExpPenalty), isNegative: true);
        Plugin.Log.LogInfo($"ETG-c debuff phase started: -1 hunger/thirst per second, +40 chest pain for 20s, STR exp -{StrengthExpPenalty} permanent.");
    }

    private void ApplyChestPain()
    {
        var chestLimb = FindChestLimb();
        if (chestLimb != null)
        {
            chestLimb.pain += DebuffChestPain;
            StimBuffIndicator.ShowOneTimeEffect(EtgCItemSystem.EtgItemKey, I18n.TrFmt("etg_c.ot.1", DebuffChestPain), isNegative: true);
            Plugin.Log.LogInfo($"ETG-c debuff: applied +{DebuffChestPain} pain to chest.");
        }
    }

    private Limb? FindChestLimb()
    {
        var limbs = _body!.limbs;
        if (limbs == null) return null;

        foreach (var limb in limbs)
        {
            if (limb == null || limb.dismembered) continue;
            if (limb.isVital && !limb.isHead)
                return limb;
        }
        return null;
    }

    private void DebuffTick()
    {
        // 直接修改字段，不使用 Eat()/Drink()，避免 KrokMP 拦截方法调用导致本地修改被覆盖
        _body!.hunger = Mathf.Max(0f, _body.hunger - DebuffHungerDrain);
        _body.thirst = Mathf.Max(0f, _body.thirst - DebuffThirstDrain);
    }

    private static Sprite? _iconSprite;
        private static Sprite? TryGetEtgIcon()
    {
        // 通过反射调用 EtgCItemSystem 的私有 TryLoadIcon
        var method = typeof(EtgCItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }

    private void TickEffect()
    {
        var limbs = _body!.limbs;
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                HealLimb(limb, HealPerSecondPerLimb);
            }
        }
        AdjustBloodVolume();
    }

    private void AdjustBloodVolume()
    {
        var currentBlood = _body!.bloodVolume;
        if (currentBlood >= TargetBloodVolume)
            return;

        var newBlood = Mathf.Min(currentBlood + BloodAdjustPerSecond, TargetBloodVolume);
        _body.bloodVolume = newBlood;
    }

    private static void HealLimb(Limb limb, float amount)
    {
        if (amount <= 0f) return;

        // 仅恢复肌肉耐久度
        var muscleMissing = Mathf.Max(0f, MaxLimbHealth - limb.muscleHealth);
        limb.muscleHealth += Mathf.Min(amount, muscleMissing);
    }
}

/// <summary>
/// 修改物品悬浮提示为 ETG-c 自定义文本。
/// PlayerCamera.ItemHoverDescription 是静态方法，返回 ValueTuple&lt;string, string&gt;。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class EtgStimHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<EtgStimItemMarker>();
        if (marker == null) return;

        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
