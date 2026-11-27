using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Random = UnityEngine.Random;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Obdolbos 自制药物注射器系统。
/// 效果：延迟 5s 后随机触发一种作用（共 8 种，权重不同）。
/// 每次副作用都不一样，真正的"赌命"针剂。
/// </summary>
public static class ObdolbosItemSystem
{
    public const string ItemKey = "obdolbos";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("obdolbos.name");
    public static string Description => I18n.Tr("obdolbos.desc");

    private static Sprite? _cachedIcon;

    public static bool IsObdolbosRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsObdolbosRequest(request)) return;

        EnsureRegisteredInItemTable();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<ObdolbosItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<ObdolbosItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "obdolbos-icon";
                    sr.sprite = adjusted;
                }
                else
                {
                    sr.sprite = icon;
                }
            }
        }
    }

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
            clone.value = 14;
            clone.usable = true;
            clone.usableOnLimb = false;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = false;
            clone.tags = MergeTags(clone.tags, "drug,medicine,stim,combine,craft");
            clone.SetTags();

            var useMethod = typeof(ObdolbosItemSystem).GetMethod(
                nameof(ObdolbosUseAction),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (useMethod != null)
            {
                clone.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                    typeof(ItemInfo.Use), useMethod);
            }
            clone.useLimbAction = null;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered Obdolbos ItemInfo with custom useAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register Obdolbos: {ex.Message}");
            return false;
        }
    }

    private static float _lastUseTime;

    private static void ObdolbosUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;
        if (Time.unscaledTime - _lastUseTime < 1f)
        {
            Plugin.Log.LogWarning("[Obdolbos] duplicate use blocked (1s cooldown).");
            return;
        }
        _lastUseTime = Time.unscaledTime;

        InjectorSound.Play();
        Plugin.Log.LogInfo("Obdolbos useAction invoked.");

        // 激活延迟 + 随机效果控制器
        ObdolbosEffectController.Attach(body).Activate();

        try { body.DropItem(item); } catch { }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Obdolbos injected — random effect pending (5s delay).");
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
            value = 14,
            tags = "drug,medicine,stim,combine,craft",
            rec = new Recognition(13)
        };
        info.SetTags();

        var useMethod = typeof(ObdolbosItemSystem).GetMethod(
            nameof(ObdolbosUseAction), BindingFlags.Static | BindingFlags.NonPublic);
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
            var iconPath = Path.Combine(assetDir, "obdolbos.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "obd1.webp");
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
            _cachedIcon.name = "obdolbos-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Obdolbos icon: {ex.Message}");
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
/// Obdolbos 物品标记组件。
/// </summary>
public sealed class ObdolbosItemMarker : MonoBehaviour
{
    public string itemKey = ObdolbosItemSystem.ItemKey;
    public string displayName = ObdolbosItemSystem.DisplayName;
    public string description = ObdolbosItemSystem.Description;
}

/// <summary>
/// Obdolbos 效果控制器。
/// 使用后延迟 5s，然后随机选择一种效果激活。
/// 效果权重（共 115）：天神10 / 抹除15 / 恢复15 / 脑损15 / 猝死15 / 代谢紊乱15 / 战斗兴奋15 / 辐射15
/// </summary>
public sealed class ObdolbosEffectController : MonoBehaviour
{
    private enum Outcome
    {
        None,
        GodMode,          // 10/115: 天神下凡 - 全方位修复 + 延迟昏迷
        MindWipe,         // 15/115: 精神抹除
        PhysRecovery,     // 15/115: 吃喝回复 + 体温降低 10min
        BrainDamage,      // 15/115: 脑组织 -25
        InstantDeath,     // 15/115: 大脑归零
        MetabolicChaos,   // 15/115: 吃喝消耗 + 减重 + 升温 30s
        CombatStim,       // 15/115: +20% 移动/跳跃速度 20min（可叠加）
        Radioactive,      // 15/115: 辐射+10 + 患病+30 + 永久智力经验+600
    }

    // 效果持续时间常量
    private const float ActivationDelay = 5f;
    private const float GodModeDuration = 630f;        // 10min + 30s (延迟昏迷)
    private const float PhysRecoveryDuration = 600f;    // 10 分钟
    private const float MetabolicDuration = 30f;
    private const float CombatStimDuration = 1200f;     // 20 分钟
    private const float CombatStimSpeedBonus = 0.20f;    // +20% 移动速度
    private const float CombatStimJumpBonus = 0.20f;     // +20% 跳跃速度

    private Body? _body;
    private float _timer;
    private Outcome _outcome = Outcome.None;
    private bool _outcomeApplied;
    private bool _replicated;
    private bool _combatStimActive;
    private float _tickAccumulator;
    // GodMode 子计时器与初始值
    private float _godModeElapsed;
    private float _godModeBloodVolAcc;     // 血容量恢复累加器
    private float _godModeBrainInitial;    // 脑组织初始值
    private float _godModeClearInitStroke;
    private float _godModeClearInitFibr;
    private float _godModeClearInitRad;
    private float _godModeClearInitToxin;
    private float _godModeClearInitHearing;
    private float _godModeClearInitSick;
    private float _godModeClearInitSepsis;
    private Dictionary<Limb, float>? _godModeClearInitInf;
    private float _godModeWeightAcc;       // 体重减轻累加器
    private bool _godModeCommaTriggered;   // 延迟昏迷已触发
    private float _godModeCommaElapsed;    // 昏迷计时
    private float _godModeStaminaInitial;  // 精力初始值
    private float _godModeBleedInitHemothorax;
    private float _godModeBleedInitInternal;
    private Dictionary<Limb, float>? _godModeBleedInitLimb;
    private float _initialTemp;        // 注射时的体温，温度偏移以此为准
    private string _instanceKey = "";        // 本实例的唯一 key
    private static int _nextInstanceId;

    public static ObdolbosEffectController Attach(Body body)
    {
        // 每次注射创建独立 controller，使多次注射的不同效果可以叠加
        var controller = body.gameObject.AddComponent<ObdolbosEffectController>();
        controller._body = body;
        return controller;
    }

    public void Activate()
    {
        // 为每次注射分配唯一 key，使多重注射各自独立显示
        if (string.IsNullOrEmpty(_instanceKey))
        {
            _instanceKey = $"{ObdolbosItemSystem.ItemKey}_{_nextInstanceId++}";
            InjectIconForInstance(_instanceKey);
        }

        _timer = ActivationDelay;
        // 立即决定结果，确保通过 Eff.Ser 同步到客机；应用仍延迟 5 秒。
        _outcome = RollOutcome();
        _initialTemp = _body != null ? _body.temperature : 0f;
        _outcomeApplied = false;
        enabled = true;

        StimBuffIndicator.ShowBuff(
            _instanceKey,
            I18n.Tr("obdolbos.buff"),
            TryGetObdolbosIcon(),
            _timer,
            _timer,
            new Color(1f, 0.55f, 0f),
            positiveDescs: null,
            negativeDescs: null);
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

        // 从服务器/Eff.Res 复制来的控制器：只显示 buff，不在客机执行效果。
        if (_replicated)
        {
            if (!_outcomeApplied && _timer <= 0f)
            {
                _outcomeApplied = true;
                _timer = GetOutcomeDuration(_outcome);
            }

            StimBuffIndicator.ShowBuff(
                _instanceKey,
                I18n.Tr("obdolbos.buff"),
                TryGetObdolbosIcon(),
                Mathf.Max(0f, _timer),
                Mathf.Max(1f, _timer),
                new Color(1f, 0.55f, 0f),
                positiveDescs: null,
                negativeDescs: null);

            if (_timer <= 0f) Cleanup();
            return;
        }

        // 延迟阶段
        if (!_outcomeApplied)
        {
            StimBuffIndicator.ShowBuff(
                _instanceKey,
                I18n.Tr("obdolbos.buff"),
                TryGetObdolbosIcon(),
                Mathf.Max(0f, _timer),
                ActivationDelay,
                new Color(1f, 0.55f, 0f),
                positiveDescs: null,
                negativeDescs: null);

            if (_timer <= 0f)
            {
                if (_outcome == Outcome.None) _outcome = RollOutcome();
                ApplyOutcome(_outcome);
                _outcomeApplied = true;
                _timer = GetOutcomeDuration(_outcome);
                _tickAccumulator = 0f;
            }
            return;
        }

        // 效果进行阶段
        UpdateActiveEffect();

        if (_timer <= 0f && _outcome != Outcome.None)
        {
            Cleanup();
        }
    }

    #region Random Outcome

    private static Outcome RollOutcome()
    {
        // 权重总和 115
        const int TotalWeight = 121;
        // 使用独立随机源，避免 Unity 全局 Random 状态被其它系统影响。
        var roll = new System.Random(Guid.NewGuid().GetHashCode()).Next(0, TotalWeight);
        Plugin.Log.LogInfo($"[Obdolbos] roll={roll}/{TotalWeight}");
        var cumulative = 0;

        cumulative += 7;  if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 天神下凡 (7/121)"); return Outcome.GodMode; }
        cumulative += 16; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 精神抹除 (16/121)"); return Outcome.MindWipe; }
        cumulative += 13; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 生理恢复 (13/121)"); return Outcome.PhysRecovery; }
        cumulative += 16; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 脑损伤 (16/121)"); return Outcome.BrainDamage; }
        cumulative += 15; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 猝死 (15/121)"); return Outcome.InstantDeath; }
        cumulative += 19; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 代谢紊乱 (19/121)"); return Outcome.MetabolicChaos; }
        cumulative += 15; if (roll < cumulative) { Plugin.Log.LogInfo("[Obdolbos] Rolled: 战斗兴奋 (15/121)"); return Outcome.CombatStim; }
        // 剩余 20: Radioactive
        Plugin.Log.LogInfo("[Obdolbos] Rolled: 放射性污染 (20/121)");
        return Outcome.Radioactive;
    }

    private static float GetOutcomeDuration(Outcome outcome) => outcome switch
    {
        Outcome.GodMode => GodModeDuration,
        Outcome.MindWipe => 10f,        // 瞬间效果，保留10秒让一次性通知显示
        Outcome.PhysRecovery => PhysRecoveryDuration,
        Outcome.BrainDamage => 10f,     // 瞬间效果，保留10秒让一次性通知显示
        Outcome.InstantDeath => 10f,    // 瞬间效果，保留10秒让一次性通知显示
        Outcome.MetabolicChaos => MetabolicDuration,
        Outcome.CombatStim => CombatStimDuration,
        Outcome.Radioactive => 10f,     // 瞬间效果，保留10秒让一次性通知显示
        _ => 0f
    };

    #endregion

    #region Apply Outcomes

    private void ApplyOutcome(Outcome outcome)
    {
        if (_body == null) return;

        switch (outcome)
        {
            case Outcome.GodMode:
                ApplyGodMode();
                break;
            case Outcome.MindWipe:
                ApplyMindWipe();
                break;
            case Outcome.PhysRecovery:
                ApplyPhysRecovery();
                break;
            case Outcome.BrainDamage:
                ApplyBrainDamage();
                break;
            case Outcome.InstantDeath:
                ApplyInstantDeath();
                break;
            case Outcome.MetabolicChaos:
                ApplyMetabolicChaos();
                break;
            case Outcome.CombatStim:
                ApplyCombatStim();
                break;
            case Outcome.Radioactive:
                ApplyRadioactive();
                break;
        }
    }

    /// <summary>
    /// 天神下凡：全方位修复 + 延迟昏迷。
    /// 瞬时：肢体肌肉/表皮+70，技能经验+600，心情+20，阿片+25，血氧=100%，血液粘稠度=0，免疫力+100% 5min。
    /// 持续30s：血容量+0.1L/s，脑组织线性+50，饱食/水分+2/s(上限120)。
    /// 持续60s：中风/纤颤/辐射/毒素/听力/患病/感染/败血症线性降至0，心脏起搏。
    /// 持续20s：体重-0.1kg/s。
    /// 持续3min：体温趋向37°C(±0.2°C/s)。
    /// 延迟10min：精力30s内线性降至0(昏迷)。
    /// </summary>
    private void ApplyGodMode()
    {
        if (_body == null) return;
        // 已猝死（大脑被清零）或已死亡：不再执行天神下凡修复，避免把猝死结果覆盖掉
        if (!_body.alive || _body.brainHealth <= 0f) return;

        // === 瞬时效果 ===
        var limbs = _body.limbs;

        // 1) 肢体肌肉/表皮 +70
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                limb.muscleHealth = Mathf.Min(100f, limb.muscleHealth + 70f);
                limb.skinHealth = Mathf.Min(100f, limb.skinHealth + 70f);
            }
        }

        // 2) 永久技能经验 +600
        SkillEffectHelper.AddExpDirect(_body, SkillEffectHelper.StatSTR, 600f);
        SkillEffectHelper.AddExpDirect(_body, SkillEffectHelper.StatINT, 600f);
        SkillEffectHelper.AddExpDirect(_body, SkillEffectHelper.StatRES, 600f);

        // 3) 心情 +20
        _body.happiness = Mathf.Min(100f, _body.happiness + 20f);

        // 4) 阿片影响 +25
        var pk = _body.GetComponent<Painkillers>();
        if (pk == null) pk = _body.gameObject.AddComponent<Painkillers>();
        pk.opiateAmount += 25f;

        // 5) 血氧 = 100%
        _body.bloodOxygen = 100f;

        // 6) 血液粘稠度 = 0
        _body.bloodViscosity = 0f;

        // 7) 免疫力 +100% 持续 5 分钟
        ImmunityBonusManager.AddBonus(_body, 100f, 300f, _instanceKey);

        // === 记录初始值（用于线性恢复/清除）===
        _godModeElapsed = 0f;
        _godModeBloodVolAcc = 0f;
        _godModeWeightAcc = 0f;
        _godModeBrainInitial = _body.brainHealth;

        _godModeClearInitStroke = _body.strokeAmount;
        _godModeClearInitFibr = _body.fibrillationProgress;
        _godModeClearInitRad = _body.radiationSickness;
        _godModeClearInitToxin = _body.venomTotal;
        _godModeClearInitHearing = _body.hearingLoss;
        _godModeClearInitSick = _body.sicknessAmount;
        _godModeClearInitSepsis = _body.septicShock;

        _godModeClearInitInf = new Dictionary<Limb, float>();
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                _godModeClearInitInf[limb] = limb.infectionAmount;
            }
        }

        _godModeCommaTriggered = false;
        _godModeCommaElapsed = 0f;
        _godModeStaminaInitial = _body.stamina;

        // 记录出血初始值（10s内减少80%）
        _godModeBleedInitHemothorax = _body.hemothorax;
        _godModeBleedInitInternal = _body.internalBleeding;
        _godModeBleedInitLimb = new Dictionary<Limb, float>();
        if (limbs != null)
        {
            foreach (var limb in limbs)
            {
                if (limb == null || limb.dismembered) continue;
                _godModeBleedInitLimb[limb] = limb.bleedAmount;
            }
        }

        // 通知
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.0"));
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.1"));

        Plugin.Log.LogInfo("[Obdolbos] 天神下凡 activated: full restoration + all buffs for 630s, delayed coma at 10min.");
    }

    /// <summary>
    /// 精神抹除：通过原生 mindwipe 液体的 onDrink 回调触发，保留完整的视觉效果（Vignette、音效等）。
    /// 直接设置 mindWipe.active=true 会跳过 MindwipeScript.Start() 中的视觉特效实例化。
    /// </summary>
    private void ApplyMindWipe()
    {
        if (_body == null) return;
        try
        {
            // 通过原生 mindwipe 液体的 onDrink 回调触发精神抹除（服用1ml）
            if (Liquids.Registry.TryGetValue("mindwipe", out var mindwipeLiquid) && mindwipeLiquid.onDrink != null)
            {
                mindwipeLiquid.onDrink.Invoke(1f, _body);
                Plugin.Log.LogInfo("[Obdolbos] Mindwipe triggered via native onDrink callback (1ml).");
            }
            if (_body.mindWipe == null)
            {
                var mindWipe = _body.GetComponent<MindwipeScript>();
                if (mindWipe == null)
                    mindWipe = _body.gameObject.AddComponent<MindwipeScript>();
                mindWipe.body = _body;
                _body.mindWipe = mindWipe;
            }
            Plugin.Log.LogInfo($"[Obdolbos] Mindwipe component={_body.mindWipe.GetInstanceID()}, active={_body.mindWipe.active}.");

            StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.2"), isNegative: true);

            // 隐藏减益：头部和胸部增加70疼痛
            var limbs = _body.limbs;
            if (limbs != null)
            {
                foreach (var limb in limbs)
                {
                    if (limb == null || limb.dismembered) continue;
                    if (limb.isHead || (limb.isVital && !limb.isHead))
                        limb.pain += 70f;
                }
            }

            Plugin.Log.LogInfo("[Obdolbos] Mindwipe triggered. Hidden debuff: +70 pain to head and chest.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Obdolbos] Mindwipe failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 生理恢复：饱食/水分 = 110，心情 +20。
    /// </summary>
    private void ApplyPhysRecovery()
    {
        if (_body == null) return;
        _body.hunger = 110f;
        _body.thirst = 110f;
        _body.happiness = Mathf.Min(100f, _body.happiness + 20f);
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.3"));
        Plugin.Log.LogInfo("[Obdolbos] 生理恢复: hunger/thirst=110, happiness+20.");
    }

    /// <summary>
    /// 脑损伤：脑组织健康 -25。
    /// </summary>
    private void ApplyBrainDamage()
    {
        if (_body == null) return;
        _body.brainHealth = Mathf.Max(0f, _body.brainHealth - 25f);
        KrokMpHealthSyncPatch.MarkLocalBrainChange(_body);
        EffectSyncNetwork.PushClientState();
        CoroutineRunner.Run(TraceBrainDamage(_body));
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.4"), isNegative: true);
        Plugin.Log.LogInfo($"[Obdolbos] 脑损伤: brainHealth -25 (now {_body.brainHealth:F1}).");
    }

    private static IEnumerator TraceBrainDamage(Body body)
    {
        foreach (var delay in new[] { 1f, 4f, 10f })
        {
            yield return new WaitForSeconds(delay);
            if (body == null) yield break;
            Plugin.Log.LogInfo($"[Obdolbos] BrainDamage follow-up: body={body.GetInstanceID()}, brain={body.brainHealth:F2}, client={KrokMpHelper.IsClient}, protected={KrokMpHealthSyncPatch.HasLocalBrainAuthority(body)}.");
        }
    }

    /// <summary>
    /// 猝死：大脑完整度归零。
    /// </summary>
    private void ApplyInstantDeath()
    {
        if (_body == null) return;
        _body.brainHealth = 0f;
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.5"), isNegative: true);
        Plugin.Log.LogInfo("[Obdolbos] 猝死: brainHealth = 0.");
    }

    /// <summary>
    /// 代谢紊乱：每秒 -1 吃喝、-0.1kg 体重、体温 +3°C，持续 30s（在 Update 中处理）。
    /// </summary>
    private void ApplyMetabolicChaos()
    {
        if (_body == null) return;
        Plugin.Log.LogInfo($"[Obdolbos] 代谢紊乱: food/water -1/s, weight -0.1kg/s, temp +3°C (from {_initialTemp:F1}) for 30s.");
    }

    /// <summary>
    /// 战斗兴奋：+20% 移动速度 +20% 跳跃速度（可叠加），持续 20min。
    /// </summary>
    internal void RestorePersistentBonuses()
    {
        _combatStimActive = false;
        if (_replicated || _body == null || !_outcomeApplied || _timer <= 0f) return;
        if (_outcome == Outcome.CombatStim)
        {
            if (MedicalAuthorityService.IsAuthority)
                _body.stimulantMultiplier += CombatStimSpeedBonus;
            _body.jumpSpeed *= 1f + CombatStimJumpBonus;
            _combatStimActive = true;
        }
    }

    private void ApplyCombatStim()
    {
        if (_body == null) return;
        _combatStimActive = true;
        // 移动速度加成（仅本地玩家，可与其他针剂叠加）
        if (MedicalAuthorityService.IsAuthority)
            _body.stimulantMultiplier += CombatStimSpeedBonus;
        // 跳跃速度加成（可叠加）
        _body.jumpSpeed *= (1f + CombatStimJumpBonus);
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.6"));
        Plugin.Log.LogInfo($"[Obdolbos] 战斗兴奋: move speed +{CombatStimSpeedBonus*100f}%, jump speed +{CombatStimJumpBonus*100f}% for {CombatStimDuration}s (stackable).");
    }

    /// <summary>
    /// 放射性污染：辐射 +10Gy、患病 +30、永久智力经验 +600。
    /// </summary>
    private void ApplyRadioactive()
    {
        if (_body == null) return;
        _body.radiationSickness += 33f;   // ≈ 显示 +10Gy（内部单位~3.3:1）
        _body.sicknessAmount += 30f;
        SkillEffectHelper.AddExpDirect(_body, SkillEffectHelper.StatINT, 600f);
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.7"), isNegative: true);
        StimBuffIndicator.ShowOneTimeEffect(_instanceKey, I18n.Tr("obdolbos.ot.8"));
        Plugin.Log.LogInfo($"[Obdolbos] 放射性污染: radiation +10Gy (now {_body.radiationSickness:F1}), sickness +30, INT exp+600 permanent.");
    }

    #endregion

    #region Per-Frame Effects

    private void UpdateActiveEffect()
    {
        if (_body == null) return;

        var desc = GetOutcomeDescriptions(_outcome);
        StimBuffIndicator.ShowBuff(
            _instanceKey,
            GetOutcomeLabel(_outcome),
            TryGetObdolbosIcon(),
            Mathf.Max(0f, _timer),
            GetOutcomeDuration(_outcome),
            GetOutcomeColor(_outcome),
            positiveDescs: desc.Positive,
            negativeDescs: desc.Negative);

        switch (_outcome)
        {
            case Outcome.GodMode:
                TickGodMode();
                break;
            case Outcome.PhysRecovery:
                TickPhysRecovery();
                break;
            case Outcome.MetabolicChaos:
                TickMetabolicChaos();
                break;
            case Outcome.CombatStim:
                // 速度加成为一次性应用，无需每帧操作
                break;
        }
    }

    /// <summary>
    /// 天神下凡 Tick：多阶段持续效果。
    /// 0-30s: 血容量+0.1L/s, 脑组织线性+50, 饱食/水分+2/s(上限120)
    /// 0-60s: 负面效果线性降至0, 心脏起搏
    /// 0-20s: 体重-0.1kg/s
    /// 0-180s: 体温趋向37°C
    /// 600s+: 精力30s内降至0(昏迷)
    /// </summary>
    private void TickGodMode()
    {
        if (_body == null) return;
        // 猝死一旦生效（大脑归零/已死亡），天神下凡的持续修复必须停止，否则会把大脑从 0 加回来覆盖猝死
        if (!_body.alive || _body.brainHealth <= 0f) return;

        float dt = Time.deltaTime;
        float brainHealTime = Mathf.Max(0f, Mathf.Min(dt, 30f - _godModeElapsed));
        _godModeElapsed += dt;

        // === 1. 血容量每秒+0.1L (4.0单位/s) 持续30s ===
        if (_godModeElapsed < 30f)
        {
            _godModeBloodVolAcc += dt;
            while (_godModeBloodVolAcc >= 1f)
            {
                _godModeBloodVolAcc -= 1f;
                _body.bloodVolume = Mathf.Min(100f, _body.bloodVolume + 4f);
            }
        }

        // === 2. 脑组织30s内线性增加50 ===
        if (brainHealTime > 0f)
            _body.brainHealth = Mathf.Min(100f, _body.brainHealth + 50f / 30f * brainHealTime);

        // === 3. 饱食/水分每秒+2(上限120) 持续30s ===
        if (_godModeElapsed < 30f)
        {
            _body.hunger = Mathf.Min(120f, _body.hunger + 2f * dt);
            _body.thirst = Mathf.Min(120f, _body.thirst + 2f * dt);
        }

        // === 4. 负面效果60s内线性降至0 ===
        if (_godModeElapsed < 60f)
        {
            float ratio = 1f - _godModeElapsed / 60f;
            _body.strokeAmount = _godModeClearInitStroke * ratio;
            _body.fibrillationProgress = _godModeClearInitFibr * ratio;
            _body.fibrillationForced = false;
            _body.radiationSickness = _godModeClearInitRad * ratio;
            _body.venomTotal = _godModeClearInitToxin * ratio;
            _body.hearingLoss = _godModeClearInitHearing * ratio;
            _body.sicknessAmount = _godModeClearInitSick * ratio;
            _body.septicShock = _godModeClearInitSepsis * ratio;

            if (_godModeClearInitInf != null)
            {
                foreach (var kvp in _godModeClearInitInf)
                {
                    if (kvp.Key == null || kvp.Key.dismembered) continue;
                    kvp.Key.infectionAmount = kvp.Value * ratio;
                }
            }
        }

        // === 5. 血胸/内/外出血10s内减少80% ===
        if (_godModeElapsed < 10f)
        {
            float bleedRatio = 1f - 0.8f * (_godModeElapsed / 10f); // 1.0 -> 0.2
            _body.hemothorax = _godModeBleedInitHemothorax * bleedRatio;
            _body.internalBleeding = _godModeBleedInitInternal * bleedRatio;
            if (_godModeBleedInitLimb != null)
            {
                foreach (var kvp in _godModeBleedInitLimb)
                {
                    if (kvp.Key == null || kvp.Key.dismembered) continue;
                    kvp.Key.bleedAmount = kvp.Value * bleedRatio;
                }
            }
        }

        // === 6. 心脏起搏：若心脏停搏则起搏 ===
        if (_body.inCardiacArrest)
        {
            _body.fibrillationProgress = 0f;
            _body.fibrillationForced = false;
            _body.heartRate = 72f;
        }

        // === 7. 体重每秒-0.1kg 持续20s ===
        if (_godModeElapsed < 20f)
        {
            _godModeWeightAcc += dt;
            while (_godModeWeightAcc >= 1f)
            {
                _godModeWeightAcc -= 1f;
                _body.weightOffset -= 0.3f;  // 3:1 比例
            }
        }

        // === 8. 体温趋向37°C (±0.2°C/s) 持续3min ===
        if (_godModeElapsed < 180f)
        {
            float diff = 37f - _body.temperature;
            if (Mathf.Abs(diff) > 0.01f)
            {
                float step = Mathf.Sign(diff) * 0.2f * dt;
                if (Mathf.Abs(step) >= Mathf.Abs(diff))
                    _body.temperature = 37f;
                else
                    _body.temperature += step;
            }
        }

        // === 9. 延迟10分钟后精力30s内线性降至0（昏迷）===
        if (_godModeElapsed >= 600f && !_godModeCommaTriggered)
        {
            _godModeCommaTriggered = true;
            _godModeCommaElapsed = 0f;
            _godModeStaminaInitial = _body.stamina;
            Plugin.Log.LogInfo("[Obdolbos] 天神下凡: Delayed coma starting (stamina -> 0 over 30s).");
        }

        if (_godModeCommaTriggered && _godModeCommaElapsed < 30f)
        {
            _godModeCommaElapsed += dt;
            float comaProgress = Mathf.Clamp01(_godModeCommaElapsed / 30f);
            _body.stamina = Mathf.Lerp(_godModeStaminaInitial, 0f, comaProgress);
        }
    }

    /// <summary>
    /// 生理恢复 Tick：无持续效果（一次性恢复在 ApplyPhysRecovery 中完成）。
    /// </summary>
    private void TickPhysRecovery()
    {
        // 生理恢复为一次性效果，无需每帧操作
    }

    /// <summary>
    /// 代谢紊乱 Tick：每秒 -1 吃喝、-0.1kg 体重，渐进升温 +3°C（上限 = 初始体温 + 3）。
    /// </summary>
    private void TickMetabolicChaos()
    {
        _tickAccumulator += Time.deltaTime;
        while (_tickAccumulator >= 1f)
        {
            _tickAccumulator -= 1f;
            _body!.hunger = Mathf.Max(0f, _body.hunger - 1f);
            _body.thirst = Mathf.Max(0f, _body.thirst - 1f);
            _body.weightOffset -= 0.3f; // 3:1 比例，0.3f = -0.1kg 实际
        }

        // 渐进升温：每秒 +0.05°C，上限 = 初始体温 + 3°C
        var maxTemp = _initialTemp + 3f;
        _body!.temperature = Mathf.Min(maxTemp, _body.temperature + 0.05f * Time.deltaTime);
    }

    #endregion

    #region Utility

    private void Cleanup()
    {
        if (_combatStimActive && _body != null)
        {
            // 移除战斗兴奋速度加成
            if (MedicalAuthorityService.IsAuthority)
                _body.stimulantMultiplier = Mathf.Max(0f, _body.stimulantMultiplier - CombatStimSpeedBonus);
            _body.jumpSpeed /= (1f + CombatStimJumpBonus);
            _combatStimActive = false;
        }
        // 清除天神下凡的免疫力加成
        if (_outcome == Outcome.GodMode && _body != null)
        {
            ImmunityBonusManager.ClearBonus(_body, _instanceKey);
        }
        _outcome = Outcome.None;
        _outcomeApplied = false;
        StimBuffIndicator.HideBuff(_instanceKey);
        enabled = false;
    }

    /// <summary>
    /// 为新实例 key 注入图标到 MoodleManager.icons，确保状态栏能正确显示图标。
    /// </summary>
    private static void InjectIconForInstance(string instanceKey)
    {
        var icon = TryGetObdolbosIcon();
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

            var stimKey = $"stim_{instanceKey}";
            if (!icons.ContainsKey(stimKey))
            {
                icons[stimKey] = icon;
                Plugin.Log.LogInfo($"[Obdolbos] Injected icon for instance key '{stimKey}'");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Obdolbos] Failed to inject icon for '{instanceKey}': {ex.Message}");
        }
    }

    private void OnDisable()
    {
        if (_combatStimActive && _body != null)
        {
            if (MedicalAuthorityService.IsAuthority)
                _body.stimulantMultiplier = Mathf.Max(0f, _body.stimulantMultiplier - CombatStimSpeedBonus);
            _body.jumpSpeed /= (1f + CombatStimJumpBonus);
            _combatStimActive = false;
        }
        // 安全清除天神下凡的免疫力加成
        if (_body != null && !string.IsNullOrEmpty(_instanceKey))
        {
            ImmunityBonusManager.ClearBonus(_body, _instanceKey);
        }
    }

    private static string GetOutcomeLabel(Outcome outcome) => outcome switch
    {
        Outcome.GodMode => I18n.Tr("obdolbos.outcome.0"),
        Outcome.MindWipe => I18n.Tr("obdolbos.outcome.1"),
        Outcome.PhysRecovery => I18n.Tr("obdolbos.outcome.2"),
        Outcome.BrainDamage => I18n.Tr("obdolbos.outcome.3"),
        Outcome.InstantDeath => I18n.Tr("obdolbos.outcome.4"),
        Outcome.MetabolicChaos => I18n.Tr("obdolbos.outcome.5"),
        Outcome.CombatStim => I18n.Tr("obdolbos.outcome.6"),
        Outcome.Radioactive => I18n.Tr("obdolbos.outcome.7"),
        _ => I18n.Tr("obdolbos.buff")
    };

    private static (IReadOnlyList<string>? Positive, IReadOnlyList<string>? Negative) GetOutcomeDescriptions(Outcome outcome) => outcome switch
    {
        Outcome.GodMode => (I18n.TrAll("obdolbos.outcome_pos.0"), null as string[]),
        Outcome.MindWipe => (null, null as string[]),
        Outcome.PhysRecovery => (I18n.TrAll("obdolbos.outcome_pos.2"), null as string[]),
        Outcome.BrainDamage => (null, null as string[]),
        Outcome.InstantDeath => (null, null as string[]),
        Outcome.MetabolicChaos => (null, I18n.TrAll("obdolbos.outcome_neg.5.0", "obdolbos.outcome_neg.5.1", "obdolbos.outcome_neg.5.2", "obdolbos.outcome_neg.5.3")),
        Outcome.CombatStim => (I18n.TrAll("obdolbos.outcome_pos.6"), null as string[]),
        Outcome.Radioactive => (null, null as string[]),
        _ => (null as string[], null as string[])
    };

    private static Color GetOutcomeColor(Outcome outcome) => outcome switch
    {
        // 正面效果 → 绿色系
        Outcome.GodMode => new Color(0.2f, 0.9f, 0.4f),
        Outcome.PhysRecovery => new Color(0.3f, 0.8f, 0.5f),
        Outcome.CombatStim => new Color(0.2f, 0.7f, 0.9f),
        // 负面效果 → 红色系
        Outcome.MindWipe => new Color(0.9f, 0.3f, 0.5f),
        Outcome.BrainDamage => new Color(1f, 0.4f, 0.3f),
        Outcome.InstantDeath => new Color(0.8f, 0f, 0f),
        Outcome.MetabolicChaos => new Color(1f, 0.5f, 0.2f),
        Outcome.Radioactive => new Color(0.7f, 0.6f, 0.1f),
        _ => new Color(1f, 0.55f, 0f)
    };

    private static Sprite? _iconSprite;
        private static Sprite? TryGetObdolbosIcon()
    {
        if (_iconSprite != null) return _iconSprite; var method = typeof(ObdolbosItemSystem).GetMethod("TryLoadIcon",
            BindingFlags.Static | BindingFlags.NonPublic);
        return _iconSprite = method?.Invoke(null, null) as Sprite;
    }

    #endregion
}

/// <summary>
/// 修改 Obdolbos 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class ObdolbosHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<ObdolbosItemMarker>();
        if (marker == null) return;
            if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
