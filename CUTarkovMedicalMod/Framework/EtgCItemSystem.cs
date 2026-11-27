using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// ETG-c 再生兴奋剂系统。
/// 核心机制：在 Item.GlobalItems 注册自定义 ItemInfo，设置 useAction 委托指向自定义方法。
/// 游戏原生 UseItem 系统会自动调用该委托，无需 Harmony 拦截 UseItem。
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

        EnsureRegisteredInItemTable();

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
    /// 在 Item.GlobalItems 注册 etg_c 的 ItemInfo。
    /// 克隆 syringe 的 ItemInfo，设置 useAction 委托指向 EtgUseAction。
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

            if (map.Contains(EtgItemKey))
            {
                // 网络克隆/其它系统可能先创建了 etg_c，但没有 useAction。
                if (map[EtgItemKey] is ItemInfo existing && existing.useAction == null)
                {
                    var repairMethod = typeof(EtgCItemSystem).GetMethod(
                        nameof(EtgUseAction), BindingFlags.Static | BindingFlags.NonPublic);
                    if (repairMethod != null)
                    {
                        existing.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                            typeof(ItemInfo.Use), repairMethod);
                        existing.usable = true;
                        existing.usableOnLimb = false;
                        existing.usableWithLMB = false;
                        Plugin.Log.LogWarning("[ETG-c] Repaired missing useAction on existing ItemInfo.");
                    }
                }
                return true;
            }

            // 克隆 syringe 的 ItemInfo
            ItemInfo? clone = null;
            if (map.Contains(EtgBaseGameItemId))
            {
                var source = map[EtgBaseGameItemId] as ItemInfo;
                clone = CloneItemInfo(source);
            }
            if (clone == null)
                clone = CreateFallbackItemInfo();

            // 覆盖为 ETG-c 配置
            clone.fullName = EtgDisplayName;
            clone.description = EtgDescription;
            clone.category = "ModStim";
            clone.weight = 0.1f;
            clone.value = 29;
            clone.usable = true;
            clone.usableOnLimb = false;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = false;
            clone.tags = MergeTags(clone.tags, "drug,medicine,medical,stim,combine,craft");
            clone.SetTags();

            // 关键：设置 useAction 委托指向我们的自定义方法
            // 游戏原生 UseItem 系统会调用 useAction.Invoke(body, item)
            var useMethod = typeof(EtgCItemSystem).GetMethod(
                nameof(EtgUseAction),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (useMethod != null)
            {
                clone.useAction = (ItemInfo.Use)Delegate.CreateDelegate(
                    typeof(ItemInfo.Use), useMethod);
            }
            clone.useLimbAction = null;

            map[EtgItemKey] = clone;
            Plugin.Log.LogInfo("Registered ETG-c ItemInfo with custom useAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register ETG-c: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// ETG-c 使用效果 — 由游戏原生 UseItem 系统通过 useAction 委托调用。
    /// 签名必须匹配 ItemInfo.Use 委托: void(Body body, Item item)
    /// </summary>
    private static void EtgUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();
        Plugin.Log.LogInfo("ETG-c useAction invoked by game native system.");

        // 激活 60 秒再生效果
        EtgStimEffectController.Attach(body).ActivateOrRefresh();

        // 消耗物品
        try { body.DropItem(item); } catch { }
        UnityEngine.Object.Destroy(item.gameObject);

        Plugin.Log.LogInfo("Applied ETG-c stim effect for 60 seconds.");
    }

    private static ItemInfo CreateFallbackItemInfo()
    {
        var info = new ItemInfo
        {
            fullName = EtgDisplayName,
            description = EtgDescription,
            category = "ModStim",
            usable = true,
            usableOnLimb = false,
            usableWithLMB = false,
            combineable = true,
            destroyAtZeroCondition = true,
            scaleWeightWithCondition = false,
            weight = 0.1f,
            value = 29,
            tags = "drug,medicine,medical,stim,combine,craft",
            rec = new Recognition(13)
        };
        info.SetTags();

        // 设置 useAction 委托
        var useMethod = typeof(EtgCItemSystem).GetMethod(
            nameof(EtgUseAction), BindingFlags.Static | BindingFlags.NonPublic);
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
/// Item.SetupItems postfix — 重新注册 ETG-c（GlobalItems 可能被重建）。
/// </summary>
[HarmonyPatch(typeof(Item), nameof(Item.SetupItems))]
public static class EtgStimRegistryPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        System.Action<System.Func<bool>, string> safeCall = (action, name) =>
        {
            try { action(); }
            catch (System.Exception ex) { Plugin.Log.LogWarning($"[EtgStimRegistry] EnsureRegisteredInItemTable failed for '{name}': {ex.Message}"); }
        };

        safeCall(EtgCItemSystem.EnsureRegisteredInItemTable, "etg_c");
        safeCall(ZagustinItemSystem.EnsureRegisteredInItemTable, "zagustin");
        safeCall(MorphineItemSystem.EnsureRegisteredInItemTable, "morphine");
        safeCall(SJ12ItemSystem.EnsureRegisteredInItemTable, "sj12");
        safeCall(MuleItemSystem.EnsureRegisteredInItemTable, "mule");
        safeCall(PropitalItemSystem.EnsureRegisteredInItemTable, "propital");
        safeCall(PnbItemSystem.EnsureRegisteredInItemTable, "pnb");
        safeCall(Sj1ItemSystem.EnsureRegisteredInItemTable, "sj1");
        safeCall(SJ6ItemSystem.EnsureRegisteredInItemTable, "sj6");
        safeCall(ObdolbosItemSystem.EnsureRegisteredInItemTable, "obdolbos");
        safeCall(Sj9ItemSystem.EnsureRegisteredInItemTable, "sj9");
        safeCall(BluebloodItemSystem.EnsureRegisteredInItemTable, "blueblood");
        safeCall(Xtg12ItemSystem.EnsureRegisteredInItemTable, "xtg12");
        safeCall(MildronateItemSystem.EnsureRegisteredInItemTable, "mildronate");
        safeCall(TwoATwoBTGItemSystem.EnsureRegisteredInItemTable, "2a2btg");
        safeCall(Obdolbos2ItemSystem.EnsureRegisteredInItemTable, "obdolbos2");
        safeCall(R1EItemSystem.EnsureRegisteredInItemTable, "r1e");
        safeCall(TrimadolItemSystem.EnsureRegisteredInItemTable, "trimadol");
        safeCall(InjectorBoxItemSystem.EnsureRegisteredInItemTable, "injectorbox");
        safeCall(AluSplintItemSystem.EnsureRegisteredInItemTable, "alusplint");
        safeCall(TigzresqItemSystem.EnsureRegisteredInItemTable, "tigzresq");
        safeCall(GrizzlyKitItemSystem.EnsureRegisteredInItemTable, "grizzly");
        safeCall(AfakKitItemSystem.EnsureRegisteredInItemTable, "afak");
        safeCall(IfakKitItemSystem.EnsureRegisteredInItemTable, "ifak");
        safeCall(SalewaKitItemSystem.EnsureRegisteredInItemTable, "salewa");
        safeCall(AI2ItemSystem.EnsureRegisteredInItemTable, "ai2");
        safeCall(GoldenStarItemSystem.EnsureRegisteredInItemTable, "goldenstar");
        safeCall(VaselineItemSystem.EnsureRegisteredInItemTable, "vaseline");
        safeCall(LibatineItemSystem.EnsureRegisteredInItemTable, "libatine");
        safeCall(IbuprofenItemSystem.EnsureRegisteredInItemTable, "ibuprofen");
        safeCall(MultiToolItemSystem.EnsureRegisteredInItemTable, "multitool");
        safeCall(CmsKitItemSystem.EnsureRegisteredInItemTable, "cms");
        safeCall(AdrenalineItemSystem.EnsureRegisteredInItemTable, "adrenaline");
        safeCall(ThreeBTGItemSystem.EnsureRegisteredInItemTable, "3btg");
        safeCall(P22ItemSystem.EnsureRegisteredInItemTable, "p22");
        safeCall(H2O2ItemSystem.EnsureRegisteredInItemTable, "h2o2");
        safeCall(MultivitaminItemSystem.EnsureRegisteredInItemTable, "multivitamin");
        safeCall(AquapepsItemSystem.EnsureRegisteredInItemTable, "aquapeps");

        // 热重载/更新后刷新所有已注册物品的名称和描述
        // EnsureRegisteredInItemTable 对已存在的物品会跳过，但名称可能需要刷新
        try
        {
            var globalItemsField = typeof(Item).GetField("GlobalItems",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (globalItemsField != null)
            {
                var map = globalItemsField.GetValue(null) as System.Collections.IDictionary;
                if (map != null)
                {
                    // 遍历 MedicalCatalog 中所有物品，刷新自定义物品的名称/描述
                    // 跳过原版物品：原版物品的 GameItemId == Key（如 "medkit"/"medkit"），
                    // 自定义物品的 GameItemId != Key（如 "etg_c"/"syringe"），原版物品没有 mod 翻译。
                    foreach (var def in MedicalCatalog.DefaultItems)
                    {
                        if (!map.Contains(def.Key)) continue;
                        // 原版物品：跳过，保留游戏的原始本地化名称
                        if (def.GameItemId == def.Key) continue;
                        var info = map[def.Key] as ItemInfo;
                        if (info == null) continue;
                        var name = I18n.Tr(def.Key + ".name");
                        var desc = I18n.Tr(def.Key + ".desc");
                        if (!string.IsNullOrEmpty(name)) info.fullName = name;
                        if (!string.IsNullOrEmpty(desc)) info.description = desc;
                    }
                    Plugin.Log.LogInfo("[EtgStimRegistry] Refreshed names/descriptions for all registered items.");
                }
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[EtgStimRegistry] Failed to refresh names: {ex.Message}");
        }

        // 原版 + 自定义物品统一写入器官负担明细（在 CUCoreLib 浅拷贝前）。
        try { OrganBurdenRules.DescribeAll(); }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[OrganBurden] DescribeAll failed: {ex.Message}"); }

        Plugin.Log.LogInfo("[EtgStimRegistry] Item.SetupItems Postfix complete. Calling OnItemsSetup...");

        // 通知 CUCoreLib 集成模式物品已注册到 GlobalItems
        try { Plugin.IntegrationMode?.OnItemsSetup(); }
        catch (System.Exception ex) { Plugin.Log.LogError($"[EtgStimRegistry] OnItemsSetup threw: {ex}"); }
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
public sealed class EtgStimEffectController : MonoBehaviour
{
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
