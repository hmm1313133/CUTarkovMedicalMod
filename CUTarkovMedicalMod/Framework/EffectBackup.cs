using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CUCoreLib.Networking;
using CUTarkovMedicalMod.Core;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面（v0.5）：保留 GetBodyToPlayerDict / InvokeGetPersistentId 等公开成员，
/// 供器官、手术、假肢同步文件定位玩家。内部改用 CUCoreLib MultiplayerApi 的
/// 官方类型/成员解析（内置 KrokoshaCasualtiesMP → Together 别名表与版本探测），
/// 不再自己反射 "Together.ScavPlayer" / "BodyToPlayerDict" / "GetPersistentId"。
/// 旧版 976 行的定时内存备份、自建网络通道、5 帧/3 秒重播全部删除：
/// 效果状态由 MedicalEffectStatus(BodyStatus) + CUCoreLib StatusRegistry 接管。
/// </summary>
public static class EffectBackup
{
    public static bool HasBackups => false;

    public static void Tick() { }
    public static void ClearAllBackups() { }
    public static void UpdateLocalBackup(string json) { }
    public static string? TryGetBackup(string pid) => null;
    public static void SaveEffects() { }

    /// <summary>返回「Body → 玩家对象」映射；不可用时返回空字典。</summary>
    public static Dictionary<Body, object> GetBodyToPlayerDict()
    {
        var result = new Dictionary<Body, object>();
        if (!MultiplayerApi.IsAvailable) return result;
        try
        {
            var playerType = MultiplayerApi.ResolveKrokMpType("ScavPlayer");
            if (playerType == null) return result;
            var member = MultiplayerApi.FindKrokMpMember(playerType, "BodyToPlayerDict");
            var raw = ReadMember(member, null) as IDictionary;
            if (raw == null) return result;
            foreach (DictionaryEntry e in raw)
                if (e.Key is Body body && e.Value != null)
                    result[body] = e.Value;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalPlayers] enumerate players failed: {ex.Message}");
        }
        return result;
    }

    /// <summary>取玩家持久 id（Together 5.x 的 ScavPlayer.GetPersistentId）。</summary>
    public static string? InvokeGetPersistentId(object player)
    {
        if (player == null) return null;
        try
        {
            var method = MultiplayerApi.FindKrokMpMethod(player.GetType(), "GetPersistentId");
            return method?.Invoke(player, null) as string;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalPlayers] GetPersistentId failed: {ex.Message}");
            return null;
        }
    }

    private static object? ReadMember(MemberInfo? member, object? instance)
    {
        if (member is FieldInfo f) return f.GetValue(instance);
        if (member is PropertyInfo p && p.CanRead) return p.GetValue(instance, null);
        return null;
    }
}

/// <summary>
/// 兼容门面：保留器官/手术/假肢同步用到的少数静态成员。
/// 真正的网络传输统一到 <see cref="MedicalSync"/> 与 CUCoreLib StatusRegistry。
/// </summary>
public static class EffectSyncNetwork
{
    public static void Install() { }
    public static void PushClientState() { }
    public static void ClearLastRestored() { }
    public static void ClearClientSnapshots() { }
    public static void ClientRequestState() { }
    public static string CapturePlayerEffects(Body body, string pid) => "";
    public static void RestorePlayerEffects(Body body, string pid, string json) { }
    public static void BroadcastEffects(string pid, string json) { }

    public static string GetLocalPlayerPidPublic()
    {
        try
        {
            if (!MultiplayerApi.TryGetLocalBody(out var body)) return "";
            foreach (DictionaryEntry e in (IDictionary)EffectBackup.GetBodyToPlayerDict())
                if (e.Key is Body b && b == body)
                    return EffectBackup.InvokeGetPersistentId(e.Value) ?? "";
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalPlayers] local pid failed: {ex.Message}");
        }
        return "";
    }

    public static Body? FindBodyByPid(string pid)
    {
        if (string.IsNullOrEmpty(pid)) return null;
        foreach (DictionaryEntry e in (IDictionary)EffectBackup.GetBodyToPlayerDict())
        {
            if (e.Key is not Body body) continue;
            if (string.Equals(EffectBackup.InvokeGetPersistentId(e.Value), pid, StringComparison.Ordinal))
                return body;
        }
        return null;
    }
}
