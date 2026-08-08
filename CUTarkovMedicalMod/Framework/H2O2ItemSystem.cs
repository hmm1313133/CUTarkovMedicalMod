using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 过氧化氢溶液（双氧水）系统。
/// 耐久消耗，每次使用消耗 1/5 耐久（5 次）。
/// 效果：对肢体使用，消毒 8 分钟，疼痛随皮肤完整度降低而增加（最低1最高90）。
/// </summary>
public static class H2O2ItemSystem
{
    public const string ItemKey = "h2o2";
    public const string BaseGameItemId = "bruisekit";

    public static string DisplayName => I18n.Tr("h2o2.name");
    public static string Description => I18n.Tr("h2o2.desc");

    private const int MaxUses = 5;
    private const float DurabilityCostPerUse = 1f / MaxUses;
    private const float DisinfectDuration = 480f; // 消毒 8 分钟

    private static Sprite? _cachedIcon;

    public static bool IsH2O2Request(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsH2O2Request(request)) return;

        EnsureRegisteredInItemTable();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<H2O2ItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<H2O2ItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                // 保持 AdjustIconToWorldSize 调整后的 ppu（sr.sprite 已是调整后的 icon）
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite, 1f);
                if (adjusted != null)
                {
                    adjusted.name = "h2o2-icon";
                    sr.sprite = adjusted;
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

        Plugin.Log.LogInfo($"[H2O2] Configured spawned item '{ItemKey}' (condition={item.condition}).");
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
            clone.weight = 0.4f;
            clone.value = 14;
            clone.usable = false;
            clone.usableOnLimb = true;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = true;
            clone.tags = MergeTags(clone.tags, "drug,medicine,medical,combine,craft");
            clone.SetTags();

            clone.useAction = null;
            clone.useLimbAction = H2O2UseLimbAction;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered H2O2 ItemInfo with custom useLimbAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register H2O2: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 对肢体使用双氧水：直接应用效果并消耗耐久。
    /// </summary>
    private static void H2O2UseLimbAction(Limb limb, Item item)
    {
        try
        {
            if (limb == null) return;

            // 耐久耗尽则不再生效（防止浮点精度导致第 6 次使用）
            if (item.condition <= 0f) return;

            // 1) 消毒 8 分钟
            limb.SetDisinfect(DisinfectDuration);

            // 2) 疼痛随皮肤完整度降低而增加（skinHealth 100→疼痛1, 0→疼痛90）
            float skinIntegrity = Mathf.Clamp01(limb.skinHealth / 100f);
            float painAmount = Mathf.Lerp(90f, 1f, skinIntegrity);
            limb.pain = Mathf.Min(100f, limb.pain + painAmount);

            // 3) 消耗耐久（浮点精度修正：残余值极小时归零，确保 destroyAtZeroCondition 触发）
            item.condition = Mathf.Max(0f, item.condition - DurabilityCostPerUse);
            if (item.condition < 0.001f) item.condition = 0f;

            Plugin.Log.LogInfo($"[H2O2] Applied to limb {limb.name} (condition={item.condition}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[H2O2] Failed to apply: {ex.Message}");
        }
    }

    #region Helper Methods

    private static ItemInfo CreateFallbackItemInfo()
    {
        var info = new ItemInfo
        {
            fullName = DisplayName,
            description = Description,
            category = "ModStim",
            usable = false,
            usableOnLimb = true,
            usableWithLMB = false,
            combineable = true,
            destroyAtZeroCondition = true,
            scaleWeightWithCondition = true,
            weight = 0.4f,
            value = 14,
            tags = "drug,medicine,medical,combine,craft",
            useLimbAction = H2O2UseLimbAction,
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
            rec = new Recognition(8),
            qualities = source.qualities,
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

    #endregion

    #region Icon

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "h2o2.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "h2o2.webp");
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
            _cachedIcon.name = "h2o2-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load H2O2 icon: {ex.Message}");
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

    public static Sprite? TryGetH2O2Icon() => TryLoadIcon();

    #endregion
}

/// <summary>
/// H2O2 物品标记组件。
/// </summary>
public sealed class H2O2ItemMarker : MonoBehaviour
{
    public string itemKey = H2O2ItemSystem.ItemKey;
    public string displayName = H2O2ItemSystem.DisplayName;
    public string description = H2O2ItemSystem.Description;
}

/// <summary>
/// 修改 H2O2 物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class H2O2HoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<H2O2ItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
