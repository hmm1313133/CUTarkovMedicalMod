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

            // 只转发自己的身体：别人的身体由主机自己算。
            var localBody = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (localBody != body) return;

            var pid = EffectSyncNetwork.GetLocalPlayerPidPublic();
            MedicalSync.Submit(Kind, new JObject
            {
                ["pid"] = pid ?? "",
                ["id"] = key,
                ["route"] = (int)route,
                ["ml"] = amountMl,
            }, pid ?? "");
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

            var route = (OrganRoute)Mathf.Clamp(payload.Value<int?>("route") ?? (int)OrganRoute.Oral, 0, 2);
            var amountMl = payload.Value<float?>("ml") ?? 0f;

            var body = string.IsNullOrEmpty(pid)
                ? null
                : EffectSyncNetwork.FindBodyByPid(pid!);
            if (body == null) return new JObject();

            OrganBurdenRules.ApplyAuthoritative(body, key, route, amountMl);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganDoseSync] server apply failed: {ex.Message}");
        }
        return new JObject();
    }
}
