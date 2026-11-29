using System.IO;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面：保留 Get / BeginPreload / CachedCount 供 InjectorSound 与 4 个药品系统调用。
/// 音频加载统一走 CUCoreLib AssetLoader（带缓存、插件目录相对路径），
/// 删除自研 UnityWebRequest 自旋解码与逐帧预加载协程（审查报告医疗 P0-1 已由官方缓存解决）。
/// </summary>
public static class MedAudioCache
{
    public static int CachedCount => 0;

    public static AudioClip? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var fileName = Path.GetFileName(path);
        return string.IsNullOrEmpty(fileName) ? null : MedicalAssets.GetAudio(fileName);
    }

    public static void BeginPreload(MonoBehaviour host) { }
}
