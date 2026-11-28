using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// Aquapeps 饮用水净化片。
/// 每片 10 次使用（在配方界面消耗 10% 耐久）。
/// 配方：10% 净化片 + 100ml 地下水 -> 100ml 饮用水。
/// 重量 0.3u（随耐久减少），价值 10。
/// </summary>
public static class AquapepsItemSystem
{
    public const string ItemKey = "aquapeps";
    public const string BaseGameItemId = "bruisekit";

    public const float Weight = 0.3f;
    public const int Value = 10;

    public static string DisplayName => I18n.Tr("aquapeps.name");
    public static string Description => I18n.Tr("aquapeps.desc");

    private static Sprite? _cachedIcon;

    public static bool IsAquapepsRequest(MedicalGrantRequest request)
        => request.ItemKey.Equals(ItemKey, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureSpawnedItem(Item item, MedicalGrantRequest request)
    {
        if (!IsAquapepsRequest(request)) return;

        item.id = ItemKey;
        item.SetCondition(1f);

        var icon = TryLoadIcon();
        if (icon != null)
        {
            var sr = item.gameObject.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                var adjusted = CreateSpriteMatchingBaseSize(icon.texture, sr.sprite, 1f);
                if (adjusted != null)
                {
                    adjusted.name = "aquapeps-icon";
                    sr.sprite = adjusted;
                }
            }
        }

        ResizeColliderToSprite(item);

        Plugin.Log.LogInfo($"[Aquapeps] Configured spawned item (condition={item.condition}).");
    }

    #region Helper Methods

    /// <summary>
    /// 将 AA 包围盒收缩到贴图的实际非透明内容区域。
    /// </summary>
    public static void ResizeColliderToSprite(Item item)
    {
        var sr = item.gameObject.GetComponent<SpriteRenderer>();
        if (sr == null || sr.sprite == null) return;

        var col = item.gameObject.GetComponent<BoxCollider2D>();
        if (col == null) return;

        var tex = sr.sprite.texture;
        int w = tex.width;
        int h = tex.height;

        int minX = w, minY = h, maxX = 0, maxY = 0;
        var pixels = sr.sprite.texture.GetPixels32();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (pixels[y * w + x].a > 10)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (minX > maxX || minY > maxY) return;

        float ppu = sr.sprite.pixelsPerUnit;
        col.size = new Vector2((maxX - minX + 1) / ppu, (maxY - minY + 1) / ppu);
        col.offset = Vector2.zero;
    }

    public static Sprite? TryLoadIcon()
    {
        if (_cachedIcon != null) return _cachedIcon;

        try
        {
            var modPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var iconPath = Path.Combine(modPath ?? ".", "Framework", "Assets", "aquapeps.png");

            if (!File.Exists(iconPath)) return null;

            var tex = new Texture2D(2, 2);
            var bytes = File.ReadAllBytes(iconPath);
            ImageConversion.LoadImage(tex, bytes);

            _cachedIcon = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f), 16f);
            _cachedIcon.name = "aquapeps-icon";
            return _cachedIcon;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[Aquapeps] Failed to load icon: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 以 baseSprite 的 ppu 为基准调整 icon 的 ppu，使显示尺寸与原物品一致。
    /// </summary>
    public static Sprite? CreateSpriteMatchingBaseSize(Texture2D texture, Sprite baseSprite, float sizeMultiplier = 1f)
    {
        if (texture == null || baseSprite == null) return null;
        float ppu = baseSprite.pixelsPerUnit / sizeMultiplier;
        return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f), ppu);
    }

    #endregion
}
