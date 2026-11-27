using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 健康面板用的肝/肾像素图标（16x16，Point 采样，与面板其它像素图同风格）。
/// </summary>
internal static class OrganPanelIcons
{
    private static Sprite? _liver, _kidney, _liverDamaged, _kidneyDamaged, _liverFailure, _kidneyFailure;
    private static bool _liverTried, _kidneyTried, _liverDamagedTried, _kidneyDamagedTried,
        _liverFailureTried, _kidneyFailureTried;

    internal static Sprite? Liver
    {
        get
        {
            if (!_liverTried) { _liverTried = true; _liver = Load("organ_liver.png"); }
            return _liver;
        }
    }

    internal static Sprite? Kidney
    {
        get
        {
            if (!_kidneyTried) { _kidneyTried = true; _kidney = Load("organ_kidney.png"); }
            return _kidney;
        }
    }

    /// <summary>肝脏受损（damaged）专用图标。</summary>
    internal static Sprite? LiverDamaged
    {
        get
        {
            if (!_liverDamagedTried) { _liverDamagedTried = true; _liverDamaged = Load("organ_liver damaged.png"); }
            return _liverDamaged;
        }
    }

    /// <summary>肾脏受损（damaged）专用图标。</summary>
    internal static Sprite? KidneyDamaged
    {
        get
        {
            if (!_kidneyDamagedTried) { _kidneyDamagedTried = true; _kidneyDamaged = Load("organ_kidney damaged.png"); }
            return _kidneyDamaged;
        }
    }

    /// <summary>肝脏衰竭（shutdown）专用图标。</summary>
    internal static Sprite? LiverFailure
    {
        get
        {
            if (!_liverFailureTried) { _liverFailureTried = true; _liverFailure = Load("organ_liver shutdown.png"); }
            return _liverFailure;
        }
    }

    /// <summary>肾脏衰竭（shutdown）专用图标。</summary>
    internal static Sprite? KidneyFailure
    {
        get
        {
            if (!_kidneyFailureTried) { _kidneyFailureTried = true; _kidneyFailure = Load("organ_kidney shutdown.png"); }
            return _kidneyFailure;
        }
    }

    private static Sprite? Load(string fileName)
    {
        try
        {
            var assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
            var path = Path.Combine(assemblyDir, "Framework", "Assets", fileName);
            if (!File.Exists(path))
            {
                Plugin.Log.LogWarning($"[OrganPanel] Icon not found: {path}");
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes))
            {
                Plugin.Log.LogWarning($"[OrganPanel] Failed to decode icon: {fileName}");
                return null;
            }

            texture.filterMode = FilterMode.Point;
            texture.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), texture.width);
            sprite.name = "organ-" + fileName;
            return sprite;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganPanel] Failed to load icon '{fileName}': {ex.Message}");
            return null;
        }
    }
}
