using System;
using System.IO;
using BepInEx;
using CUCoreLib.Helpers;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 图标/音频统一走 CUCoreLib AssetLoader（带缓存、插件目录相对路径、PPU 参数），
/// 取代 38 个 ItemSystem 各自的 File.ReadAllBytes → Texture2D → Sprite.Create
/// 与 MedAudioCache 的自研预加载。
/// </summary>
public static class MedicalAssets
{
    private static BaseUnityPlugin _plugin = null!;

    public static void Initialize(BaseUnityPlugin plugin) => _plugin = plugin;

    public static Sprite? GetIcon(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var id = "cutarkovmedical.icon." + fileName;
        var cached = AssetLoader.GetCachedSprite(id);
        if (cached != null) return cached;
        try
        {
            // 图标 PNG 像素尺寸并不统一（多数 16x16，但 grizzlykit_icon 64x64、
            // multitool 59x22、cms 32x16…）。统一用 8 PPU 会让大图图标变 4~8 倍大。
            // 旧版 AdjustIconToWorldSize 会按模板尺寸归一化，这里按像素尺寸反算 PPU，
            // 把所有图标统一到约 2 个世界单位（16px / 8 PPU）。
            var ppu = ResolveIconPpu(fileName);
            var sprite = AssetLoader.LoadSpriteFromPluginFolder(
                _plugin, "Framework/Assets/" + fileName, ppu);
            if (sprite != null) AssetLoader.CacheSprite(id, sprite);
            else Plugin.Log.LogWarning($"[MedicalAssets] failed to load icon '{fileName}'.");
            return sprite;
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] icon '{fileName}' threw: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 按固定 PPU 加载的贴图（肢体上的夹板贴图、buff 图标等），不做图标尺寸归一化。
    /// 统一走 CUCoreLib AssetLoader 缓存，取代各物品文件里的 File.ReadAllBytes + Sprite.Create。
    /// </summary>
    public static Sprite? GetSprite(string fileName, float ppu)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var id = $"cutarkovmedical.sprite.{fileName}@{ppu}";
        var cached = AssetLoader.GetCachedSprite(id);
        if (cached != null) return cached;
        try
        {
            var sprite = AssetLoader.LoadSpriteFromPluginFolder(_plugin, "Framework/Assets/" + fileName, ppu);
            if (sprite != null)
            {
                sprite.name = "cutarkovmedical-" + Path.GetFileNameWithoutExtension(fileName);
                AssetLoader.CacheSprite(id, sprite);
            }
            else Plugin.Log.LogWarning($"[MedicalAssets] failed to load sprite '{fileName}'.");
            return sprite;
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] sprite '{fileName}' threw: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 与原版预制体贴图同样大小的世界图标（v0.5 针剂的做法）。只用于针剂：v0.6 把所有图标统一成 2 个世界单位，
    /// 针剂因此比 v0.5 大很多（实机反馈）。读取底图失败时回退到 <see cref="GetIcon"/>。
    /// </summary>
    public static Sprite? GetIconMatchingPrefab(string fileName, string prefabName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var id = $"cutarkovmedical.icon.{fileName}@{prefabName}";
        var cached = AssetLoader.GetCachedSprite(id);
        if (cached != null) return cached;
        try
        {
            var baseSprite = Resources.Load<GameObject>(prefabName)?.GetComponent<SpriteRenderer>()?.sprite;
            var header = ReadPngHeader(fileName);
            if (baseSprite != null && header != null && MedicalIconSizing.TryReadPngSize(header, out var w, out var h))
            {
                var rect = baseSprite.rect;
                var ppu = MedicalIconSizing.MatchBasePpu(w, h, rect.width, rect.height, baseSprite.pixelsPerUnit);
                if (!float.IsNaN(ppu))
                {
                    var sprite = AssetLoader.LoadSpriteFromPluginFolder(_plugin, "Framework/Assets/" + fileName, ppu);
                    if (sprite != null)
                    {
                        AssetLoader.CacheSprite(id, sprite);
                        return sprite;
                    }
                }
            }
            Plugin.Log.LogWarning($"[MedicalAssets] cannot match '{fileName}' to prefab '{prefabName}'; using the default size.");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] prefab-matched icon '{fileName}' threw: {ex.Message}");
        }
        return GetIcon(fileName);
    }

    private static byte[]? ReadPngHeader(string fileName)
    {
        var dir = Path.GetDirectoryName(typeof(MedicalAssets).Assembly.Location) ?? "";
        var path = Path.Combine(dir, "Framework", "Assets", fileName);
        if (!File.Exists(path)) return null;
        var header = new byte[24];
        using var fs = File.OpenRead(path);
        return fs.Read(header, 0, header.Length) < header.Length ? null : header;
    }

    /// <summary>按 PNG 宽高反算 PPU，使不同像素尺寸的图标在世界里大小一致。</summary>
    private static float ResolveIconPpu(string fileName)
    {
        try
        {
            var dir = Path.GetDirectoryName(typeof(MedicalAssets).Assembly.Location) ?? "";
            var path = Path.Combine(dir, "Framework", "Assets", fileName);
            if (!File.Exists(path)) return MedicalIconSizing.WorldPpu;

            var header = new byte[24];
            using (var fs = File.OpenRead(path))
                if (fs.Read(header, 0, header.Length) < header.Length)
                    return MedicalIconSizing.WorldPpu;

            return MedicalIconSizing.ResolvePpu(header);
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] PPU probe for '{fileName}' failed: {ex.Message}");
            return MedicalIconSizing.WorldPpu;
        }
    }

    public static AudioClip? GetAudio(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var id = "cutarkovmedical.audio." + fileName;
        var cached = AssetLoader.GetCachedAudioClip(id);
        if (cached != null) return cached;
        try
        {
            var clip = AssetLoader.LoadAudioFromPluginFolder(
                _plugin, "Framework/Assets/" + fileName);
            if (clip != null) AssetLoader.CacheAudioClip(id, clip);
            else Plugin.Log.LogWarning($"[MedicalAssets] failed to load audio '{fileName}'.");
            return clip;
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] audio '{fileName}' threw: {ex.Message}");
            return null;
        }
    }
}
