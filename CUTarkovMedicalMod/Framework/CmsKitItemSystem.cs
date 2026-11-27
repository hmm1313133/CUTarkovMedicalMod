using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// CMS 手术包系统。
/// 使用 useLimbAction 在肢体上自动检测并触发原版 minigame：
/// - 有弹片 → ShrapnelMinigame（镊子模式）
/// - 脱臼   → DislocationMinigame（扳手模式）
/// - 骨折   → 直接加速骨折恢复（无需 minigame）
/// 每次 minigame 结束后消耗耐久。
/// </summary>
public static class CmsKitItemSystem
{
    public const string ItemKey = "cms";
    public const string BaseGameItemId = "bruisekit";

    public static string DisplayName => I18n.Tr("cms.name");
    public static string Description => I18n.Tr("cms.desc");


    private static Sprite? _cachedIcon;

    public static bool IsCmsRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsCmsRequest(request)) return;

        EnsureRegisteredInItemTable();
        InjectMoodleIcon();

        item.id = ItemKey;
        item.SetCondition(1f);

        var marker = item.gameObject.GetComponent<CmsItemMarker>();
        if (marker == null)
            marker = item.gameObject.AddComponent<CmsItemMarker>();

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.GetComponent<SpriteRenderer>();
            if (sr != null && sr.sprite != null)
            {
                var baseSpr = sr.sprite;
                var basePpu = baseSpr.pixelsPerUnit > 0f ? baseSpr.pixelsPerUnit : 32f;
                // 缩放至 0.8 倍，保持图标自身长宽比
                int targetW = Mathf.RoundToInt(icon.texture.width * 0.8f);
                int targetH = Mathf.RoundToInt(icon.texture.height * 0.8f);
                var scaledTex = StretchTextureToSize(icon.texture, targetW, targetH);
                AddOutline(scaledTex, new Color32(30, 30, 35, 180), 1);
                // 使用基础预制体的 PPU 保持世界尺寸一致
                var scaledSprite = Sprite.Create(scaledTex,
                    new Rect(0, 0, scaledTex.width, scaledTex.height),
                    new Vector2(0.5f, 0.5f), basePpu);
                scaledSprite.name = "cms-icon";
                sr.sprite = scaledSprite;
            }
            else if (sr != null)
            {
                sr.sprite = icon;
            }
        }

        // 调整碰撞箱以匹配新贴图大小
        ResizeColliderToSprite(item);

        // 禁止在物品栏使用（仅可对肢体使用）- CUCoreLib 从 bruisekit 模板克隆时继承 usable=true，需覆盖
        if (item.Stats != null)
        {
            item.Stats.usable = false;
            item.Stats.usableOnLimb = true;
            item.Stats.usableWithLMB = false;
        }

        Plugin.Log.LogInfo($"[CMS] Configured spawned item '{ItemKey}'.");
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
            clone.category = "medical";
            clone.weight = 0.5f;
            clone.value = 12;
            clone.usable = true;          // 让径向菜单"使用"可用
            clone.usableOnLimb = true;
            clone.usableWithLMB = false;
            clone.combineable = true;
            clone.destroyAtZeroCondition = true;
            clone.scaleWeightWithCondition = false;
            clone.tags = MergeTags(clone.tags, "medicine,medical,surgery,combine,craft");
            clone.SetTags();

            clone.useAction = CmsUseAction;      // 径向菜单里"使用"也能开菜单
            clone.useLimbAction = CmsLimbAction;

            map[ItemKey] = clone;
            Plugin.Log.LogInfo("Registered CMS ItemInfo with custom useLimbAction delegate.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to register CMS: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 肢体使用 — 自动检测肢体状态，触发对应的原版 minigame。
    /// </summary>
    private static void CmsLimbAction(Limb limb, Item item)
    {
        try
        {
            if (limb.dismembered)
            {
                PlayerCamera.main?.DoAlert(I18n.Tr("cms.alert.dismembered"), true);
                return;
            }

            bool mp = ProsthesisInstallBridge.IsMultiplayerRunning();
            bool localHealer = ProsthesisInstallBridge.IsLocalHealer();
            var cur = MinigameBase.main != null ? MinigameBase.main.currentMinigame : null;
            Plugin.Log.LogInfo($"[CMS] LimbAction abdomen={limb.isAbdomen} dismembered={limb.dismembered} mp={mp} localHealer={localHealer} currentMinigame={(cur != null ? cur.GetType().Name : "none")}");

            // 多人：服务器端只执行转发后的 useLimbAction，不重复打开菜单
            if (mp && !localHealer)
            {
                Plugin.Log.LogInfo("[CMS] skip surgery menu: not local healer.");
                return;
            }

            MinigameBase.main.StartMinigame(new SurgeryMenuMinigame(limb, item, true), item);
            var now = MinigameBase.main.currentMinigame;
            Plugin.Log.LogInfo($"[CMS] StartMinigame -> currentMinigame={(now != null ? now.GetType().Name : "none")}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[CMS] Failed to open surgery menu: {ex.Message}");
        }
    }


    /// <summary>径向菜单"使用"：对当前选中的肢体（没有就腹部）开手术菜单。</summary>
    private static void CmsUseAction(Body body, Item item)
    {
        try
        {
            var limb = PlayerCamera.main != null ? PlayerCamera.main.selectedLimb : null;
            if (limb == null || limb.body != body || limb.dismembered)
            {
                limb = null;
                if (body != null && body.limbs != null)
                {
                    foreach (var l in body.limbs)
                    {
                        if (l != null && l.isAbdomen) { limb = l; break; }
                    }
                }
            }
            if (limb == null) return;
            Plugin.Log.LogInfo($"[CMS] useAction -> {limb.fullName} abdomen={limb.isAbdomen}");
            CmsLimbAction(limb, item);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[CMS] useAction failed: {ex.Message}");
        }
    }

    #region Helper Methods

    private static ItemInfo CreateFallbackItemInfo()
    {
        var info = new ItemInfo
        {
            fullName = DisplayName,
            description = Description,
            category = "medical",
            usable = false,
            usableOnLimb = true,
            usableWithLMB = false,
            combineable = true,
            destroyAtZeroCondition = true,
            scaleWeightWithCondition = false,
            weight = 0.5f,
            value = 12,
            tags = "medicine,medical,surgery,combine,craft",
            useLimbAction = CmsLimbAction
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
            rec = new Recognition(6),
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

    #endregion

    #region Icon

    internal static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Paths.PluginPath;
            var assetDir = Path.Combine(assemblyDir, "Framework", "Assets");
            var iconPath = Path.Combine(assetDir, "cms.png");
            if (!File.Exists(iconPath))
            {
                iconPath = Path.Combine(assetDir, "cms.webp");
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
            _cachedIcon.name = "cms-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load CMS icon: {ex.Message}");
            return null;
        }
    }

    private static void ResizeColliderToSprite(Item item)
    {
        var sr = item.GetComponent<SpriteRenderer>();
        if (sr == null || sr.sprite == null) return;
        var col = item.GetComponent<BoxCollider2D>();
        if (col == null) col = item.gameObject.AddComponent<BoxCollider2D>();
        var bounds = sr.sprite.bounds;
        col.size = new Vector2(bounds.size.x, bounds.size.y);
        col.offset = Vector2.zero;
    }

    private static Texture2D StretchTextureToSize(Texture2D source, int targetW, int targetH)
    {
        var result = new Texture2D(targetW, targetH, TextureFormat.RGBA32, false);
        result.filterMode = FilterMode.Point;
        result.wrapMode = TextureWrapMode.Clamp;

        var sourcePixels = source.GetPixels32();
        var newPixels = new Color32[targetW * targetH];

        for (int y = 0; y < targetH; y++)
        {
            for (int x = 0; x < targetW; x++)
            {
                int srcX = (x * source.width) / targetW;
                int srcY = (y * source.height) / targetH;
                newPixels[y * targetW + x] = sourcePixels[srcY * source.width + srcX];
            }
        }

        result.SetPixels32(newPixels);
        result.Apply();
        return result;
    }

    private static void AddOutline(Texture2D tex, Color32 outlineColor, int thickness)
    {
        int w = tex.width;
        int h = tex.height;
        var pixels = tex.GetPixels32();

        for (int t = 0; t < thickness; t++)
        {
            var copy = (Color32[])pixels.Clone();
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int idx = y * w + x;
                    if (pixels[idx].a > 0) continue;

                    bool hasNeighbor = false;
                    if (x > 0 && copy[idx - 1].a > 0) hasNeighbor = true;
                    if (x < w - 1 && copy[idx + 1].a > 0) hasNeighbor = true;
                    if (y > 0 && copy[idx - w].a > 0) hasNeighbor = true;
                    if (y < h - 1 && copy[idx + w].a > 0) hasNeighbor = true;

                    if (hasNeighbor)
                        pixels[idx] = outlineColor;
                }
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
    }

    public static Sprite? TryGetCmsIcon() => TryLoadIcon();

    private static void InjectMoodleIcon()
    {
        var icon = TryGetCmsIcon();
        if (icon == null) return;

        try
        {
            var manager = MoodleManager.main;
            if (manager == null) return;

            var iconsField = typeof(MoodleManager).GetField("icons",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (iconsField == null) return;

            var icons = iconsField.GetValue(manager) as System.Collections.Generic.Dictionary<string, Sprite>;
            if (icons == null) return;

            if (!icons.ContainsKey(ItemKey))
                icons[ItemKey] = icon;
        }
        catch { }
    }

    #endregion
}

/// <summary>
/// CMS 手术包物品标记组件。
/// </summary>
public sealed class CmsItemMarker : MonoBehaviour
{
    public string itemKey = CmsKitItemSystem.ItemKey;
    public string displayName = CmsKitItemSystem.DisplayName;
    public string description = CmsKitItemSystem.Description;
}

/// <summary>
/// 修改 CMS 手术包物品悬浮提示。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
public static class CmsHoverPatch
{
    [HarmonyPostfix]
    public static void Postfix(Item item, ref ValueTuple<string, string> __result)
    {
        if (item == null) return;

        var marker = item.GetComponent<CmsItemMarker>();
        if (marker == null) return;
        if (item.Stats?.rec == null || !item.Stats.rec.recognizable) return;

        __result.Item1 = marker.displayName;
        HoverDescriptionHelper.StripEffectsWhenNotExpanded(ref __result);
    }
}


