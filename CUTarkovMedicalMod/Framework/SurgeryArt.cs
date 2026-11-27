using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 手术小游戏（菜单 / 器官修复）的可选贴图加载器。
/// 美术资源放在插件目录 Framework/Assets/surgery/ 下，缺失时返回 null，
/// 调用方自动回退到程序化图形，所以只画其中一部分贴图也能正常工作。
/// 支持的格式：PNG（推荐 RGBA32，带透明通道）。
/// </summary>
internal static class SurgeryArt
{
    private const string SubFolder = "surgery";
    private static readonly Dictionary<string, Sprite?> Cache = new Dictionary<string, Sprite?>();

    internal static Sprite? Get(string fileName)
    {
        if (Cache.TryGetValue(fileName, out var cached)) return cached;
        var sprite = Load(fileName);
        Cache[fileName] = sprite;
        return sprite;
    }

    private static Sprite? Load(string fileName)
    {
        try
        {
            string baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            string path = Path.Combine(baseDir, "Framework", "Assets", SubFolder, fileName);
            if (!File.Exists(path)) return null;

            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!tex.LoadImage(bytes))
            {
                Plugin.Log?.LogWarning($"[SurgeryArt] 无法解码贴图：{fileName}（请使用 PNG）");
                return null;
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "surgery-" + fileName;
            Plugin.Log?.LogInfo($"[SurgeryArt] 已加载 {fileName} ({tex.width}x{tex.height})");
            return sprite;
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[SurgeryArt] 加载贴图 '{fileName}' 失败：{ex.Message}");
            return null;
        }
    }
}
