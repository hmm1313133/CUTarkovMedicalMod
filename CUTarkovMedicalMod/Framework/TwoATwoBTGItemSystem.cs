using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 2A2-(b-TG) 兴奋剂注射器系统。
/// 效果：负重上限 +4u 持续 20min；心情立即 +5。
/// 副作用：每秒 -0.1 水分，持续 15min。
/// </summary>
public static class TwoATwoBTGItemSystem
{
    public const string ItemKey = "2a2btg";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("2a2btg.name");
    public static string Description => I18n.Tr("2a2btg.desc");

    private static Sprite? _cachedIcon;

    public static bool IsTwoATwoBTGRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsTwoATwoBTGRequest(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<TwoATwoBTGItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<TwoATwoBTGItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "2a2btg-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }
    }

    [MedicalUse("2a2btg")]
    private static void TwoATwoBTGUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("2A2-(b-TG) useAction invoked by game native system.");

        TwoATwoBTGEffectController.Attach(body).ActivateOrRefresh();

        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied 2A2-(b-TG): carry weight +4, mood +5, water drain -0.1/s activated.");
    }

    #region Helper Methods

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "2a2btg.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "2a2btg.webp");
                if (!File.Exists(iconPath)) return null;
            }

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "2a2btg-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load 2A2-(b-TG) icon: {ex.Message}");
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
/// 2A2-(b-TG) 物品标记组件。
/// </summary>
public sealed class TwoATwoBTGItemMarker : MonoBehaviour
{
    public string itemKey = TwoATwoBTGItemSystem.ItemKey;
    public string displayName = TwoATwoBTGItemSystem.DisplayName;
    public string description = TwoATwoBTGItemSystem.Description;
}

/// <summary>
/// 2A2-(b-TG) 效果控制器：
/// 增益期（1200s / 20min）：负重上限 +4u
/// 副作用（900s / 15min）：每秒 -0.1 水分（前 15 分钟与增益并存）
/// 立即：心情 +5
/// </summary>
[MedicalEffect("2a2btg")]
public sealed class TwoATwoBTGEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "2a2btg";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    private enum Phase
    {
        Idle,
        Delay,       // 1s 生效延迟
        Buff,        // 1200s 负重增益 + 前 900s 水分消耗
    }

    internal const float ActivationDelay = 1f;
    internal const float BuffDuration = 1200f;              // 20 分钟
    internal const float DrainDuration = 900f;              // 15 分钟水分消耗
    internal const float CarryWeightBonus = 4f;             // 负重上限 +4u
    internal const float MoodBoost = 5f;                    // 心情 +5
    internal const float WaterDrainPerSec = 0.1f;           // 每秒消耗水分

    private Body? _body;
    private Phase _phase = Phase.Idle;
    private float _phaseTimer;
    private float _drainTimer;
    private float _drainAccumulator;
    private bool _drainActive;

    internal bool IsCarryWeightActive => _phase == Phase.Buff;

    public static TwoATwoBTGEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<TwoATwoBTGEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<TwoATwoBTGEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;
        if (isRefresh)
            StimBuffIndicator.ShowOneTimeEffect(TwoATwoBTGItemSystem.ItemKey, I18n.Tr("2a2btg.ot.0"));

        // 心情 +5（可叠加）
        BoostMood();

        _phase = Phase.Delay;
        _phaseTimer = ActivationDelay;
        _drainTimer = 0f;
        _drainAccumulator = 0f;
        _drainActive = false;
        enabled = true;
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null || _phase == Phase.Idle)
        {
            StimBuffIndicator.HideBuff(TwoATwoBTGItemSystem.ItemKey);
            enabled = false;
            return;
        }

        switch (_phase)
        {
            case Phase.Delay:
                UpdateDelay();
                break;
            case Phase.Buff:
                UpdateBuff();
                break;
        }
    }

    private void UpdateDelay()
    {
        _phaseTimer -= Time.deltaTime;

        StimBuffIndicator.ShowBuff(
            TwoATwoBTGItemSystem.ItemKey,
            I18n.Tr("2a2btg.buff"),
            TryGetIcon(),
            _phaseTimer + BuffDuration,
            BuffDuration + ActivationDelay,
            new Color(0.2f, 0.6f, 0.5f), // 青绿色（负重+适应）
            positiveDescs: I18n.TrAll("2a2btg.pos.0"),
            negativeDescs: Array.Empty<string>());

        if (_phaseTimer <= 0f)
        {
            _phase = Phase.Buff;
            _phaseTimer = BuffDuration;
            _drainTimer = DrainDuration;
            _drainAccumulator = 0f;
            _drainActive = true;
            Plugin.Log.LogInfo($"[2A2-(b-TG)] Buff phase: carry weight +{CarryWeightBonus}u for {BuffDuration}s, " 
                + $"water drain {WaterDrainPerSec}/s for {DrainDuration}s");
        }
    }

    private void UpdateBuff()
    {
        var dt = Time.deltaTime;
        _phaseTimer -= dt;

        // 负重上限 +7u 由 Harmony Postfix 在 HandlePeriodicChecks 中处理

        // ===== 前 15 分钟：水分消耗 =====
        if (_drainActive)
        {
            _drainTimer -= dt;
            _drainAccumulator += dt;
            while (_drainAccumulator >= 1f)
            {
                _drainAccumulator -= 1f;
                DrainWater();
            }

            if (_drainTimer <= 0f)
            {
                _drainActive = false;
                Plugin.Log.LogInfo("[2A2-(b-TG)] Water drain ended (15 min elapsed).");
            }
        }

        // 更新 buff 显示（消耗期间橙色，之后绿色）
        var tintColor = _drainActive
            ? new Color(0.9f, 0.4f, 0.1f)   // 橙色（副作用进行中）
            : new Color(0.2f, 0.6f, 0.5f);   // 青绿色（纯增益）

        StimBuffIndicator.ShowBuff(
            TwoATwoBTGItemSystem.ItemKey,
            I18n.Tr("2a2btg.buff"),
            TryGetIcon(),
            _phaseTimer,
            BuffDuration,
            tintColor,
            positiveDescs: I18n.TrAll("2a2btg.pos.0"),
            negativeDescs: _drainActive ? I18n.TrAll("2a2btg.neg.0") : Array.Empty<string>());

        if (_phaseTimer <= 0f)
        {
            _phase = Phase.Idle;
            StimBuffIndicator.HideBuff(TwoATwoBTGItemSystem.ItemKey);
            enabled = false;
            Plugin.Log.LogInfo("[2A2-(b-TG)] Effect ended.");
        }
    }

    /// <summary>
    /// 立即提升心情 +5。
    /// </summary>
    private void BoostMood()
    {
        if (_body == null) return;

        try
        {
            _body.happiness = Mathf.Min(100f, _body.happiness + MoodBoost);
            Plugin.Log.LogInfo($"[2A2-(b-TG)] Mood boosted by +{MoodBoost} (now {_body.happiness:F1}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[2A2-(b-TG)] Mood boost failed: {ex.Message}");
        }

        StimBuffIndicator.ShowOneTimeEffect(TwoATwoBTGItemSystem.ItemKey, I18n.TrFmt("2a2btg.ot.1", MoodBoost));
    }

    /// <summary>
    /// 每秒扣除水分。
    /// </summary>
    private void DrainWater()
    {
        if (_body == null) return;

        try
        {
            _body.thirst = Mathf.Max(0f, _body.thirst - WaterDrainPerSec);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[2A2-(b-TG)] DrainWater failed: {ex.Message}");
        }
    }

    private static Sprite? TryGetIcon()
    {
        var method = typeof(TwoATwoBTGItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return method?.Invoke(null, null) as Sprite;
    }
}

/// <summary>
/// 修改 2A2-(b-TG) 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class TwoATwoBTGHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<TwoATwoBTGItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}

// 负重加成已合并到 MuleItemSystem.MuleEncumberancePatch.GetEncumberanceBonus() 中
