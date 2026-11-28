using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Zagustin 止血剂（紫针）系统。
/// 效果：立即止住所有出血，180秒内防止新出血。副作用：+50血液粘稠度，每秒-0.3水分持续2分钟。
/// </summary>
public static class ZagustinItemSystem
{
    public const string ItemKey = "zagustin";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("zagustin.name");
    public static string Description => I18n.Tr("zagustin.desc");

    private static Sprite? _cachedIcon;

    public static bool IsZagustinRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的 Zagustin 物品实例。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsZagustinRequest(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<ZagustinItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<ZagustinItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "zagustin-icon";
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
    /// Zagustin 使用效果 — 由游戏原生 UseItem 系统通过 useAction 委托调用。
    /// </summary>
    [MedicalUse("zagustin")]
    private static void ZagustinUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("Zagustin useAction invoked by game native system.");

        // 激活 180 秒止血效果
        ZagustinEffectController.Attach(body).ActivateOrRefresh();

        // 立即止住所有出血
        StopAllBleeding(body);

        // 消耗物品
        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied Zagustin hemostatic effect for 180 seconds.");
    }

    /// <summary>
    /// 立即止住所有出血（外部出血 + 内出血 + 血胸）。
    /// </summary>
    private static void StopAllBleeding(Body body)
    {
        // 外部出血：清除所有肢体的 bleedAmount
        var limbs = body.limbs;
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                limb.bleedAmount = 0f;
                limb.blockedBleeding = true;
            }
        }

        // 内出血
        body.internalBleeding = 0f;

        // 血胸（胸腔积血）
        body.hemothorax = 0f;
    }

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "zagustin.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "zagustin.webp");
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
            _cachedIcon.name = "zagustin-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Zagustin icon: {ex.Message}");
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
/// Zagustin 物品标记组件。
/// </summary>
public sealed class ZagustinItemMarker : MonoBehaviour
{
    public string itemKey = ZagustinItemSystem.ItemKey;
    public string displayName = ZagustinItemSystem.DisplayName;
    public string description = ZagustinItemSystem.Description;
}

/// <summary>
/// Zagustin 效果控制器：
/// - 600秒（10分钟）内所有肢体 blockedBleeding = true（防止新出血）
/// - 效果开始时血液粘稠度 +50（一次性）
/// - 前120秒持续扣除水分（每秒 -0.3）
/// </summary>
[MedicalEffect("zagustin")]
public sealed class ZagustinEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "zagustin";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    private const float DurationSeconds = 600f;
    private const float SideEffectDurationSeconds = 120f; // 副作用持续 2 分钟
    private const float ThirstDrainPerSecond = 0.3f;
    private const float BloodViscosityIncrease = 50f;
    private const float TickInterval = 1f;

    private Body? _body;
    private float _remaining;
    private float _accumulator;
    private float _sideEffectRemaining;

    public static ZagustinEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<ZagustinEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<ZagustinEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;

        if (isRefresh)
        {
            StimBuffIndicator.ShowOneTimeEffect(ZagustinItemSystem.ItemKey, I18n.Tr("zagustin.ot.0"));
            Plugin.Log.LogInfo("[Zagustin] Refresh: timer reset, negatives re-trigger.");
        }

        _remaining = DurationSeconds;
        _sideEffectRemaining = SideEffectDurationSeconds;
        _accumulator = 0f;
        enabled = true;

        // 一次性增加血液粘稠度（每次注射都触发）
        _body!.bloodViscosity += BloodViscosityIncrease;
        Plugin.Log.LogInfo($"Zagustin: bloodViscosity +{BloodViscosityIncrease} (now {_body.bloodViscosity}).");

        // 显示 buff 图标
        StimBuffIndicator.ShowOneTimeEffect(ZagustinItemSystem.ItemKey, I18n.Tr("zagustin.ot.1"));
        StimBuffIndicator.ShowOneTimeEffect(ZagustinItemSystem.ItemKey, I18n.Tr("zagustin.ot.2"));
        StimBuffIndicator.ShowBuff(
            ZagustinItemSystem.ItemKey,
            I18n.Tr("zagustin.buff"),
            TryGetZagustinIcon(),
            _remaining,
            DurationSeconds,
            new Color(0.7f, 0.3f, 0.9f), // 紫色（止血）
            positiveDescs: I18n.TrAll("zagustin.pos.0"),
            negativeDescs: I18n.TrAll("zagustin.neg.0"));
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null || _remaining <= 0f)
        {
            StimBuffIndicator.HideBuff(ZagustinItemSystem.ItemKey);
            enabled = false;
            return;
        }

        // 持续保持止血状态
        var limbs = _body.limbs;
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                limb.blockedBleeding = true;
            }
        }

        _accumulator += Time.deltaTime;
        while (_accumulator >= TickInterval && _remaining > 0f)
        {
            _accumulator -= TickInterval;
            _remaining -= TickInterval;
            _sideEffectRemaining -= TickInterval;
            TickEffect();
        }

        // 更新 buff 图标剩余时间
        StimBuffIndicator.ShowBuff(
            ZagustinItemSystem.ItemKey,
            I18n.Tr("zagustin.buff"),
            TryGetZagustinIcon(),
            _remaining,
            DurationSeconds,
            new Color(0.7f, 0.3f, 0.9f),
            positiveDescs: I18n.TrAll("zagustin.pos.0"),
            negativeDescs: I18n.TrAll("zagustin.neg.0"));

        if (_remaining <= 0f)
        {
            StimBuffIndicator.HideBuff(ZagustinItemSystem.ItemKey);
            enabled = false;
        }
    }

    private static Sprite? _iconSprite;
        private static Sprite? TryGetZagustinIcon()
    {
        if (_iconSprite != null) return _iconSprite; var method = typeof(ZagustinItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }

    private void TickEffect()
    {
        // 副作用：前 120 秒每秒扣除水分
        // 直接修改字段，不使用 Drink()，避免 KrokMP 拦截方法调用导致本地修改被覆盖
        if (_sideEffectRemaining > 0f)
        {
            _body!.thirst = Mathf.Max(0f, _body.thirst - ThirstDrainPerSecond);
        }
    }

    /// <summary>
    /// 效果结束时解除止血封锁，恢复正常出血机制。
    /// </summary>
    private void OnDisable()
    {
        if (_body == null) return;

        var limbs = _body.limbs;
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                limb.blockedBleeding = false;
            }
        }
        Plugin.Log.LogInfo("[Zagustin] Effect ended, blockedBleeding released.");
    }
}

/// <summary>
/// 修改 Zagustin 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class ZagustinHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<ZagustinItemMarker>();
        if (marker == null) return;

        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
