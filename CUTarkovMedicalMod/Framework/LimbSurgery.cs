using System;
using CUTarkovMedicalMod.Core;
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
    internal static bool CanShrapnel(Limb limb) => limb.shrapnel > 0;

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
    /// 对指定肢体执行处置：客户端只提交意图，主机/单机才直接结算。
    /// v0.5.1：不再按「目标是不是本地身体」分叉 —— 旧写法让客户端给自己做
    /// 处置时绕过 MedicalSync 直接改 limb 字段，与 host-authoritative 冲突。
    /// </summary>
    internal static bool PerformOnTarget(Limb limb, string op, bool isCms, float unused = 0f)
    {
        if (limb == null || limb.body == null) return false;

        if (!MedicalExecution.IsAuthority)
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

/// <summary>多人：肢体处置意图统一转交主机裁决。</summary>
internal static class LimbProcedureSync
{
    private const string Kind = "limb.proc";

    internal static void Install()
    {
        MedicalSync.RegisterKind(Kind, serverHandler: OnServerRequest);
    }

    internal static void Request(Limb limb, string op, bool isCms)
    {
        try
        {
            if (limb == null || limb.body == null) return;
            var pid = PidOf(limb.body) ?? "";
            if (string.IsNullOrEmpty(pid))
            {
                // v0.5.1：联机客户端查不到目标 pid 时禁止本地结算，
                // 否则会绕过主机直接改肢体状态（旧实现在这里 ApplyLocal）。
                if (!MedicalExecution.IsAuthority)
                {
                    Plugin.Log.LogWarning($"[LimbProc] drop request: target pid unresolved (op={op}).");
                    return;
                }
                ApplyLocal(limb, op, isCms);
                return;
            }

            int limbIndex = Array.IndexOf(limb.body.limbs, limb);
            if (limbIndex < 0) return;

            MedicalSync.Submit(Kind, new JObject
            {
                ["pid"] = pid,
                ["limbIndex"] = limbIndex,
                ["op"] = op,
                ["cms"] = isCms,
            }, pid);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LimbProc] request failed: {ex.Message}");
        }
    }

    private static JObject OnServerRequest(JObject payload)
    {
        try
        {
            if (!MedicalExecution.IsAuthority) return new JObject();

            var pid = payload.Value<string>("pid") ?? "";
            int limbIndex = payload.Value<int?>("limbIndex") ?? -1;
            var op = payload.Value<string>("op") ?? "";
            bool cms = payload.Value<bool?>("cms") ?? true;
            if (limbIndex < 0 || string.IsNullOrEmpty(op)) return new JObject();

            var body = string.IsNullOrEmpty(pid)
                ? null
                : EffectSyncNetwork.FindBodyByPid(pid!);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return new JObject();

            var limb = body.limbs[limbIndex];
            if (limb == null || limb.dismembered) return new JObject();

            bool ok = op switch
            {
                LimbSurgery.OpStopBleed => LimbSurgery.StopBleed(limb),
                LimbSurgery.OpFracture => LimbSurgery.AccelerateFracture(limb, cms),
                LimbSurgery.OpFixFracture => LimbSurgery.FixFracture(limb),
                _ => false,
            };
            Plugin.Log?.LogInfo($"[LimbProc] server op={op} ok={ok} on '{pid}' limb {limbIndex}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LimbProc] server apply failed: {ex.Message}");
        }
        return new JObject();
    }

    private static string? PidOf(Body body)
    {
        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict.TryGetValue(body, out var player) && player != null)
                return EffectBackup.InvokeGetPersistentId(player);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[LimbProc] pid lookup failed: {ex.Message}");
        }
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
