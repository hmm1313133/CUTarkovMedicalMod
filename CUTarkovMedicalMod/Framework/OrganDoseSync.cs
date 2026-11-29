using System;
using CUTarkovMedicalMod.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人下的剂量转发：器官负担只在主机结算，客户端把一次 Dose 请求交给主机。
/// v0.5：统一走 <see cref="MedicalSync"/> 的单一 SyncEnvelope 通道，
/// 不再各自维护 named channel；单机/主机由 MedicalSync.Submit 本地执行。
/// </summary>
internal static class OrganDoseSync
{
    private const string Kind = "organ.dose";

    internal static void Install()
    {
        MedicalSync.RegisterKind(Kind, serverHandler: OnServerRequest);
    }

    internal static void RequestClientDose(Body body, string key, OrganRoute route, float amountMl)
    {
        try
        {
            if (body == null || string.IsNullOrEmpty(key)) return;
            if (!MedicalExecution.IsRunning) return;

            // v0.5.1：body 可能是队友。旧实现只放行本地身体并用本地玩家 pid，
            // 会把跨体剂量静默丢弃、或错误地记到治疗者身上。
            var pid = GetPidForBody(body) ?? "";
            MedicalSync.Submit(Kind, new JObject
            {
                ["pid"] = pid,
                ["id"] = key,
                ["route"] = (int)route,
                ["ml"] = amountMl,
            }, pid);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganDoseSync] request failed: {ex.Message}");
        }
    }

    private static JObject OnServerRequest(JObject payload)
    {
        try
        {
            if (!MedicalExecution.IsAuthority) return new JObject();

            var pid = payload.Value<string>("pid") ?? "";
            var key = payload.Value<string>("id") ?? "";
            if (string.IsNullOrEmpty(key)) return new JObject();
            if (string.IsNullOrEmpty(pid))
            {
                Plugin.Log.LogWarning("[OrganDoseSync] drop dose: target pid unresolved.");
                return new JObject();
            }

            var route = (OrganRoute)Mathf.Clamp(payload.Value<int?>("route") ?? (int)OrganRoute.Oral, 0, 2);
            var amountMl = payload.Value<float?>("ml") ?? 0f;

            var body = EffectSyncNetwork.FindBodyByPid(pid!);
            if (body == null) return new JObject();

            OrganBurdenRules.ApplyAuthoritative(body, key, route, amountMl);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganDoseSync] server apply failed: {ex.Message}");
        }
        return new JObject();
    }

    /// <summary>按真正被给药的 body 反查 pid，与 OrganRepairSync 同范式。</summary>
    private static string? GetPidForBody(Body body)
    {
        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict.TryGetValue(body, out var player) && player != null)
                return EffectBackup.InvokeGetPersistentId(player);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganDoseSync] pid lookup failed: {ex.Message}");
        }
        return null;
    }
}
