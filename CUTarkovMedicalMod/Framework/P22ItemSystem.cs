using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// P22（22 号化合物）兴奋剂注射器系统。
/// 效果：减少所有肢体受到的肌肉伤害 30%，持续 10 分钟。
/// 副作用：延迟 1 分钟后，耐力上限 -10%，持续 10 分钟。
/// </summary>
public static class P22ItemSystem
{
    public const string ItemKey = "p22";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("p22.name");
    public static string Description => I18n.Tr("p22.desc");

    private static Sprite? _cachedIcon;

    public static bool IsP22Request(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的 P22 物品实例。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsP22Request(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<P22ItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<P22ItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "p22-icon";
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
    /// P22 使用效果 - 由游戏原生 UseItem 系统通过 useAction 委托调用。
    /// </summary>
    [MedicalUse("p22")]
    private static void P22UseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("P22 useAction invoked by game native system.");

        P22EffectController.Attach(body).ActivateOrRefresh();

        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied P22: muscle damage reduction 30% activated.");
    }

    #region Helper Methods

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "p22.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "p22.webp");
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
            _cachedIcon.name = "p22-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load P22 icon: {ex.Message}");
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
/// P22 物品标记组件。
/// </summary>
public sealed class P22ItemMarker : MonoBehaviour
{
    public string itemKey = P22ItemSystem.ItemKey;
    public string displayName = P22ItemSystem.DisplayName;
    public string description = P22ItemSystem.Description;
}

/// <summary>
/// P22 效果控制器：
/// 0-600s：所有肢体肌肉伤害减免 30%（每帧追踪 muscleHealth 下降并恢复 30%）。
/// 60-660s：耐力上限 -10%（通过 StaminaCapBonusManager）。
/// 总持续时间 660s（11 分钟）。
/// </summary>
[MedicalEffect("p22")]
public sealed class P22EffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "p22";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    internal const float DamageReductionDuration = 600f;  // 10 分钟肌肉伤害减免
    internal const float SideEffectDelay = 60f;           // 1 分钟后副作用开始
    internal const float SideEffectDuration = 600f;       // 副作用持续 10 分钟
    internal const float TotalDuration = 660f;            // 总持续 11 分钟
    internal const float MuscleDamageReduction = 0.30f;   // 肌肉伤害减免 30%
    internal const float StaminaCapPenalty = -0.10f;      // 耐力上限 -10%

    private Body? _body;
    private float _elapsed;
    private bool _sideEffectApplied;
    private bool _damageReductionActive;
    private Dictionary<Limb, float>? _lastMuscleHealth;

    public static P22EffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<P22EffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<P22EffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;
        if (isRefresh)
            StimBuffIndicator.ShowOneTimeEffect(P22ItemSystem.ItemKey, I18n.Tr("p22.ot.0"));

        _elapsed = 0f;
        _sideEffectApplied = false;
        _damageReductionActive = true;

        // 初始化肌肉健康追踪
        _lastMuscleHealth = new Dictionary<Limb, float>();
        if (_body?.limbs != null)
        {
            foreach (var limb in _body.limbs)
            {
                if (limb == null || limb.dismembered) continue;
                _lastMuscleHealth[limb] = limb.muscleHealth;
            }
        }

        enabled = true;

        StimBuffIndicator.ShowBuff(
            P22ItemSystem.ItemKey,
            I18n.Tr("p22.buff"),
            TryGetP22Icon(),
            TotalDuration,
            TotalDuration,
            new Color(0.5f, 0.8f, 0.3f),
            positiveDescs: I18n.TrAll("p22.pos.0"),
            negativeDescs: null);

        Plugin.Log.LogInfo($"[P22] Activated: muscle damage reduction {MuscleDamageReduction*100}% for {DamageReductionDuration}s, "
            + $"stamina cap penalty at {SideEffectDelay}s for {SideEffectDuration}s.");
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null)
        {
            StimBuffIndicator.HideBuff(P22ItemSystem.ItemKey);
            Cleanup();
            enabled = false;
            return;
        }

        _elapsed += Time.deltaTime;

        // === 肌肉伤害减免（0-DamageReductionDuration）===
        if (_damageReductionActive && _elapsed < DamageReductionDuration)
        {
            ApplyMuscleDamageReduction();
        }
        else if (_damageReductionActive && _elapsed >= DamageReductionDuration)
        {
            _damageReductionActive = false;
            _lastMuscleHealth = null;
            Plugin.Log.LogInfo("[P22] Muscle damage reduction ended.");
        }

        // === 延迟副作用：耐力上限 -10%（SideEffectDelay 后开始）===
        if (!_sideEffectApplied && _elapsed >= SideEffectDelay)
        {
            _sideEffectApplied = true;
            StaminaCapBonusManager.AddBonus(_body, StaminaCapPenalty, SideEffectDuration, P22ItemSystem.ItemKey);
            StimBuffIndicator.ShowOneTimeEffect(P22ItemSystem.ItemKey, I18n.Tr("p22.ot.1"), isNegative: true);
            Plugin.Log.LogInfo($"[P22] Side effect: stamina cap {StaminaCapPenalty*100}% for {SideEffectDuration}s.");
        }

        // === 更新 buff 显示 ===
        float remaining = Mathf.Max(0f, TotalDuration - _elapsed);
        bool hasSideEffect = _sideEffectApplied && _elapsed < SideEffectDelay + SideEffectDuration;

        StimBuffIndicator.ShowBuff(
            P22ItemSystem.ItemKey,
            I18n.Tr("p22.buff"),
            TryGetP22Icon(),
            remaining,
            TotalDuration,
            new Color(0.5f, 0.8f, 0.3f),
            positiveDescs: _damageReductionActive ? I18n.TrAll("p22.pos.0") : null,
            negativeDescs: hasSideEffect ? I18n.TrAll("p22.neg.0") : null);

        // === 结束 ===
        if (_elapsed >= TotalDuration)
        {
            Cleanup();
            enabled = false;
            Plugin.Log.LogInfo("[P22] All effects ended.");
        }
    }

    /// <summary>
    /// 每帧追踪 muscleHealth 下降，恢复 30% 的减少量。
    /// 只追踪下降（伤害），不干预上升（治疗）。
    /// </summary>
    private void ApplyMuscleDamageReduction()
    {
        if (_body == null || _body.limbs == null || _lastMuscleHealth == null) return;

        try
        {
            foreach (var limb in _body.limbs)
            {
                if (limb == null || limb.dismembered) continue;

                if (!_lastMuscleHealth.TryGetValue(limb, out float lastHealth))
                {
                    _lastMuscleHealth[limb] = limb.muscleHealth;
                    continue;
                }

                float currentHealth = limb.muscleHealth;
                if (currentHealth < lastHealth)
                {
                    // 受到伤害，恢复 30% 的减少量
                    float damage = lastHealth - currentHealth;
                    float restored = damage * MuscleDamageReduction;
                    limb.muscleHealth = currentHealth + restored;
                    _lastMuscleHealth[limb] = limb.muscleHealth;
                }
                else if (currentHealth > lastHealth)
                {
                    // 治疗/恢复，仅更新追踪值
                    _lastMuscleHealth[limb] = currentHealth;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[P22] ApplyMuscleDamageReduction failed: {ex.Message}");
        }
    }

    private void Cleanup()
    {
        if (_body != null && _sideEffectApplied)
        {
            StaminaCapBonusManager.ClearBonus(_body, P22ItemSystem.ItemKey);
        }
        _damageReductionActive = false;
        _lastMuscleHealth = null;
        _sideEffectApplied = false;
        StimBuffIndicator.HideBuff(P22ItemSystem.ItemKey);
    }

    private void OnDisable()
    {
        Cleanup();
    }

    private static Sprite? _iconSprite;
    private static Sprite? TryGetP22Icon()
    {
        if (_iconSprite != null) return _iconSprite;
        var method = typeof(P22ItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }
}

/// <summary>
/// 修改 P22 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class P22HoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<P22ItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
