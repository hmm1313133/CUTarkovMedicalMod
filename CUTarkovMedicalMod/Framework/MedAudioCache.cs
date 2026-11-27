using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Networking;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 医疗模组 WAV 音效缓存 + 预加载。
///
/// 旧实现（InjectorSound 等 5 处）在主线程
/// <c>uwr.SendWebRequest(); while (!uwr.isDone) { }</c> 自旋解码，
/// 首次注射/首次使用药品时可能卡顿甚至卡死（审查报告医疗 P0-1）。
///
/// 现在：插件 Awake 启动协程把 <c>Framework/Assets</c> 下的 wav 逐帧载入缓存；
/// 运行时直接查表，未命中才同步兜底一次（2 秒上限），失败路径只记一次。
/// </summary>
public static class MedAudioCache
{
    private static readonly Dictionary<string, AudioClip> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Failed = new(StringComparer.OrdinalIgnoreCase);
    private static bool _preloadStarted;

    public static int CachedCount => Cache.Count;

    public static AudioClip? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        if (Failed.Contains(path)) return null;

        var clip = LoadSyncBounded(path);
        if (clip != null) Cache[path] = clip;
        else Failed.Add(path);
        return clip;
    }

    public static void BeginPreload(MonoBehaviour host)
    {
        if (_preloadStarted || host == null) return;
        _preloadStarted = true;
        try
        {
            host.StartCoroutine(PreloadRoutine());
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedAudioCache] Preload start failed: {ex.Message}");
        }
    }

    private static string AssetsDir => Path.Combine(
        Path.GetDirectoryName(typeof(MedAudioCache).Assembly.Location) ?? Paths.PluginPath,
        "Framework", "Assets");

    private static IEnumerator PreloadRoutine()
    {
        string[] files;
        try
        {
            files = Directory.GetFiles(AssetsDir, "*.wav", SearchOption.AllDirectories);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedAudioCache] Cannot enumerate '{AssetsDir}': {ex.Message}");
            yield break;
        }

        int loaded = 0;
        int failed = 0;
        for (int i = 0; i < files.Length; i++)
        {
            var path = files[i];
            if (Cache.ContainsKey(path)) continue;

            UnityWebRequest request;
            try
            {
                request = UnityWebRequestMultimedia.GetAudioClip("file:///" + path, AudioType.WAV);
            }
            catch
            {
                failed++;
                Failed.Add(path);
                continue;
            }

            using (request)
            {
                yield return request.SendWebRequest();
                if (request.result == UnityWebRequest.Result.Success)
                {
                    var clip = DownloadHandlerAudioClip.GetContent(request);
                    if (clip != null)
                    {
                        Cache[path] = clip;
                        loaded++;
                    }
                    else
                    {
                        failed++;
                        Failed.Add(path);
                    }
                }
                else
                {
                    failed++;
                    Failed.Add(path);
                }
            }

            yield return null;
        }

        Plugin.Log.LogInfo($"[MedAudioCache] Preloaded {loaded}/{files.Length} wav clip(s), {failed} failed.");
    }

    private static AudioClip? LoadSyncBounded(string path)
    {
        try
        {
            using var uwr = UnityWebRequestMultimedia.GetAudioClip("file:///" + path, AudioType.WAV);
            uwr.SendWebRequest();

            float deadline = Time.realtimeSinceStartup + 2f;
            while (!uwr.isDone && Time.realtimeSinceStartup < deadline) { }

            if (!uwr.isDone)
            {
                Plugin.Log.LogWarning($"[MedAudioCache] Timed out loading '{Path.GetFileName(path)}'.");
                return null;
            }

            if (uwr.result == UnityWebRequest.Result.Success)
                return DownloadHandlerAudioClip.GetContent(uwr);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedAudioCache] Failed to load '{Path.GetFileName(path)}': {ex.Message}");
        }
        return null;
    }
}
