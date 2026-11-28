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
            var sprite = AssetLoader.LoadSpriteFromPluginFolder(
                _plugin, "Framework/Assets/" + fileName, 8f);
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
