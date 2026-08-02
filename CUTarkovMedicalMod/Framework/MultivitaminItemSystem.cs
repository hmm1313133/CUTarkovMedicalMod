using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// OLOLO 瓶装复合维生素系统。
/// 耐久消耗，每次使用消耗 1/6 耐久（6 次）。
/// 效果：饱食度 +2，免疫力 +40（通过 ImmunityBonusManager，参照抗生素逻辑）。
/// </summary>
public static class MultivitaminItemSystem
{
    public const string ItemKey = "multivitamin";
    public const string BaseGameItemId = "bruisekit";

    public static string DisplayName => I18n.Tr("multivitamin.name");
    public static string Description => I18n.Tr("multivitamin.desc");

    private const int MaxUses = 6;
    private const float DurabilityCostPerUse = 1f / MaxUses;
    private const float HungerAmount = 2f;       // 饱食度 +2
    private const float ImmunityBonus = 40f;     // 免疫力 +40
    private const float ImmunityDuration = 300f; // 持续 5 分钟

    private static Sprite? _cachedIcon;

    public static bool IsMultivitaminRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsMultivitaminRequest(request)) return;

        EnsureRegisteredInItemTable();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<MultivitaminItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<MultivitaminItemMarker>();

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
                    adjusted.name = "multivitamin-icon";
                    sr.sprite = adjusted;
                }
            }
        }

        Plugin.Log.LogInfo($"[Multivitamin] Configured spawned item '{ItemKey}' (condition={item.condition}).");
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
            clone.weight = 0.3f;
            clone.value = 10;
            clone.usable = true;
            clone.usableOnLimb = false;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = true;
            clone.tags = MergeTags(clone.tags, "food,drug,medicine,medical,combine,craft");
            clone.SetTags();

            clone.useAction = MultivitaminUseAction;
            clone.useLimbAction = null;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered Multivitamin ItemInfo with custom useAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register Multivitamin: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 使用复合维生素：直接应用效果并消耗耐久。
    /// </summary>
    private static void MultivitaminUseAction(Body body, Item item)
    {
        try
        {
            if (body == null) return;
            if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

            // 1) 饱食度 +2
            body.hunger = Mathf.Min(120f, body.hunger + HungerAmount);

            // 2) 免疫力 +40（参照抗生素逻辑，通过 ImmunityBonusManager）
            ImmunityBonusManager.AddBonus(body, ImmunityBonus, ImmunityDuration, ItemKey);

            // 3) 消耗耐久
            item.condition = Mathf.Max(0f, item.condition - DurabilityCostPerUse);

            Plugin.Log.LogInfo($"[Multivitamin] Used {ItemKey} (condition={item.condition}).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Multivitamin] Failed to use: {ex.Message}");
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
            usable = true,
            usableOnLimb = false,
            usableWithLMB = false,
            combineable = true,
            destroyAtZeroCondition = true,
            scaleWeightWithCondition = true,
            weight = 0.3f,
            value = 8,
            tags = "food,drug,medicine,medical,combine,craft",
            useAction = MultivitaminUseAction,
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
            var iconPath = Path.Combine(assetDir, "multivitamin.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "multivitamin.webp");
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
            _cachedIcon.name = "multivitamin-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Multivitamin icon: {ex.Message}");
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

    public static Sprite? TryGetMultivitaminIcon() => TryLoadIcon();

    #endregion
}

/// <summary>
/// 多维生素物品标记组件。
/// </summary>
public sealed class MultivitaminItemMarker : MonoBehaviour
{
    public string itemKey = MultivitaminItemSystem.ItemKey;
    public string displayName = MultivitaminItemSystem.DisplayName;
    public string description = MultivitaminItemSystem.Description;
}

/// <summary>
/// 修改多维生素物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class MultivitaminHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<MultivitaminItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
