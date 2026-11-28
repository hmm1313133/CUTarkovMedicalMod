using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using CUCoreLib.Data;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 金星药膏系统。
/// 越南金星药膏，由樟脑、薄荷醇、薄荷、白千层等植物提炼而成。
/// 液体药膏，容器 10ml，每次使用 2ml（5 次）。
/// 效果：使用部位消毒 30 秒。
/// 副作用：表皮 -5；心情 -5；5 秒后止痛 15 秒（疼痛降至 10%）；意识清醒度锁定 ≤65 持续 10 秒。
/// 模板：基于原版 reliefcream（LiquidItemInfo + ApplyToLimb）。
/// </summary>
public static class GoldenStarItemSystem
{
    public const string ItemKey = "goldenstar";
    public const string BaseGameItemId = "bruisekit";
    public const string LiquidId = "goldenstar_liquid";

    public static string DisplayName => I18n.Tr("goldenstar.name");
    public static string Description => I18n.Tr("goldenstar.desc");

    private const float TotalMl = 10f;       // 容器容量
    private const float MlPerUse = 2f;       // 每次使用量

    // 效果常量
    private const float DisinfectDuration = 30f;   // 消毒 30 秒

    // 副作用常量
    private const float SkinDamage = 5f;           // 表皮 -5
    private const float PainReliefDelay = 5f;      // 5 秒后开始止痛
    private const float PainReliefDuration = 15f;  // 止痛持续 15 秒
    private const float PainReliefTarget = 0.1f;   // 疼痛降至原来 10%
    private const float PainReliefLerpRate = 0.15f;// Lerp 速率
    private const float ConcLockDelay = 5f;        // 5 秒后开始锁定
    private const float ConcLockDuration = 10f;    // 锁定持续 10 秒
    private const float ConcLockMax = 65f;         // 意识清醒度上限

    // 纯白色
    internal static readonly Color WhiteColor = new Color(1f, 1f, 1f, 1f);

    private static Sprite? _cachedIcon;

    public static bool IsGoldenStarRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsGoldenStarRequest(request)) return;

        InjectMoodleIcon();

        item.id = ItemKey;
        item.SetCondition(1f);

        // 填充 WaterContainerItem
        var wat = item.GetComponent<WaterContainerItem>();
        if (wat != null)
        {
            wat.stack = new List<LiquidStack> { new LiquidStack(LiquidId, TotalMl) };
            wat.UpdateCondition();
        }
        else
        {
            wat = item.gameObject.AddComponent<WaterContainerItem>();
            wat.stack = new List<LiquidStack> { new LiquidStack(LiquidId, TotalMl) };
        }

        var marker = item.gameObject.GetComponent<GoldenStarItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<GoldenStarItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite, 2f);
                if (adjusted != null)
                {
                    adjusted.name = "goldenstar-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }

        // 禁止在物品栏使用（仅可对肢体使用）- CUCoreLib 从 bruisekit 模板克隆时继承 usable=true，需覆盖
        if (item.Stats != null)
        {
            item.Stats.usable = false;
            item.Stats.usableOnLimb = true;
            item.Stats.usableWithLMB = false;
        }

        Plugin.Log.LogInfo($"[GoldenStar] Configured spawned item '{ItemKey}' (condition={item.condition}).");
    }

    /// <summary>
    /// 肢体使用 — 调用 WaterContainerItem.ApplyToLimb，消耗液体并触发 onHealthUse。
    /// </summary>
    [MedicalUse("goldenstar", onLimb: true)]
    private static void GoldenStarUseLimbAction(Limb limb, Item item)
    {
        try
        {
            var wat = item.GetComponent<WaterContainerItem>();
            if (wat == null)
            {
                Plugin.Log.LogWarning("[GoldenStar] WaterContainerItem not found on item!");
                return;
            }

            // ApplyToLimb 消耗 2ml 液体并调用 onHealthUse(2ml, limb)
            wat.ApplyToLimb(limb, MlPerUse);
            PlayUseSound(item, "vg");
            Plugin.Log.LogInfo($"[GoldenStar] Applied {MlPerUse}ml to limb {limb.name}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GoldenStar] Failed to apply: {ex.Message}");
        }
    }

    private static AudioClip? _cachedUseSound;
    private static string? _cachedUseSoundName;

    private static void PlayUseSound(Item item, string soundName)
    {
        try
        {
            if (_cachedUseSound == null || _cachedUseSoundName != soundName)
            {
                var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
                var soundPath = Path.Combine(assemblyDir, "Framework", "Assets", $"{soundName}.wav");
                if (File.Exists(soundPath))
                {
                    _cachedUseSound = MedAudioCache.Get(soundPath);
                    if (_cachedUseSound != null)
                        _cachedUseSoundName = soundName;
                }
            }
            if (_cachedUseSound != null)
                Sound.Play(_cachedUseSound, item.transform.position, true);
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    #region Liquid Registration

    /// <summary>
    /// 构建 Golden Star 自定义液体信息（由 [MedicalLiquid] 注册器一次性注册）。
    /// </summary>
    [MedicalLiquid("goldenstar_liquid")]
    public static CUCoreLib.Data.CustomLiquidInfo BuildLiquidInfo()
    {
        var info = new CustomLiquidInfo
        {
            name = "Golden Star",
            color = WhiteColor,
            valuePerLiter = 80f,
            injectable = false,
            injectionSickness = 0f,
            healthUsable = true,
        };

        info.onHealthUse = delegate(float ml, Limb limb)
            {
                if (limb == null) return;

                // === 立即效果 ===
                // 1) 消毒 30 秒
                limb.SetDisinfect(DisinfectDuration);

                // 2) 表皮健康度 -5
                limb.skinHealth = Mathf.Max(0f, limb.skinHealth - SkinDamage);

                // 3) 心情 -5
                if (limb.body != null)
                    limb.body.happiness = Mathf.Max(-100f, limb.body.happiness - 5f);

                // === 延迟副作用（通过效果控制器处理）===
                GoldenStarEffectController.Attach(limb).Activate();
            };

        return info;
    }

    #endregion

    #region Icon

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "goldenstar.png");
            bool found = File.Exists(iconPath);

            if (!found)
            {
                iconPath = Path.Combine(assetDir, "goldenstar.webp");
                found = File.Exists(iconPath);
                if (!found) return null;
            }

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "goldenstar-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Golden Star icon: {ex.Message}");
            return null;
        }
    }

    private static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite? baseSprite, float sizeMultiplier = 1f)
    {
        if (texture == null) return null;
        if (baseSprite == null)
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f / sizeMultiplier);

        var baseRect = baseSprite.rect;
        var basePpu = baseSprite.pixelsPerUnit > 0f ? baseSprite.pixelsPerUnit : 32f;
        var widthScale = baseRect.width > 0f ? texture.width / baseRect.width : 1f;
        var heightScale = baseRect.height > 0f ? texture.height / baseRect.height : 1f;
        var dominantScale = Mathf.Max(1f, Mathf.Max(widthScale, heightScale));
        return Sprite.Create(texture,
            new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), basePpu * dominantScale / sizeMultiplier);
    }

    public static Sprite? TryGetGoldenStarIcon() => TryLoadIcon();

    public static void InjectMoodleIcon()
    {
        var icon = TryGetGoldenStarIcon();
        if (icon == null) return;

        try
        {
            var manager = MoodleManager.main;
            if (manager == null) return;

            var iconsField = typeof(MoodleManager).GetField("icons",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (iconsField == null) return;

            var icons = iconsField.GetValue(manager) as Dictionary<string, Sprite>;
            if (icons == null) return;

            if (!icons.ContainsKey(ItemKey))
                icons[ItemKey] = icon;
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }

    #endregion
}

/// <summary>
/// 金星药膏物品标记组件。
/// </summary>
public sealed class GoldenStarItemMarker : MonoBehaviour
{
    public string itemKey = GoldenStarItemSystem.ItemKey;
    public string displayName = GoldenStarItemSystem.DisplayName;
    public string description = GoldenStarItemSystem.Description;
}

/// <summary>
/// 金星药膏效果控制器。
/// 延迟 5 秒后：止痛 15 秒（疼痛降至 10%）+ 意识清醒度锁定 ≤65 持续 10 秒。
/// 疼痛和意识都由游戏每帧更新，需要每帧覆盖。
/// </summary>
[MedicalEffect("goldenstar")]
public sealed class GoldenStarEffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "goldenstar";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    public void ActivateOrRefresh() => Activate();
    private Limb? _limb;
    private Body? _body;
    private float _painReliefTimer;
    private float _concLockTimer;
    private float _painReliefRemaining;
    private float _concLockRemaining;
    private bool _painReliefActive;
    private bool _concLockActive;

    public static GoldenStarEffectController Attach(Limb limb)
    {
        var controller = limb.gameObject.GetComponent<GoldenStarEffectController>();
        if (controller == null)
            controller = limb.gameObject.AddComponent<GoldenStarEffectController>();
        controller._limb = limb;
        controller._body = limb.body;
        return controller;
    }

    public void Activate()
    {
        _painReliefTimer = 5f;   // 5 秒后开始止痛
        _concLockTimer = 5f;     // 5 秒后开始锁定意识
        _painReliefRemaining = 15f;
        _concLockRemaining = 10f;
        _painReliefActive = false;
        _concLockActive = false;
        enabled = true;

        Plugin.Log.LogInfo("[GoldenStar] Effect controller activated: pain relief in 5s, consciousness lock in 5s.");
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_limb == null || _body == null)
        {
            enabled = false;
            return;
        }

        bool anyActive = false;

        // 止痛延迟计时
        if (!_painReliefActive)
        {
            _painReliefTimer -= Time.deltaTime;
            if (_painReliefTimer <= 0f)
            {
                _painReliefActive = true;
                Plugin.Log.LogInfo("[GoldenStar] Pain relief started (15s).");
            }
        }

        // 止痛效果：每帧将 pain 向 pain*0.1 做 Lerp(15%)
        if (_painReliefActive)
        {
            _painReliefRemaining -= Time.deltaTime;
            if (_painReliefRemaining > 0f && _limb != null)
            {
                _limb.pain = Mathf.Lerp(_limb.pain, _limb.pain * 0.1f, 0.15f);
                anyActive = true;
            }
            else
            {
                _painReliefActive = false;
                Plugin.Log.LogInfo("[GoldenStar] Pain relief ended.");
            }
        }
        else
        {
            anyActive = true; // 还在延迟期
        }

        // 意识锁定延迟计时
        if (!_concLockActive)
        {
            _concLockTimer -= Time.deltaTime;
            if (_concLockTimer <= 0f)
            {
                _concLockActive = true;
                Plugin.Log.LogInfo("[GoldenStar] Consciousness lock started (10s, max 65).");
            }
        }

        // 意识锁定：每帧 clamp consciousness ≤ 65
        if (_concLockActive)
        {
            _concLockRemaining -= Time.deltaTime;
            if (_concLockRemaining > 0f && _body != null)
            {
                if (_body.consciousness > 65f)
                    _body.consciousness = 65f;
                anyActive = true;
            }
            else
            {
                _concLockActive = false;
                Plugin.Log.LogInfo("[GoldenStar] Consciousness lock ended.");
            }
        }
        else
        {
            anyActive = true; // 还在延迟期
        }

        if (!anyActive)
        {
            enabled = false;
            Plugin.Log.LogInfo("[GoldenStar] All effects ended.");
        }
    }
}

/// <summary>
/// 修改金星药膏物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class GoldenStarHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<GoldenStarItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
