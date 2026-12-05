using System;
using System.Collections.Generic;
using System.Reflection;
using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Runtime.Compat;
using CUTarkovMedicalMod.Runtime.Simulation;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Runtime.Replication;

/// <summary>
/// 同一局里客机断线重连时保留医疗状态（REWRITE_PLAN_V0.6 第五节的缺口）。
///
/// Together 在玩家断线时（ScavPlayer.OnDestroy）把生命值存进内存里的 Server_LastPlayerStates[pid]，
/// 玩家重连后在 Body.Start 的 Postfix 里 Apply 回去；这条路径不经过 CUCoreLib，所以 MedicalBodyState 会丢。
/// 这里在主机上做同样的事：断线前按 pid 复制一份状态；Together 恢复同一个 pid 的 Body 之后写回。
/// 只在 Together 自己恢复了生命值（Server_LastPlayerStates 命中）时才写回，规则与 Together 保持一致。
/// </summary>
internal static class ReconnectCache
{
    private static readonly Dictionary<string, JObject> Saved = new(StringComparer.Ordinal);

    internal static void Capture(Body body, string pid)
    {
        try
        {
            var state = body.GetStatus<MedicalBodyState>();
            Saved[pid] = JObject.FromObject(state);
            // 诊断（排查器官完整度突然归零）：记录抓取瞬间的器官数值。
            // 「突然变 0」只可能来自整体覆盖（Capture/Restore/StateReplicator）或存档读回，
            // 这里把抓到的值打出来，便于和 Restore 时写回的值对照。
            Plugin.Log.LogInfo($"[ReconnectCache] saved medical state for '{pid}' ({state.Effects.Count} effects) " +
                               $"{DescribeOrgans(state.Organs)} body={body.name}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ReconnectCache] capture '{pid}' failed: {ex.Message}");
        }
    }

    internal static void Restore(Body body, string pid)
    {
        if (!Saved.TryGetValue(pid, out var json)) return;
        Saved.Remove(pid);
        try
        {
            var incoming = json.ToObject<MedicalBodyState>();
            if (incoming == null) return;
            var state = body.GetStatus<MedicalBodyState>();
            // 诊断：写回前先记下本机这份 Body 原本的器官数值，与即将写入的值对照。
            // 若 before 是正常值而 after 变成 0，说明是这次写回把状态覆盖掉了。
            string before = DescribeOrgans(state.Organs);
            state.Version = incoming.Version;
            state.Effects = incoming.Effects;
            state.Organs = incoming.Organs ?? new Core.Effects.OrganData();
            state.NextInstanceId = incoming.NextInstanceId;
            state.Revision = incoming.Revision + 1;
            if (state.Effects.Count > 0) EffectRunner.Ensure(body);
            Plugin.Log.LogInfo($"[ReconnectCache] restored medical state for '{pid}' ({state.Effects.Count} effects) " +
                               $"body={body.name} before[{before}] after[{DescribeOrgans(state.Organs)}] " +
                               $"incomingOrgansNull={incoming.Organs == null}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ReconnectCache] restore '{pid}' failed: {ex.Message}");
        }
    }

    /// <summary>诊断用：把器官数值压成一行，便于在日志里对照。</summary>
    private static string DescribeOrgans(Core.Effects.OrganData? o)
    {
        if (o == null) return "organs=null";
        return $"liver={o.LiverIntegrity:0.##} kidney={o.KidneyIntegrity:0.##} " +
               $"liverLoad={o.LiverLoad:0.##} kidneyLoad={o.KidneyLoad:0.##} " +
               $"liverSup={o.LiverSupport:0.##} kidneySup={o.KidneySupport:0.##} recent={o.Recent.Count}";
    }

    /// <summary>退出世界或回到主菜单时清空（Together 同时会丢弃自己的内存状态）。</summary>
    internal static void Clear() => Saved.Clear();
}

/// <summary>主机上玩家断线：在 Together 写 Server_LastPlayerStates 之前复制医疗状态。</summary>
[HarmonyPatch]
internal static class ReconnectCaptureScopePatch
{
    private static bool Prepare() => TargetMethod() != null;
    private static MethodBase? TargetMethod() => TogetherCompat.ScavPlayerOnDestroy;

    private static void Prefix(object __instance)
    {
        try
        {
            if (!MedicalExecution.IsRunning || !MedicalExecution.IsAuthority) return;
            if (!TogetherCompat.TryGetDisconnectingPlayer(__instance, out var body, out var pid)) return;
            ReconnectCache.Capture(body!, pid!);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ReconnectCache] disconnect hook failed: {ex.Message}");
        }
    }
}

/// <summary>
/// 主机上 Body.Start：Together 的同名 Postfix 用内存状态恢复重连玩家。我们在它之前判断这次会不会恢复
/// （Server_LastPlayerStates 里有这个 pid），在它之后写回医疗状态。
/// </summary>
[HarmonyPatch(typeof(Body), "Start")]
internal static class ReconnectRestorePatch
{
    [HarmonyPriority(Priority.First)]
    private static void Prefix(Body __instance, out string? __state)
    {
        __state = null;
        try
        {
            if (__instance == null || !MedicalExecution.IsRunning || !MedicalExecution.IsAuthority) return;
            if (TogetherCompat.WillRestoreSavedPlayer(__instance, out var pid)) __state = pid;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ReconnectCache] restore probe failed: {ex.Message}");
        }
    }

    [HarmonyPriority(Priority.Last)]
    private static void Postfix(Body __instance, string? __state)
    {
        if (__state == null || __instance == null) return;
        ReconnectCache.Restore(__instance, __state);
    }
}
