using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using CUTarkovMedicalMod.Core;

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

    /// <summary>
    /// 肢体使用 — 自动检测肢体状态，触发对应的原版 minigame。
    /// </summary>
    [MedicalUse("cms", onLimb: true)]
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
            var cur = MinigameBase.main != null ? MinigameBase.main.currentMinigame : null;
            Plugin.Log.LogInfo($"[CMS] LimbAction abdomen={limb.isAbdomen} dismembered={limb.dismembered} mp={mp} authority={MedicalExecution.IsAuthority} currentMinigame={(cur != null ? cur.GetType().Name : "none")}");

            // v0.5.x：移除旧的 "mp && !localHealer" 守卫。它依赖 Together 私有字段
            // 反射（last_wounditem_user），在 5.5.5 下客户端恒为 False，客户端因此
            // 完全打不开手术菜单。新架构是「主机唯一权威 + 客户端发意图」，菜单在
            // 调用端打开，结算统一由 MedicalSync 交给主机，不再用该反射开关去重。
            if (MinigameBase.main == null)
            {
                Plugin.Log.LogWarning("[CMS] MinigameBase.main is null; cannot open surgery menu.");
                return;
            }

            try
            {
                MinigameBase.main.StartMinigame(new SurgeryMenuMinigame(limb, item, true), item);
            }
            catch (System.Collections.Generic.KeyNotFoundException ex)
            {
                // 根因：Together 5.5.5 的 MinigameMPManager.GetMinigameTypeId(Type)
                // 用 TwoWayDictionary<Type,byte> 索引自定义 Minigame 类型（Awake 时
                // 生成类型快照），未列入快照的类型会抛 KeyNotFound；此时 UI 其实
                // 已由 Start() 创建，因此按「已创建」兜底而不是当作失败。
                // Start() 已执行且 currentMinigame 已设置，UI 实际已创建，不应视为失败。
                Plugin.Log.LogWarning($"[CMS] StartMinigame KeyNotFound (menu already created): {ex}");
                if (MinigameBase.main.currentMinigame == null) throw;
            }
            var now = MinigameBase.main.currentMinigame;
            Plugin.Log.LogInfo($"[CMS] StartMinigame -> currentMinigame={(now != null ? now.GetType().Name : "none")}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[CMS] Failed to open surgery menu: {ex}");
        }
    }

    /// <summary>径向菜单"使用"：对当前选中的肢体（没有就腹部）开手术菜单。</summary>
    [MedicalUse("cms")]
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
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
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

