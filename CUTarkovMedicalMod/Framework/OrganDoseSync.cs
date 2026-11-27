using System;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人下的剂量转发：器官负担只在主机（authority）结算，
/// 但吃喝/用药是客户端本地执行的（Together 的设计是"客户端本地执行医疗效果"），
/// 主机根本收不到客户端的进食/注射事件 —— 不转发的话客户端的器官负担永远是 0。
/// 客户端把自己那一份 Dose 请求发给主机，主机按 pid 找到身体后照常结算。
/// </summary>
internal static class OrganDoseSync
{
    private const string Channel = "cutarkov.organ.dose";
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        try
        {
            MultiplayerApi.RegisterServerHandler(Channel, OnServerRequest);
            _installed = true;
            Plugin.Log?.LogInfo("[OrganDoseSync] server handler registered.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganDoseSync] Install failed: {ex.Message}");
        }
    }

    /// <summary>客户端调用：把一次剂量结算请求发给主机。</summary>
    internal static void RequestClientDose(Body body, string key, OrganRoute route, float amountMl)
    {
        try
        {
            if (!KrokMpHelper.IsMultiplayer) return;
            if (MedicalAuthorityService.IsAuthority) return;
            if (body == null || string.IsNullOrEmpty(key)) return;

            // 只转发自己的身体：别人的身体由主机自己算（主机端是 authority，会直接结算）
            var localBody = PlayerCamera.main != null ? PlayerCamera.main.body : null;
            if (localBody != body) return;

            var pid = EffectSyncNetwork.GetLocalPlayerPidPublic();
            if (string.IsNullOrEmpty(pid)) return;

            MultiplayerApi.SendToServer(Channel, new JObject
            {
                ["pid"] = pid,
                ["id"] = key,
                ["route"] = (int)route,
                ["ml"] = amountMl
            });
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganDoseSync] request failed: {ex.Message}");
        }
    }

    private static JToken? OnServerRequest(JToken payload)
    {
        try
        {
            if (!MedicalAuthorityService.IsAuthority) return null;

            string pid = payload["pid"]?.Value<string>() ?? "";
            string key = payload["id"]?.Value<string>() ?? "";
            if (string.IsNullOrEmpty(pid) || string.IsNullOrEmpty(key)) return null;

            int routeValue = payload["route"]?.Value<int>() ?? (int)OrganRoute.Oral;
            var route = (OrganRoute)Mathf.Clamp(routeValue, 0, 2);
            float amountMl = payload["ml"]?.Value<float>() ?? 0f;

            var body = EffectSyncNetwork.FindBodyByPid(pid);
            if (body == null) return null;

            OrganBurdenRules.ApplyAuthoritative(body, key, route, amountMl);
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganDoseSync] server apply failed: {ex.Message}");
        }
        return null;
    }
}
