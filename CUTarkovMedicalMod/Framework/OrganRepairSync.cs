using System;
using CUTarkovMedicalMod.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人器官修复：治疗者完成注射/缝合后，由服务器执行器官修复与失败惩罚。
/// v0.5：统一走 <see cref="MedicalSync"/> 的单一 SyncEnvelope 通道；
/// 主机侧本地执行由 Submit 自动完成；缺失的智力字段不再默认放行（防伪造）。
/// </summary>
internal static class OrganRepairSync
{
    private const string Kind = "organ.repair";

    internal static void Install()
    {
        MedicalSync.RegisterKind(Kind, serverHandler: OnRepairRequest);
    }

    internal static void RequestRepair(Limb limb, bool liver) =>
        Send(limb, new JObject
        {
            ["liver"] = liver,
            ["int"] = PlayerCamera.main != null && PlayerCamera.main.body?.skills != null
                ? PlayerCamera.main.body.skills.INT : 0,
        }, "repair");

    internal static void RequestFinalize(Limb limb, bool liver) =>
        Send(limb, new JObject { ["liver"] = liver, ["finalize"] = true }, "finalize");

    internal static void RequestFailure(Limb limb, float bleed, float pain, float skin, bool shrapnel) =>
        Send(limb, new JObject
        {
            ["failed"] = true,
            ["bleed"] = bleed,
            ["pain"] = pain,
            ["skin"] = skin,
            ["shrapnel"] = shrapnel,
        }, "failure");

    private static void Send(Limb limb, JObject extra, string what)
    {
        try
        {
            if (limb == null || limb.body == null) return;
            var pid = GetPidForBody(limb.body) ?? "";
            int limbIndex = Array.IndexOf(limb.body.limbs, limb);
            if (limbIndex < 0) return;

            extra["pid"] = pid;
            extra["limbIndex"] = limbIndex;
            MedicalSync.Submit(Kind, extra, pid);
            Plugin.Log?.LogInfo($"[OrganRepairSync] submitted {what} at limb {limbIndex} for '{pid}'.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganRepairSync] Send {what} failed: {ex.Message}");
        }
    }

    private static JObject OnRepairRequest(JObject payload)
    {
        try
        {
            if (!MedicalExecution.IsAuthority) return new JObject();

            var pid = payload.Value<string>("pid") ?? "";
            int limbIndex = payload.Value<int?>("limbIndex") ?? -1;
            bool liver = payload.Value<bool?>("liver") ?? false;
            bool finalize = payload.Value<bool?>("finalize") ?? false;
            bool failed = payload.Value<bool?>("failed") ?? false;
            if (limbIndex < 0) return new JObject();

            var body = string.IsNullOrEmpty(pid)
                ? null
                : Runtime.Compat.TogetherCompat.BodyOf(pid!);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return new JObject();

            var limb = body.limbs[limbIndex];
            if (limb == null || !limb.isAbdomen) return new JObject();

            if (failed)
            {
                limb.bleedAmount += payload.Value<float?>("bleed") ?? 0f;
                limb.pain += payload.Value<float?>("pain") ?? 0f;
                limb.skinHealth = Mathf.Max(0f, limb.skinHealth - (payload.Value<float?>("skin") ?? 0f));
                if (payload.Value<bool?>("shrapnel") ?? false)
                    limb.shrapnel = Mathf.Max(limb.shrapnel, 1);
                return new JObject();
            }

            // 主机侧校验：器官必须真的处于衰竭状态，且操刀者智力达标。
            var organState = OrganFunctionState.Get(body);
            float integrity = liver ? organState.LiverIntegrity : organState.KidneyIntegrity;
            float threshold = liver ? OrganFunctionState.LiverFailureThreshold
                                    : OrganFunctionState.KidneyFailureThreshold;
            if (integrity >= threshold)
            {
                Plugin.Log.LogWarning($"[OrganRepairSync] reject: organ not failing (liver={liver}).");
                return new JObject();
            }

            // 上限疲劳：修复次数用尽后主机拒绝，避免手术包白费。
            var organData = OrganFunctionState.Read(body);
            if (organData != null &&
                Core.Effects.OrganMath.CheckRepair(organData, liver) ==
                Core.Effects.RepairResult.Exhausted)
            {
                Plugin.Log.LogWarning($"[OrganRepairSync] reject: repair limit reached (liver={liver}).");
                return new JObject();
            }

            // 缺 int 字段一律拒绝（旧实现 ?? 99 放行，属于可伪造漏洞）。
            int surgeonInt = payload.Value<int?>("int") ?? 0;
            if (surgeonInt <= OrganSurgeryGate.MinIntellect)
            {
                Plugin.Log.LogWarning($"[OrganRepairSync] reject: surgeon INT={surgeonInt} too low.");
                return new JObject();
            }

            var result = organState.Repair(liver);
            if (result != Core.Effects.RepairResult.Ok)
            {
                Plugin.Log.LogWarning($"[OrganRepairSync] reject: repair not applied ({result}, liver={liver}).");
                return new JObject();
            }
            if (finalize)
            {
                limb.skinHealth = Mathf.Max(limb.skinHealth, 85f);
                limb.bleedAmount = 0f;
            }
            Plugin.Log?.LogInfo($"[OrganRepairSync] repaired liver={liver} finalize={finalize} on '{pid}'.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganRepairSync] server apply failed: {ex.Message}");
        }
        return new JObject();
    }

    private static string? GetPidForBody(Body body) => Runtime.Compat.TogetherCompat.PidOf(body);
}
