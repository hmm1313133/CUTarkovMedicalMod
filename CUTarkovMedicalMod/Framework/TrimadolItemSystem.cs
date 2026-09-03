using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 曲马多注射器系统。
/// 效果：阿片镇痛 +30（一次性）；耐力恢复 +80%、耐力每秒 +2，持续 6 分钟。
/// 副作用：延迟 5s 后饱食/水分每秒 -0.2，持续 6 分钟。
/// </summary>
public static class TrimadolItemSystem
{
    public const string ItemKey = "trimadol";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("trimadol.name");
    public static string Description => I18n.Tr("trimadol.desc");

    private static Sprite? _cachedIcon;

    public static bool IsTrimadolRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsTrimadolRequest(request)) return;

        EnsureRegisteredInItemTable();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<TrimadolItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<TrimadolItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = ItemKey + "-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }
    }

    private static void TrimadolUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("Trimadol useAction invoked by game native system.");

        TrimadolEffectController.Attach(body).ActivateOrRefresh();

        try { body.DropItem(item); } catch { }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied Trimadol: opiate +30, stamina recovery +80% +2/s.");
    }

    public static bool EnsureRegisteredInItemTable()
    {
        try
        {
            var globalItemsField = typeof(Item).GetField("GlobalItems",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (globalItemsField == null) return false;

            var map = globalItemsField.GetValue(null) as System.Collections.IDictionary;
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
            clone.value = 16;
            clone.usable = true;
            clone.usableOnLimb = false;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = false;
            clone.tags = MergeTags(clone.tags, "drug,medicine,medical,stim,combine,craft");
            clone.SetTags();

            var useMethod = typeof(TrimadolItemSystem).GetMethod(
                nameof(TrimadolUseAction),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (useMethod != null)
            {
                clone.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                    typeof(ItemInfo.Use), useMethod);
            }
            clone.useLimbAction = null;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered Trimadol ItemInfo with custom useAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register Trimadol: {ex.Message}");
            return false;
        }
    }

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
            value = 16,
            tags = "drug,medicine,medical,stim,combine,craft",
            rec = new Recognition(12)
        };
        info.SetTags();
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
            rec = new Recognition(12),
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
            var iconPath = Path.Combine(assetDir, "trimadol.png");
            if (!File.Exists(iconPath)) return null;

            var bytes = File.ReadAllBytes(iconPath);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, false)) return null;

            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;

            _cachedIcon = Sprite.Create(texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 32f);
            _cachedIcon.name = ItemKey + "-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Trimadol icon: {ex.Message}");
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

public sealed class TrimadolItemMarker : MonoBehaviour
{
    public string itemKey = TrimadolItemSystem.ItemKey;
}

/// <summary>
/// Trimadol 效果控制器：
/// 增益期（360s / 6min）：耐力恢复 +80%（StaminaBonusManager）、耐力每秒 +2（直接操作）。
/// 使用瞬间：阿片镇痛 dose +30。
/// 副作用：延迟 5s 后饱食/水分每秒 -0.2，持续 6min。
/// 字段命名与 Eff.Ser/Eff.Res 兼容：
///   _phase (Phase)        -> d.p
///   _phaseTimer (float)   -> d.pt
///   _elapsed (float)      -> d.el
///   _buffRemaining (float)-> d.br  (饱食/水分消耗剩余时间)
/// </summary>
public sealed class TrimadolEffectController : MonoBehaviour
{
    private enum Phase
    {
        Idle,
        Delay,       // 1s 生效延迟
        Buff,        // 360s 属性增益 + 副作用
    }

    internal const float ActivationDelay = 1f;
    internal const float BuffDuration = 360f;                // 6 分钟
    internal const float StaminaPerSecBonus = 1f;            // 耐力每秒 +1（上限 100）
    internal const float OpiateDose = 30f;                    // 一次性阿片药物作用
    internal const float SideEffectDelay = 5f;                // 副作用延迟 5s
    internal const float FoodWaterDrainPerSec = 0.2f;         // 每秒消耗饱食/水分

    private Body? _body;
    private Phase _phase = Phase.Idle;
    private float _phaseTimer;
    private float _drainAccumulator;
    private float _elapsed;
    private float _buffRemaining;       // 饱食/水分消耗剩余时间（Eff 序列化为 d.br）

    public static TrimadolEffectController Attach(Body body)
    {
        var controller = body.gameObject.GetComponent<TrimadolEffectController>();
        if (controller == null)
            controller = body.gameObject.AddComponent<TrimadolEffectController>();
        controller._body = body;
        return controller;
    }

    public void ActivateOrRefresh()
    {
        bool isRefresh = enabled;
        if (isRefresh)
            StimBuffIndicator.ShowOneTimeEffect(TrimadolItemSystem.ItemKey, I18n.Tr("trimadol.ot.0"));

        // 阿片镇痛（可叠加）
        InjectOpiate(_body, OpiateDose);
        StimBuffIndicator.ShowOneTimeEffect(TrimadolItemSystem.ItemKey, I18n.Tr("trimadol.ot.1"));
        Plugin.Log.LogInfo($"[Trimadol] Opiate dose +{OpiateDose}.");

        _phase = Phase.Delay;
        _phaseTimer = ActivationDelay;
        _drainAccumulator = 0f;
        _elapsed = 0f;
        _buffRemaining = BuffDuration;  // 副作用计时器 = 增益持续时间
        enabled = true;

        StimBuffIndicator.ShowBuff(
            TrimadolItemSystem.ItemKey,
            I18n.Tr("trimadol.buff"),
            TryGetTrimadolIcon(),
            BuffDuration + ActivationDelay,
            BuffDuration + ActivationDelay,
            new Color(0.2f, 0.8f, 0.4f), // 绿色（镇痛剂）
            positiveDescs: I18n.TrAll("trimadol.pos.0", "trimadol.pos.1"),
            negativeDescs: I18n.TrAll("trimadol.neg.0"));
    }

    private void Awake() => enabled = false;

    private void Update()
    {
        if (_body == null || _phase == Phase.Idle)
        {
            StimBuffIndicator.HideBuff(TrimadolItemSystem.ItemKey);
            ClearStaminaBonuses();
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
            TrimadolItemSystem.ItemKey,
            I18n.Tr("trimadol.buff"),
            TryGetTrimadolIcon(),
            _phaseTimer + BuffDuration,
            BuffDuration + ActivationDelay,
            new Color(0.2f, 0.8f, 0.4f),
            positiveDescs: I18n.TrAll("trimadol.pos.0", "trimadol.pos.1"),
            negativeDescs: I18n.TrAll("trimadol.neg.0"));

        if (_phaseTimer <= 0f)
        {
            _phase = Phase.Buff;
            _phaseTimer = BuffDuration;
            _drainAccumulator = 0f;
            _elapsed = 0f;

            Plugin.Log.LogInfo($"[Trimadol] Buff phase: stamina +{StaminaPerSecBonus}/s (cap 100) for {BuffDuration}s, "
                + $"food/water drain {FoodWaterDrainPerSec}/s after {SideEffectDelay}s delay");
        }
    }

    private void UpdateBuff()
    {
        var dt = Time.deltaTime;
        _phaseTimer -= dt;
        _elapsed += dt;
        _buffRemaining -= dt;

        // ===== 耐力每秒 +1（上限 100，直接操作）=====
        try
        {
            _body!.stamina = Mathf.Min(100f, _body.stamina + StaminaPerSecBonus * dt);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Trimadol] Stamina per-sec bonus failed: {ex.Message}");
        }

        // ===== 副作用：延迟 5s 后饱食/水分每秒 -0.2 =====
        if (_elapsed >= SideEffectDelay)
        {
            _drainAccumulator += dt;
            while (_drainAccumulator >= 1f)
            {
                _drainAccumulator -= 1f;
                DrainFoodWater();
            }
        }

        // 更新 buff 显示
        StimBuffIndicator.ShowBuff(
            TrimadolItemSystem.ItemKey,
            I18n.Tr("trimadol.buff"),
            TryGetTrimadolIcon(),
            _phaseTimer,
            BuffDuration,
            new Color(0.2f, 0.8f, 0.4f),
            positiveDescs: I18n.TrAll("trimadol.pos.0", "trimadol.pos.1"),
            negativeDescs: I18n.TrAll("trimadol.neg.0"));

        if (_phaseTimer <= 0f)
        {
            _phase = Phase.Idle;
            ClearStaminaBonuses();
            StimBuffIndicator.HideBuff(TrimadolItemSystem.ItemKey);
            enabled = false;
            Plugin.Log.LogInfo("[Trimadol] Effect ended. Stamina bonuses cleared.");
        }
    }

    private void ClearStaminaBonuses()
    {
        // Trimadol 不使用 StaminaBonusManager，无需清理
    }

    private void DrainFoodWater()
    {
        if (_body == null) return;

        try
        {
            _body.hunger = Mathf.Max(0f, _body.hunger - FoodWaterDrainPerSec);
            _body.thirst = Mathf.Max(0f, _body.thirst - FoodWaterDrainPerSec);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Trimadol] DrainFoodWater failed: {ex.Message}");
        }
    }

    private static void InjectOpiate(Body? body, float dose)
    {
        if (body == null) return;

        var pk = body.GetComponent<Painkillers>();
        if (pk == null)
        {
            pk = body.gameObject.AddComponent<Painkillers>();
            pk.opiateAmount = dose;
            Plugin.Log.LogInfo($"[Trimadol] Created Painkillers component, opiateAmount={dose}");
        }
        else
        {
            pk.opiateAmount += dose;
            Plugin.Log.LogInfo($"[Trimadol] Existing Painkillers, opiateAmount += {dose} (now {pk.opiateAmount}).");
        }
    }

    private void OnDisable()
    {
        ClearStaminaBonuses();
    }

    private static Sprite? _iconSprite;
    private static Sprite? TryGetTrimadolIcon()
    {
        if (_iconSprite != null) return _iconSprite;
        var method = typeof(TrimadolItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class TrimadolHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<TrimadolItemMarker>();
        if (marker == null) return;

        __result.Item1 = TrimadolItemSystem.DisplayName;
        __result.Item2 = TrimadolItemSystem.Description;
    }
}
