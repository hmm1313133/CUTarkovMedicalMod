using System;
using System.Collections.Generic;
using System.Linq;
using CUCoreLib.Helpers;
using CUCoreLib.Networking;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Compat;
using CUTarkovMedicalMod.Runtime.Simulation;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Replication;

/// <summary>
/// 主机每秒把所有在线玩家的 <see cref="MedicalBodyState"/> 广播给客户端（只发有变化的玩家，
/// 另每 5 秒全量一次以覆盖丢包和新加入的玩家）。客户端按持久 id 缓存，并把本机玩家那份写进
/// 本机 Body 的状态，供表现层读取。客户端从不把状态发回主机。
/// </summary>
internal sealed class StateReplicator : MonoBehaviour
{
    public const string Channel = "cutarkovmedical.state.v6";
    private const float BroadcastInterval = 1f;
    private const float FullResendInterval = 5f;

    private static readonly Dictionary<string, MedicalBodyState> _remote = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, long> _sentRevision = new(StringComparer.Ordinal);
    private static bool _installed;
    private static bool _warnedLocalPid;

    private float _accumulator;
    private float _fullAccumulator;

    public static void Install(GameObject host)
    {
        if (_installed) return;
        _installed = true;
        MultiplayerApi.RegisterClientHandler(Channel, OnClientMessage);
        host.AddComponent<StateReplicator>();
        Plugin.Log.LogInfo($"[StateReplicator] installed channel '{Channel}'.");
    }

    /// <summary>
    /// 某个 Body 的最新状态。主机、单机和客户端的本机 Body 直接读 Body 上的状态
    /// （客户端本机那份由广播写入）；客户端上的队友读缓存。
    /// </summary>
    public static MedicalBodyState? StateFor(Body body)
    {
        if (body == null) return null;
        if (!MedicalExecution.IsRunning || MedicalExecution.IsAuthority) return body.GetStatus<MedicalBodyState>();
        if (PlayerCamera.main != null && PlayerCamera.main.body == body) return body.GetStatus<MedicalBodyState>();
        var pid = TogetherCompat.PidOf(body);
        return pid != null && _remote.TryGetValue(pid, out var cached) ? cached : null;
    }

    private void Update()
    {
        if (!MedicalExecution.IsRunning)
        {
            if (_remote.Count > 0) _remote.Clear();
            if (_sentRevision.Count > 0) _sentRevision.Clear();
            return;
        }
        if (!MedicalExecution.IsAuthority) return;

        _accumulator += Time.unscaledDeltaTime;
        _fullAccumulator += Time.unscaledDeltaTime;
        if (_accumulator < BroadcastInterval) return;
        _accumulator = 0f;

        bool full = _fullAccumulator >= FullResendInterval;
        if (full) _fullAccumulator = 0f;

        var players = new JArray();
        foreach (var kv in TogetherCompat.Players())
        {
            var state = kv.Value.GetStatus<MedicalBodyState>();
            // 进行中的效果每秒都要发：经过时间在变（倒计时、副作用窗口），但 Revision 只在阶段切换时递增。
            // 器官负担 / 完整度也是逐秒变化的连续值，不是默认状态时同样每秒发。
            bool running = state.Effects.Values.Any(e => !e.Completed) || !OrganMath.IsDefault(state.Organs);
            if (!full && !running && _sentRevision.TryGetValue(kv.Key, out var sent) && sent == state.Revision) continue;
            _sentRevision[kv.Key] = state.Revision;
            players.Add(new JObject { ["pid"] = kv.Key, ["state"] = JObject.FromObject(state) });
        }
        if (players.Count == 0) return;

        var payload = new JObject { ["v"] = 1, ["full"] = full, ["players"] = players };
        if (!MultiplayerApi.Broadcast(Channel, payload, includeHost: false))
            Plugin.Log.LogDebug("[StateReplicator] broadcast not sent.");
    }

    private static void OnClientMessage(JToken token)
    {
        if (MedicalExecution.IsAuthority) return;
        if (token is not JObject root || root.Value<int?>("v") != 1) return;
        if (root["players"] is not JArray players) return;

        string? localPid = null;
        Body? localBody = null;
        if (MedicalExecution.TryGetLocalBody(out var b) && b != null)
        {
            localBody = b;
            localPid = TogetherCompat.PidOf(b);
            if (localPid == null && !_warnedLocalPid)
            {
                _warnedLocalPid = true;
                Plugin.Log.LogWarning("[StateReplicator] cannot resolve the local player's persistent id; " +
                                      "own medical buffs will not be shown on this client.");
            }
        }

        foreach (var entry in players)
        {
            var pid = entry.Value<string>("pid");
            if (string.IsNullOrEmpty(pid) || entry["state"] is not JObject json) continue;
            MedicalBodyState? incoming;
            try { incoming = json.ToObject<MedicalBodyState>(); }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[StateReplicator] decode state for '{pid}' failed: {ex.Message}");
                continue;
            }
            if (incoming == null) continue;
            _remote[pid!] = incoming;
            if (localBody != null && pid == localPid) ApplyLocal(localBody, incoming);
        }
    }

    private static void ApplyLocal(Body body, MedicalBodyState incoming)
    {
        var local = body.GetStatus<MedicalBodyState>();
        // 诊断（排查器官完整度突然归零）：本地这份被主机广播覆盖前后各记一次。
        // 主机广播的 Organs 若是 null，这里会退化成 new OrganData()（100/100）；
        // 若广播里带了显式 0，则会把本地覆盖成 0 —— 两种情况都要能区分。
        string before = DescribeOrgans(local.Organs);
        local.Version = incoming.Version;
        local.Effects = incoming.Effects;
        local.Organs = incoming.Organs ?? new OrganData();
        local.Revision = incoming.Revision;
        Plugin.Log.LogInfo($"[StateReplicator] apply local body={body.name} " +
                           $"before[{before}] after[{DescribeOrgans(local.Organs)}] " +
                           $"incomingOrgansNull={incoming.Organs == null}");
    }

    /// <summary>诊断用：把器官数值压成一行。</summary>
    private static string DescribeOrgans(OrganData? o)
    {
        if (o == null) return "organs=null";
        return $"liver={o.LiverIntegrity:0.##} kidney={o.KidneyIntegrity:0.##} " +
               $"liverLoad={o.LiverLoad:0.##} kidneyLoad={o.KidneyLoad:0.##}";
    }
}
