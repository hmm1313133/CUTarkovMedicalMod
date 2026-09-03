using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 3-(b-TG) 兴奋剂注射器系统。
/// 效果：听力增强 3db；体力每秒 +0.2 持续 10 分钟；韧性经验永久 +100。
/// 副作用：延迟 2 分钟后饱食度每 2 秒 -0.1 持续 2 分钟；延迟 10 分钟后颤栗持续 3 分钟。
/// </summary>
public static class ThreeBTGItemSystem
{
    public const string ItemKey = "3btg";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("3btg.name");
    public static string Description => I18n.Tr("3btg.desc");

    private static Sprite? _cachedIcon;

    public static bool Is3BTGRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的 3-(b-TG) 物品实例。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!Is3BTGRequest(request)) return;

        EnsureRegisteredInItemTable();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<ThreeBTGItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<ThreeBTGItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "3btg-icon";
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
    /// 在 Item.GlobalItems 注册 3-(b-TG) 的 ItemInfo。
    /// </summary>
    public static bool EnsureRegisteredInItemTable()
    {
        try
        {
            var globalItemsField = typeof(Item).GetField("GlobalItems",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (globalItemsField == null) return false;

            var map = globalItemsField.GetValue(null) as IDictionary;
            if (map == null) return false;

            if (map.Contains(ItemKey)) return true;

            ItemInfo? clone = null;
            if (map.Contains(BaseGameItemId))
            {
                var source = map[BaseGameItemId] as ItemInfo;
                clone = CloneItemInfo(source);
            }
            if (clone == null)
                clone = CreateFallbackItemInfo();

            clone.fullName = DisplayName;
            clone.description = Description;
            clone.category = "ModStim";
            clone.weight = 0.1f;
            clone.value = 13;
            clone.usable = true;
            clone.usableOnLimb = false;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = false;
            clone.tags = MergeTags(clone.tags, "drug,medicine,medical,stim,combine,craft");
            clone.SetTags();

            var useMethod = typeof(ThreeBTGItemSystem).GetMethod(
                nameof(ThreeBTGUseAction),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (useMethod != null)
            {
                clone.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                    typeof(ItemInfo.Use), useMethod);
            }
            clone.useLimbAction = null;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered 3-(b-TG) ItemInfo with custom useAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register 3-(b-TG): {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 3-(b-TG) 使用效果。
    /// </summary>
    private static void ThreeBTGUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("3-(b-TG) useAction invoked by game native system.");

        ThreeBTGEffectController.Attach(body).ActivateOrRefresh();

        try { body.DropItem(item); } catch { }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied 3-(b-TG): hearing +3db, stamina +0.2/s, RES exp+100.");
    }

    #region Helper Methods

    private static ItemInfo CreateFallbackItemInfo()
    {
        var info = new ItemInfo
        {
            fullName = DisplayName,
            description = Description,
            category = "ModStim",
            usable = true,
            usableOnLimb = false,
            usableWithLMB = false,
            combineable = true,
            destroyAtZeroCondition = true,
            scaleWeightWithCondition = false,
            weight = 0.1f,
            value = 13,
            tags = "drug,medicine,medical,stim,combine,craft",
            rec = new Recognition(13)
        };
        info.SetTags();

        var useMethod = typeof(ThreeBTGItemSystem).GetMethod(
            nameof(ThreeBTGUseAction), BindingFlags.Static | BindingFlags.NonPublic);
        if (useMethod != null)
        {
            info.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                typeof(ItemInfo.Use), useMethod);
        }

        return info;
    }

    private static ItemInfo CloneItemInfo(ItemInfo? source)
    {
        if (source == null) return CreateFallbackItemInfo();

        var clone = new ItemInfo
        {
            fullName = source.fullName,
            description = source.description,
            category = source.category,
            slotRotation = source.slotRotation,
            usable = source.usable,
            usableOnLimb = source.usableOnLimb,
            rotSpeed = source.rotSpeed,
            useAction = source.useAction,
            useLimbAction = source.useLimbAction,
            destroyAtZeroCondition = source.destroyAtZeroCondition,
            weight = source.weight,
            scaleWeightWithCondition = source.scaleWeightWithCondition,
            onlyHoldInHands = source.onlyHoldInHands,
            autoAttack = source.autoAttack,
            usableWithLMB = source.usableWithLMB,
            wearable = source.wearable,
            wearableCanBeHeld = source.wearableCanBeHeld,
            desiredWearLimb = source.desiredWearLimb,
            wearSlotId = source.wearSlotId,
            wearableArmor = source.wearableArmor,
            wearableIsolation = source.wearableIsolation,
            wearableHitDurabilityLossMultiplier = source.wearableHitDurabilityLossMultiplier,
            jumpHeightMultChange = source.jumpHeightMultChange,
            combineable = source.combineable,
            ignoreDepression = source.ignoreDepression,
            value = source.value,
            wearableVisualOffset = source.wearableVisualOffset,
            tags = source.tags,
            decayInfo = source.decayInfo,
            decayMinutes = source.decayMinutes,
            rec = new Recognition(13),
            qualities = source.qualities
        };
        clone.SetTags();
        return clone;
    }

    private static string MergeTags(string existing, string additions)
    {
        if (string.IsNullOrWhiteSpace(existing)) return additions;
        var merged = existing;
        foreach (var tag in additions.Split(','))
        {
            var t = tag.Trim();
            if (t.Length > 0 && merged.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0)
                merged += "," + t;
        }
        return merged;
    }

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            // 尝试多种文件名（带括号和不带括号）
            string[] candidates = { "3-(b-TG).png", "3btg.png", "3-(b-TG).webp", "3btg.webp" };
            string? iconPath = null;
            foreach (var name in candidates)
            {
                var path = Path.Combine(assetDir, name);
                if (File.Exists(path)) { iconPath = path; break; }
            }
            if (iconPath == null) return null;

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = "3btg-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load 3-(b-TG) icon: {ex.Message}");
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
/// 3-(b-TG) 物品标记组件。
/// </summary>
public sealed class ThreeBTGItemMarker : MonoBehaviour
{
    public string itemKey = ThreeBTGItemSystem.ItemKey;
    public string displayName = ThreeBTGItemSystem.DisplayName;
    public string description = ThreeBTGItemSystem.Description;
}

/// <summary>
/// 3-(b-TG) 效果控制器：
/// 0-600s：听力增强 3db（hearingLoss -3），体力每秒 +0.2。
/// 120-240s：饱食度每 2 秒 -0.1。
/// 600-780s：颤栗（miscShakeIntensity 维持）。
/// 总持续时间 780s（13 分钟）。
/// </summary>
public sealed class ThreeBTGEffectController : MonoBehaviour
{
    internal const float BuffDuration = 600f;           // 正面效果持续 10 分钟
    internal const float StaminaPerSec = 0.2f;          // 体力每秒 +0.2
    internal const float HearingEnhancementDb = 3f;    // 听力增强 +3dB（音频混音器偏移）
    internal const float ResExpBonus = 100f;            // 韧性经验 +100
    internal const float SoundRangeMultiplier = 1.15f;  // 可听范围 +15%

    internal const float HungerDelay = 120f;            // 2 分钟后开始饱食度副作用
    internal const float HungerDuration = 120f;         // 饱食度副作用持续 2 分钟
    internal const float HungerDrainPerSec = 0.05f;     // 每 2 秒 -0.1 = 每秒 -0.05

    internal const float TremorDelay = 600f;            // 10 分钟后开始颤栗
    internal const float TremorDuration = 180f;         // 颤栗持续 3 分钟
    internal const float TremorIntensity = 30f;         // 颤栗强度

    internal const float TotalDuration = 780f;          // 总持续 13 分钟

    private Body? _body;
    private float _elapsed;
    private float _staminaAcc;
    private float _hungerAcc;
    private bool _hungerPhase;
    private float _hungerRemaining;
    private bool _tremorPhase;
    private float _tremorRemaining;
    private float _tremorAcc;

    /// <summary>全局标志：听力增强是否激活（供 Harmony Patch 读取）</summary>
    public static bool IsHearingEnhanced;
    /// <summary>全局值：当前听力增强 dB（供 Harmony Patch 读取）</summary>
    public static float CurrentHearingDb;
    /// <summary>全局值：当前可听范围倍率（供 Harmony Patch 读取）</summary>
    public static float CurrentSoundRangeMult = 1f;

    public static ThreeBTGEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<ThreeBTGEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<ThreeBTGEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;

        _elapsed = 0f;
        _staminaAcc = 0f;
        _hungerAcc = 0f;
        _hungerPhase = false;
        _hungerRemaining = 0f;
        _tremorPhase = false;
        _tremorRemaining = 0f;
        _tremorAcc = 0f;

        // 听力增强（通过音频混音器偏移，不修改 hearingLoss）
        IsHearingEnhanced = true;
        CurrentHearingDb = HearingEnhancementDb;
        CurrentSoundRangeMult = SoundRangeMultiplier;

        // 韧性经验 +100（永久）
        if (_body != null)
        {
            SkillEffectHelper.AddExpDirect(_body, SkillEffectHelper.StatRES, ResExpBonus);
        }

        if (isRefresh)
            StimBuffIndicator.ShowOneTimeEffect(ThreeBTGItemSystem.ItemKey, I18n.Tr("3btg.ot.0"));

        enabled = true;

        StimBuffIndicator.ShowBuff(
            ThreeBTGItemSystem.ItemKey,
            I18n.Tr("3btg.buff"),
            TryGet3BTGIcon(),
            TotalDuration,
            TotalDuration,
            new Color(0.3f, 0.7f, 1f),
            positiveDescs: I18n.TrAll("3btg.pos.0", "3btg.pos.1"),
            negativeDescs: null);

        Plugin.Log.LogInfo($"[3-(b-TG)] Activated: hearing +{HearingEnhancementDb}dB (audio mixer), stamina +{StaminaPerSec}/s for {BuffDuration}s, "
            + $"RES exp+{ResExpBonus} permanent. Side effects: hunger at {HungerDelay}s, tremor at {TremorDelay}s.");
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null)
        {
            Cleanup();
            enabled = false;
            return;
        }

        float dt = Time.deltaTime;
        _elapsed += dt;

        // === 1. 体力每秒 +0.2（0-BuffDuration）===
        if (_elapsed < BuffDuration)
        {
            _staminaAcc += dt;
            while (_staminaAcc >= 1f)
            {
                _staminaAcc -= 1f;
                _body.stamina = Mathf.Min(100f, _body.stamina + StaminaPerSec);
            }
        }

        // === 2. 饱食度副作用（HungerDelay 后持续 HungerDuration）===
        if (!_hungerPhase && _elapsed >= HungerDelay)
        {
            _hungerPhase = true;
            _hungerRemaining = HungerDuration;
            _hungerAcc = 0f;
            StimBuffIndicator.ShowOneTimeEffect(ThreeBTGItemSystem.ItemKey, I18n.Tr("3btg.ot.1"), isNegative: true);
            Plugin.Log.LogInfo($"[3-(b-TG)] Hunger side effect started for {HungerDuration}s.");
        }

        if (_hungerPhase && _hungerRemaining > 0f)
        {
            _hungerRemaining -= dt;
            _hungerAcc += dt;
            while (_hungerAcc >= 2f)
            {
                _hungerAcc -= 2f;
                _body.hunger = Mathf.Max(0f, _body.hunger - 0.1f);
            }
        }

        // === 3. 颤栗副作用（TremorDelay 后持续 TremorDuration）===
        if (!_tremorPhase && _elapsed >= TremorDelay)
        {
            _tremorPhase = true;
            _tremorRemaining = TremorDuration;
            _tremorAcc = 0f;
            StimBuffIndicator.ShowOneTimeEffect(ThreeBTGItemSystem.ItemKey, I18n.Tr("3btg.ot.2"), isNegative: true);
            Plugin.Log.LogInfo($"[3-(b-TG)] Tremor side effect started for {TremorDuration}s.");
        }

        if (_tremorPhase && _tremorRemaining > 0f)
        {
            _tremorRemaining -= dt;
            _tremorAcc += dt;
            while (_tremorAcc >= 1f)
            {
                _tremorAcc -= 1f;
                _tremorRemaining -= 1f;
            }
            // 持续维持颤栗强度（游戏每帧衰减，我们每帧覆盖）
            _body.miscShakeIntensity = TremorIntensity;
        }
        else if (_tremorPhase && _tremorRemaining <= 0f)
        {
            _tremorPhase = false;
            _body.miscShakeIntensity = 0f;
            Plugin.Log.LogInfo("[3-(b-TG)] Tremor ended.");
        }

        // === 4. 更新 buff 显示 ===
        float remaining = Mathf.Max(0f, TotalDuration - _elapsed);

        // 根据实际活跃的副作用动态构建负面描述（颤栗仅在实际颤栗阶段显示）
        var negDescs = new System.Collections.Generic.List<string>();
        if (_hungerPhase && _hungerRemaining > 0f)
            negDescs.Add(I18n.Tr("3btg.neg.0"));
        if (_tremorPhase && _tremorRemaining > 0f)
            negDescs.Add(I18n.Tr("3btg.neg.1"));

        StimBuffIndicator.ShowBuff(
            ThreeBTGItemSystem.ItemKey,
            I18n.Tr("3btg.buff"),
            TryGet3BTGIcon(),
            remaining,
            TotalDuration,
            new Color(0.3f, 0.7f, 1f),
            positiveDescs: _elapsed < BuffDuration ? I18n.TrAll("3btg.pos.0", "3btg.pos.1") : null,
            negativeDescs: negDescs.Count > 0 ? negDescs.ToArray() : null);

        // === 5. 结束 ===
        if (_elapsed >= TotalDuration)
        {
            Cleanup();
            enabled = false;
            Plugin.Log.LogInfo("[3-(b-TG)] All effects ended.");
        }
    }

    private void Cleanup()
    {
        // 关闭听力增强
        IsHearingEnhanced = false;
        CurrentHearingDb = 0f;
        CurrentSoundRangeMult = 1f;

        // 清除颤栗
        if (_body != null)
            _body.miscShakeIntensity = 0f;

        _hungerPhase = false;
        _tremorPhase = false;
        StimBuffIndicator.HideBuff(ThreeBTGItemSystem.ItemKey);
    }

    private void OnDisable()
    {
        Cleanup();
    }

    private static Sprite? _iconSprite;
    private static Sprite? TryGet3BTGIcon()
    {
        if (_iconSprite != null) return _iconSprite;
        var method = typeof(ThreeBTGItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }
}

/// <summary>
/// 修改 3-(b-TG) 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class ThreeBTGHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<ThreeBTGItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}

/// <summary>
/// 3-(b-TG) 听力增强补丁：在 PlayerCamera.LateUpdate 后向音频混音器添加 +3dB 偏移。
/// 参考武器模组战术耳塞 (Tep300Controller) 的实现方式，使用纯反射避免类型依赖。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.LateUpdate))]
public static class ThreeBTGHearingPatch
{
    private static object? _cachedMixer;
    private static System.Type? _mixerType;
    private static MethodInfo? _getFloatMethod;
    private static MethodInfo? _setFloatMethod;
    private static FieldInfo? _volField;
    private static bool _initAttempted;

    private static void EnsureInit(PlayerCamera pc)
    {
        if (_initAttempted) return;
        _initAttempted = true;

        // 尝试从 PlayerCamera.volume 字段获取混音器
        _volField = typeof(PlayerCamera).GetField("volume",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        if (_volField != null)
        {
            _cachedMixer = _volField.GetValue(pc);
        }

        // 如果 volume 字段不存在或值为 null，尝试通过反射查找 AudioMixer
        if (_cachedMixer == null)
        {
            // 尝试 FindObjectOfType<AudioMixer>() 通过反射
            var audioMixerType = System.Type.GetType("UnityEngine.AudioMixer, UnityEngine.AudioModule")
                ?? System.Type.GetType("UnityEngine.AudioMixer, UnityEngine");
            if (audioMixerType != null)
            {
                var findMethod = typeof(UnityEngine.Object).GetMethod("FindObjectOfType", Type.EmptyTypes)
                    ?.MakeGenericMethod(audioMixerType);
                _cachedMixer = findMethod?.Invoke(null, null);
            }
        }

        if (_cachedMixer != null)
        {
            _mixerType = _cachedMixer.GetType();
            _getFloatMethod = _mixerType.GetMethod("GetFloat", new[] { typeof(string), typeof(float).MakeByRefType() });
            _setFloatMethod = _mixerType.GetMethod("SetFloat", new[] { typeof(string), typeof(float) });
        }
    }

    [HarmonyPostfix]
    public static void Postfix(PlayerCamera __instance)
    {
        if (!ThreeBTGEffectController.IsHearingEnhanced) return;

        try
        {
            EnsureInit(__instance);

            // 如果 volume 字段存在，每帧重新获取（以防游戏切换了实例）
            if (_volField != null)
            {
                var currentMixer = _volField.GetValue(__instance);
                if (currentMixer != null && currentMixer != _cachedMixer)
                {
                    _cachedMixer = currentMixer;
                    _mixerType = currentMixer.GetType();
                    _getFloatMethod = _mixerType.GetMethod("GetFloat", new[] { typeof(string), typeof(float).MakeByRefType() });
                    _setFloatMethod = _mixerType.GetMethod("SetFloat", new[] { typeof(string), typeof(float) });
                }
            }

            if (_cachedMixer != null && _getFloatMethod != null && _setFloatMethod != null)
            {
                // 读取当前 Volume 值并叠加 dB 偏移
                object[] args = { "Volume", 0f };
                if ((bool)_getFloatMethod.Invoke(_cachedMixer, args))
                {
                    float currentVol = (float)args[1];
                    _setFloatMethod.Invoke(_cachedMixer, new object[] { "Volume", currentVol + ThreeBTGEffectController.CurrentHearingDb });
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[3-(b-TG)] HearingPatch failed: {ex.Message}");
        }
    }
}
