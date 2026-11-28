using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// SJ9 定制体温抑制剂注射器系统。
/// 效果：体温锁定在31°C持续20min。
/// 副作用：立即+15患病、韧性经验永久-200；延迟10min后胸口持续疼痛15、胸口肌肉每秒-0.2持续10min。
/// 用于夜间行动，降低热成像可见度。
/// </summary>
public static class Sj9ItemSystem
{
    public const string ItemKey = "sj9";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("sj9.name");
    public static string Description => I18n.Tr("sj9.desc");

    private static Sprite? _cachedIcon;

    public static bool IsSj9Request(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsSj9Request(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<Sj9ItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<Sj9ItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "sj9-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }
    }

    [MedicalUse("sj9")]
    private static void Sj9UseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("SJ9 useAction invoked.");

        Sj9EffectController.Attach(body).Activate();

        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("SJ9 injected — temperature lock + stealth mode active (20min).");
    }

    #region Helper Methods

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "sj9.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "sj9.webp");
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
            _cachedIcon.name = "sj9-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load SJ9 icon: {ex.Message}");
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
/// SJ9 物品标记组件。
/// </summary>
public sealed class Sj9ItemMarker : MonoBehaviour
{
    public string itemKey = Sj9ItemSystem.ItemKey;
    public string displayName = Sj9ItemSystem.DisplayName;
    public string description = Sj9ItemSystem.Description;
}

/// <summary>
/// SJ9 效果控制器：
/// 体温锁定 31°C 持续 20min（1200s）。
/// 延迟 10min 后：胸口持续疼痛 15、胸口肌肉每秒 -0.2 持续 10min。
/// </summary>
[MedicalEffect("sj9")]
public sealed class Sj9EffectController : MonoBehaviour, IMedicalEffectController
{
    public string EffectId => "sj9";
    public Newtonsoft.Json.Linq.JObject CaptureState() => CUTarkovMedicalMod.Core.MedicalStateSerializer.Capture(this);
    public void RestoreState(Newtonsoft.Json.Linq.JObject state) => CUTarkovMedicalMod.Core.MedicalStateSerializer.Restore(this, state);
    public void ActivateOrRefresh() => Activate();
    internal const float TotalDuration = 1200f;              // 20 分钟
    internal const float SideEffectDelay = 600f;             // 10 分钟延迟
    internal const float SideEffectDuration = 600f;          // 10 分钟
    internal const float TargetTemperature = 31f;
    internal const float SicknessOnUse = 15f;                // 立即患病+15
    internal const int ResExpPenalty = 200;                   // 韧性经验值永久-200
    internal const float ChestPainOnDelay = 15f;             // 胸口疼痛+15
    internal const float ChestMuscleDrainPerSec = 0.2f;      // 胸口肌肉每秒-0.2

    private Body? _body;
    private float _timer;
    private float _sideEffectTimer;
    private float _tickAccumulator;
    private bool _sideEffectStarted;
    private Limb? _chestLimb;

    public static Sj9EffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<Sj9EffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<Sj9EffectController>();
        controller._body = body;
        return controller;
    }

    public void Activate()
    {
        bool isRefresh = enabled;

        if (isRefresh)
        {
            StimBuffIndicator.ShowOneTimeEffect(Sj9ItemSystem.ItemKey, I18n.Tr("sj9.ot.0"));
            Plugin.Log.LogInfo("[SJ9] Refresh: timer reset, negatives re-trigger.");
        }

        // 立即副作用（每次注射都触发）
        _body!.sicknessAmount += SicknessOnUse;
        SkillEffectHelper.ReduceExpDirect(_body, SkillEffectHelper.StatRES, ResExpPenalty);
        StimBuffIndicator.ShowOneTimeEffect(Sj9ItemSystem.ItemKey, I18n.Tr("sj9.ot.1"), isNegative: true);
        StimBuffIndicator.ShowOneTimeEffect(Sj9ItemSystem.ItemKey, I18n.Tr("sj9.ot.2"), isNegative: true);
        Plugin.Log.LogInfo($"[SJ9] Immediate: sickness +{SicknessOnUse} (now {_body.sicknessAmount}), RES exp -{ResExpPenalty} permanent.");

        _timer = TotalDuration;
        _sideEffectTimer = SideEffectDelay;
        _sideEffectStarted = false;
        _tickAccumulator = 0f;

        // 查找胸口肢体
        _chestLimb = FindChestLimb(_body);

        enabled = true;

        StimBuffIndicator.ShowBuff(
            Sj9ItemSystem.ItemKey,
            I18n.Tr("sj9.buff"),
            TryGetSj9Icon(),
            _timer,
            TotalDuration,
            new Color(0.2f, 0.6f, 0.9f), // 冰蓝色
            positiveDescs: I18n.TrAll("sj9.pos.0"),
            negativeDescs: Array.Empty<string>());
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null)
        {
            Cleanup();
            return;
        }

        _timer -= Time.deltaTime;

        if (_timer <= 0f)
        {
            Cleanup();
            return;
        }

        // 锁定体温
        _body.temperature = TargetTemperature;

        // 检查是否进入副作用阶段
        if (!_sideEffectStarted)
        {
            UpdateBuffOnly();
        }
        else
        {
            UpdateSideEffect();
        }
    }

    private void UpdateBuffOnly()
    {
        _sideEffectTimer -= Time.deltaTime;

        StimBuffIndicator.ShowBuff(
            Sj9ItemSystem.ItemKey,
            I18n.Tr("sj9.buff"),
            TryGetSj9Icon(),
            _timer,
            TotalDuration,
            new Color(0.2f, 0.6f, 0.9f),
            positiveDescs: I18n.TrAll("sj9.pos.0"),
            negativeDescs: Array.Empty<string>());

        if (_sideEffectTimer <= 0f)
        {
            _sideEffectStarted = true;
            _sideEffectTimer = SideEffectDuration;
            _tickAccumulator = 0f;
            Plugin.Log.LogInfo($"[SJ9] Side effect phase: chest persistent pain {ChestPainOnDelay}, muscle -{ChestMuscleDrainPerSec}/s for {SideEffectDuration}s.");
        }
    }

    private void UpdateSideEffect()
    {
        StimBuffIndicator.ShowBuff(
            Sj9ItemSystem.ItemKey,
            I18n.Tr("sj9.buff"),
            TryGetSj9Icon(),
            _timer,
            TotalDuration,
            new Color(0.9f, 0.4f, 0.2f), // 橙红色（副作用阶段）
            positiveDescs: Array.Empty<string>(),
            negativeDescs: I18n.TrAll("sj9.neg.0", "sj9.neg.1"));

        // 副作用计时器到期后停止肌肉损伤，仅维持体温锁定
        if (_sideEffectTimer <= 0f)
            return;

        _sideEffectTimer -= Time.deltaTime;

        // 延迟初始化 _chestLimb（Eff.Res 恢复后可能为 null）
        if (_chestLimb == null && _body != null)
            _chestLimb = FindChestLimb(_body);

        // 每秒胸口肌肉 -0.2 + 持续疼痛维持在 15
        _tickAccumulator += Time.deltaTime;
        while (_tickAccumulator >= 1f)
        {
            _tickAccumulator -= 1f;

            if (_chestLimb != null && !_chestLimb.dismembered)
            {
                _chestLimb.muscleHealth = Mathf.Max(0f, _chestLimb.muscleHealth - ChestMuscleDrainPerSec);
                _chestLimb.pain = Mathf.Max(ChestPainOnDelay, _chestLimb.pain);
            }
        }

        if (_sideEffectTimer <= 0f)
        {
            Plugin.Log.LogInfo("[SJ9] Side effect phase ended.");
        }
    }

    private void Cleanup()
    {
        StimBuffIndicator.HideBuff(Sj9ItemSystem.ItemKey);
        enabled = false;
        Plugin.Log.LogInfo("[SJ9] Effect ended.");
    }

    /// <summary>
    /// 查找胸口肢体：优先使用 Body.LimbByName("chest")，回退到 limbs[1]。
    /// </summary>
    private static Limb? FindChestLimb(Body body)
    {
        try
        {
            var method = typeof(Body).GetMethod("LimbByName",
                BindingFlags.Public | BindingFlags.Instance);
            if (method != null)
            {
                var result = method.Invoke(body, new object[] { "chest" }) as Limb;
                if (result != null) return result;

                result = method.Invoke(body, new object[] { "torso" }) as Limb;
                if (result != null) return result;
            }
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }

        // 回退：limbs[1] 经反编译分析为胸部
        var limbs = body.limbs;
        if (limbs != null && limbs.Length > 1)
            return limbs[1];

        return null;
    }

    private static Sprite? _iconSprite;
        private static Sprite? TryGetSj9Icon()
    {
        if (_iconSprite != null) return _iconSprite; var method = typeof(Sj9ItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }
}

/// <summary>
/// 修改 SJ9 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class Sj9HoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<Sj9ItemMarker>();
        if (marker == null) return;
            if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
