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

    private const float WorldPpu = 8f;      // CUCoreLib AssetLoader.PPU_WORLD
    private const float ReferencePixels = 16f;

    /// <summary>按 PNG 宽高反算 PPU，使不同像素尺寸的图标在世界里大小一致。</summary>
    private static float ResolveIconPpu(string fileName)
    {
        try
        {
            var dir = Path.GetDirectoryName(typeof(MedicalAssets).Assembly.Location) ?? "";
            var path = Path.Combine(dir, "Framework", "Assets", fileName);
            if (!File.Exists(path)) return WorldPpu;

            var header = new byte[24];
            using (var fs = File.OpenRead(path))
                if (fs.Read(header, 0, header.Length) < header.Length) return WorldPpu;

            // PNG: 8B signature + 4B length + 4B "IHDR" + 4B width + 4B height
            if (header[0] != 0x89 || header[1] != 0x50 || header[2] != 0x4E || header[3] != 0x47)
                return WorldPpu;   // webp 等保持官方默认

            int w = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            int h = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            int maxDim = Math.Max(w, h);
            if (maxDim <= 0) return WorldPpu;
            return WorldPpu * maxDim / ReferencePixels;
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalAssets] PPU probe for '{fileName}' failed: {ex.Message}");
            return WorldPpu;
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
