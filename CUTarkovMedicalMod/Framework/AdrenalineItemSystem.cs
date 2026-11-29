using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 肾上腺素注射器系统。
/// 效果：相当于注射 20ml 肾上腺素液体 + 10ml oxyline 液体（非食用，直接入血）。
/// 即时效果，无持续时间。状态栏显示一次性肾上腺素注射。
/// </summary>
public static class AdrenalineItemSystem
{
    public const string ItemKey = "adrenaline";
    public const string BaseGameItemId = "syringe";

    public static string DisplayName => I18n.Tr("adrenaline.name");
    public static string Description => I18n.Tr("adrenaline.desc");

    private const float AdrenalineAmount = 20f;    // 20ml 肾上腺素
    private const float OxylineAmount = 10f;       // 10ml oxyline（提升血氧）

    private static Sprite? _cachedIcon;

    public static bool IsAdrenalineRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 配置发放的肾上腺素物品实例。
    /// </summary>
    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsAdrenalineRequest(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<AdrenalineItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<AdrenalineItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite);
                if (adjusted != null)
                {
                    adjusted.name = "adrenaline-icon";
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
    /// 肾上腺素使用效果：注射 20ml 肾上腺素液体 + 10ml oxyline 液体（直接入血，非食用）。
    /// 通过游戏原生 Liquids.Registry 查找液体并调用 onHealthUse 回调。
    /// </summary>
    [MedicalUse("adrenaline")]
    private static void AdrenalineUseAction(Body body, Item item)
    {
        if (!KrokMpHelper.ShouldApplyUseEffect(body, item)) return;

        InjectorSound.Play();

        // 注入 20ml 肾上腺素液体（游戏原生 ID 为 epinephrine）+ 10ml oxyline
        InjectLiquid(body, "epinephrine", AdrenalineAmount);
        InjectLiquid(body, "oxyline", OxylineAmount);

        // 显示一次性提示（不显示持续buff）
        StimBuffIndicator.ShowOneTimeEffect(ItemKey, I18n.Tr("adrenaline.ot.0"));

        try { body.DropItem(item); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
        UnityEngine.Object.Destroy(item.gameObject);
    }

    /// <summary>
    /// 通过游戏原生 Liquids.Registry 查找液体并调用 onHealthUse 回调（注射路径）。
    /// onHealthUse(float ml, Limb limb) -- 需要指定肢体。
    /// </summary>
    private static bool InjectLiquid(Body body, string liquidId, float amount)
    {
        try
        {
            var registry = Liquids.Registry;

            if (!registry.TryGetValue(liquidId, out var liquidType))
            {
                Plugin.Log.LogWarning($"[Adrenaline] Liquid '{liquidId}' not found in Liquids.Registry.");
                return false;
            }

            if (liquidType.onHealthUse == null)
            {
                Plugin.Log.LogWarning($"[Adrenaline] Liquid '{liquidId}' has null onHealthUse callback.");
                return false;
            }

            // 查找一个可用的肢体（第一个非断肢）
            Limb? targetLimb = null;
            if (body.limbs != null)
            {
                foreach (var limb in body.limbs)
                {
                    if (limb != null && !limb.dismembered)
                    {
                        targetLimb = limb;
                        break;
                    }
                }
            }
            if (targetLimb == null)
            {
                Plugin.Log.LogWarning($"[Adrenaline] No usable limb found for injection.");
                return false;
            }

            liquidType.onHealthUse.Invoke(amount, targetLimb);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Adrenaline] Failed to inject liquid '{liquidId}': {ex.Message}");
            return false;
        }
    }

    #region Helper Methods

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            string[] candidates = { "adrenaline.png", "adrenaline.webp" };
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
            _cachedIcon.name = "adrenaline-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load Adrenaline icon: {ex.Message}");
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
/// 肾上腺素物品标记组件。
/// </summary>
public sealed class AdrenalineItemMarker : MonoBehaviour
{
    public string itemKey = AdrenalineItemSystem.ItemKey;
    public string displayName = AdrenalineItemSystem.DisplayName;
    public string description = AdrenalineItemSystem.Description;
}

/// <summary>
/// 修改肾上腺素物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class AdrenalineHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<AdrenalineItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}
