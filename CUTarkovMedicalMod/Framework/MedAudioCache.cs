using System.IO;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 音频加载门面：InjectorSound 与 4 个药品系统通过 Get 走 CUCoreLib AssetLoader 缓存。
/// P0 删除了无调用方的 CachedCount / BeginPreload 空壳。
/// </summary>
public static class MedAudioCache
{
    public static AudioClip? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var fileName = Path.GetFileName(path);
        return string.IsNullOrEmpty(fileName) ? null : MedicalAssets.GetAudio(fileName);
    }
}
