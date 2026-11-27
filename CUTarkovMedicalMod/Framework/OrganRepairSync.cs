using System;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人器官修复：治疗者完成注射/缝合后，由服务器执行器官修复与皮肤收尾。
/// 服务器校验目标肢体后调用 OrganFunctionState.Repair，并同步失败惩罚。
/// </summary>
internal static class OrganRepairSync
{
    private const string Channel = "cutarkov.organ.repair";
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        try
        {
            MultiplayerApi.RegisterServerHandler(Channel, OnRepairRequest);
            _installed = true;
            Plugin.Log?.LogInfo("[OrganRepairSync] server handler registered.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganRepairSync] Install failed: {ex.Message}");
        }
    }

    /// <summary>注射完成：服务器修复器官。</summary>
    internal static void RequestRepair(Limb limb, bool liver)
    {
        Send(limb, new JObject
        {
            ["liver"] = liver,
            ["int"] = PlayerCamera.main != null && PlayerCamera.main.body?.skills != null
                ? PlayerCamera.main.body.skills.INT : 0
        }, "repair");
    }

    /// <summary>缝合完成：服务器止住出血并把皮肤恢复到 85。</summary>
    internal static void RequestFinalize(Limb limb, bool liver)
    {
        Send(limb, new JObject
        {
            ["liver"] = liver,
            ["finalize"] = true
        }, "finalize");
    }

    /// <summary>手术失败：服务器同步出血/疼痛/皮肤/破片惩罚。</summary>
    internal static void RequestFailure(Limb limb, float bleed, float pain, float skin, bool shrapnel)
    {
        Send(limb, new JObject
        {
            ["failed"] = true,
            ["bleed"] = bleed,
            ["pain"] = pain,
            ["skin"] = skin,
            ["shrapnel"] = shrapnel
        }, "failure");
    }

    private static void Send(Limb limb, JObject extra, string what)
    {
        try
        {
            if (limb?.body == null) return;
            var pid = GetPidForBody(limb.body);
            if (string.IsNullOrEmpty(pid))
            {
                Plugin.Log?.LogWarning($"[OrganRepairSync] no persistent id for target body; cannot send {what}.");
                return;
            }

            int limbIndex = Array.IndexOf(limb.body.limbs, limb);
            if (limbIndex < 0) return;

            extra["pid"] = pid;
            extra["limbIndex"] = limbIndex;
            MultiplayerApi.SendToServer(Channel, extra);
            Plugin.Log?.LogInfo($"[OrganRepairSync] sent {what} at limb {limbIndex} for {pid}.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganRepairSync] Send {what} failed: {ex.Message}");
        }
    }

    private static JToken? OnRepairRequest(JToken payload)
    {
        try
        {
            string pid = payload["pid"]?.Value<string>() ?? "";
            int limbIndex = payload["limbIndex"]?.Value<int>() ?? -1;
            bool liver = payload["liver"]?.Value<bool>() ?? false;
            bool finalize = payload["finalize"]?.Value<bool>() ?? false;
            bool failed = payload["failed"]?.Value<bool>() ?? false;
            if (string.IsNullOrEmpty(pid) || limbIndex < 0) return null;

            var body = FindBodyByPid(pid);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return null;

            var limb = body.limbs[limbIndex];
            if (limb == null || !limb.isAbdomen) return null;

            if (failed)
            {
                float bleed = payload["bleed"]?.Value<float>() ?? 0f;
                float pain = payload["pain"]?.Value<float>() ?? 0f;
                float skin = payload["skin"]?.Value<float>() ?? 0f;
                bool shrapnel = payload["shrapnel"]?.Value<bool>() ?? false;
                limb.bleedAmount += bleed;
                limb.pain += pain;
                limb.skinHealth = Mathf.Max(0f, limb.skinHealth - skin);
                if (shrapnel) limb.shrapnel = Mathf.Max(limb.shrapnel, 1);
                Plugin.Log?.LogInfo($"[OrganRepairSync] server applied failure on {pid} limb {limbIndex}.");
                return null;
            }

            // 主机侧校验：器官必须真的处于衰竭状态，且操刀者智力达标（防伪造请求）
            var organState = OrganFunctionState.Get(body);
            float integrity = liver ? organState.LiverIntegrity : organState.KidneyIntegrity;
            float threshold = liver ? OrganFunctionState.LiverFailureThreshold
                                    : OrganFunctionState.KidneyFailureThreshold;
            if (integrity >= threshold)
            {
                Plugin.Log?.LogWarning($"[OrganRepairSync] reject: {pid} organ not failing " +
                                       $"(liver={liver}, integrity={integrity:0}).");
                return null;
            }

            int surgeonInt = payload["int"]?.Value<int>() ?? 99;   // 旧客户端没带就放行
            if (surgeonInt <= OrganSurgeryGate.MinIntellect)
            {
                Plugin.Log?.LogWarning($"[OrganRepairSync] reject: surgeon INT={surgeonInt} too low.");
                return null;
            }

            organState.Repair(liver);
            if (finalize)
            {
                limb.skinHealth = Mathf.Max(limb.skinHealth, 85f);
                limb.bleedAmount = 0f;
            }
            Plugin.Log?.LogInfo($"[OrganRepairSync] server repaired liver={liver} finalize={finalize} on {pid} limb {limbIndex}.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[OrganRepairSync] OnRepairRequest failed: {ex.Message}");
        }
        return null;
    }

    private static Body? FindBodyByPid(string pid)
    {
        var dict = EffectBackup.GetBodyToPlayerDict();
        if (dict == null) return null;
        foreach (var entry in dict)
        {
            var p = EffectBackup.InvokeGetPersistentId(entry.Value);
            if (p == pid) return entry.Key;
        }
        return null;
    }

    private static string? GetPidForBody(Body body)
    {
        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null) return null;
            if (dict.TryGetValue(body, out var plr))
                return EffectBackup.InvokeGetPersistentId(plr);
        }
        catch { }
        return null;
    }
}
