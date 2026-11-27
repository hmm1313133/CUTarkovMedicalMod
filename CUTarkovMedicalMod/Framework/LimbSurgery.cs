using System;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>手术菜单里的三种肢体处置：止血 / 拔破片 / 治疗骨折（含脱臼复位）。</summary>
internal static class LimbSurgery
{
    internal const string OpStopBleed = "bleed";
    internal const string OpFracture = "fracture";
    internal const string OpFixFracture = "fracture_fix";

    internal static bool CanStopBleed(Limb limb) => limb != null && limb.bleedAmount > 0.05f;
    internal static bool CanFracture(Limb limb) => limb != null && (limb.broken || limb.dislocated);
    internal static bool CanShrapnel(Limb limb) => limb != null && limb.shrapnel > 0;

    /// <summary>止血：清空该肢体出血，少量疼痛。返回是否真的执行了。</summary>
    internal static bool StopBleed(Limb limb)
    {
        if (!CanStopBleed(limb)) return false;
        limb.bleedAmount = 0f;
        limb.pain += 6f;
        return true;
    }

    /// <summary>骨折内固定完成：解除骨折并清空愈合计时。</summary>
    internal static bool FixFracture(Limb limb)
    {
        if (limb == null || !limb.broken) return false;
        limb.broken = false;
        limb.boneHealTimer = 0f;
        return true;
    }

    /// <summary>治疗骨折：骨髓愈合计时器直接砍掉一半（CMS）或 90%（Surv12）。</summary>
    internal static bool AccelerateFracture(Limb limb, bool isCms)
    {
        if (limb == null || !limb.broken) return false;
        limb.boneHealTimer *= isCms ? 0.5f : 0.1f;
        limb.pain += 8f;
        return true;
    }

    /// <summary>
    /// 对指定肢体执行处置：本地身体直接结算；他人身体交给主机（多人）。
    /// </summary>
    internal static bool PerformOnTarget(Limb limb, string op, bool isCms, float unused = 0f)
    {
        if (limb == null || limb.body == null) return false;

        var localBody = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        bool local = limb.body == localBody;

        if (!local && KrokMpHelper.IsMultiplayer && !MedicalAuthorityService.IsAuthority)
        {
            LimbProcedureSync.Request(limb, op, isCms);
            return true;
        }

        return op switch
        {
            OpStopBleed => StopBleed(limb),
            OpFracture => AccelerateFracture(limb, isCms),
            OpFixFracture => FixFracture(limb),
            _ => false,
        };
    }
}

/// <summary>多人：对他人肢体做止血/骨折处置时，转交主机执行。</summary>
internal static class LimbProcedureSync
{
    private const string Channel = "cutarkov.limb.proc";
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        try
        {
            MultiplayerApi.RegisterServerHandler(Channel, OnServerRequest);
            _installed = true;
            Plugin.Log?.LogInfo("[LimbProc] server handler registered.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[LimbProc] Install failed: {ex.Message}");
        }
    }

    internal static void Request(Limb limb, string op, bool isCms)
    {
        try
        {
            if (limb == null || limb.body == null) return;
            var pid = PidOf(limb.body);
            if (string.IsNullOrEmpty(pid))
            {
                Plugin.Log?.LogWarning("[LimbProc] no pid for target body; applying locally instead.");
                ApplyLocal(limb, op, isCms);
                return;
            }

            int limbIndex = Array.IndexOf(limb.body.limbs, limb);
            if (limbIndex < 0) return;

            MultiplayerApi.SendToServer(Channel, new JObject
            {
                ["pid"] = pid,
                ["limbIndex"] = limbIndex,
                ["op"] = op,
                ["cms"] = isCms
            });
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[LimbProc] request failed: {ex.Message}");
        }
    }

    private static JToken? OnServerRequest(JToken payload)
    {
        try
        {
            if (!MedicalAuthorityService.IsAuthority) return null;

            string pid = payload["pid"]?.Value<string>() ?? "";
            int limbIndex = payload["limbIndex"]?.Value<int>() ?? -1;
            string op = payload["op"]?.Value<string>() ?? "";
            bool cms = payload["cms"]?.Value<bool>() ?? true;
            if (string.IsNullOrEmpty(pid) || limbIndex < 0 || string.IsNullOrEmpty(op)) return null;

            var body = EffectSyncNetwork.FindBodyByPid(pid);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return null;

            var limb = body.limbs[limbIndex];
            if (limb == null || limb.dismembered) return null;

            bool ok = op switch
            {
                LimbSurgery.OpStopBleed => LimbSurgery.StopBleed(limb),
                LimbSurgery.OpFracture => LimbSurgery.AccelerateFracture(limb, cms),
                LimbSurgery.OpFixFracture => LimbSurgery.FixFracture(limb),
                _ => false,
            };
            Plugin.Log?.LogInfo($"[LimbProc] server op={op} ok={ok} on {pid} limb {limbIndex}.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[LimbProc] server apply failed: {ex.Message}");
        }
        return null;
    }

    private static string? PidOf(Body body)
    {
        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict != null && body != null && dict.TryGetValue(body, out var player) && player != null)
                return EffectBackup.InvokeGetPersistentId(player);
        }
        catch { }
        return null;
    }

    private static void ApplyLocal(Limb limb, string op, bool isCms)
    {
        switch (op)
        {
            case LimbSurgery.OpStopBleed:
                LimbSurgery.StopBleed(limb);
                break;
            case LimbSurgery.OpFracture:
                LimbSurgery.AccelerateFracture(limb, isCms);
                break;
            case LimbSurgery.OpFixFracture:
                LimbSurgery.FixFracture(limb);
                break;
        }
    }
}
