using System;
using CUTarkovMedicalMod.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>手术菜单里的肢体处置：止血 / 缝合收尾 / 拔破片 / 骨折内固定（脱臼复位走原版 DislocationMinigame，不在这里）。</summary>
internal static class LimbSurgery
{
    internal const string OpStopBleed = "bleed";
    internal const string OpFracture = "fracture";
    internal const string OpFixFracture = "fracture_fix";
    /// <summary>缝合收尾：消毒 + 术后疼痛，保留剩余出血（旧 OpStopBleed 会把出血清零）。</summary>
    internal const string OpCloseWound = "close_wound";

    internal static bool CanStopBleed(Limb limb) => limb != null && limb.bleedAmount > 0.05f;
    /// <summary>
    /// 能不能做骨折内固定：只认骨折。
    /// 原版 <c>dislocated</c> 与 <c>broken</c> 是两个独立字段，而 <see cref="FixFracture"/> 只解除 broken，
    /// 旧写法 <c>broken || dislocated</c> 让纯脱臼也能开这台手术：白扣整台耐久，脱臼却没解决。
    /// 脱臼要走「复位脱臼」（DoDislocation → 原版 DislocationMinigame）。
    /// </summary>
    internal static bool CanFracture(Limb limb) => limb != null && limb.broken;
    internal static bool CanShrapnel(Limb limb) => limb.shrapnel > 0;

    /// <summary>止血时创口消毒的秒数（与手术小游戏主机分支原本的 300 秒一致）。</summary>
    internal const float BleedDisinfectSeconds = 300f;

    /// <summary>
    /// 止血：清空该肢体出血，少量疼痛，并消毒。
    ///
    /// v0.6（第二轮）：消毒原先只在 <c>OrganRepairMinigame.ApplyProcedure</c> 的主机本地分支，
    /// 客机走 <see cref="LimbProcedureSync"/> 时主机 handler 调用的就是本方法，于是联机止血后从不消毒。
    /// 第一轮把消毒并入这里后仍然不生效：客机缝合阶段逐针提交 <c>bleedCap</c>，
    /// 主机执行 <c>bleedAmount = Min(当前, cap)</c>，缝完最后一针时主机出血已归零，
    /// 随后止血请求在 <see cref="CanStopBleed"/>（要求 bleedAmount &gt; 0.05）处直接 return false，
    /// 消毒与疼痛都被跳过（实机日志：6 次 <c>[LimbProc] op=bleed ok=False</c>）。
    ///
    /// 因此消毒改为独立于出血量：只要确认做了止血处置就消毒。
    /// 手术菜单的 <c>CanStopBleed</c> 入口检查保持不变（没有出血时菜单本来就不该让玩家点）。
    /// </summary>
    internal static bool StopBleed(Limb limb)
    {
        if (limb == null) return false;
        limb.bleedAmount = 0f;
        limb.pain += 6f;
        Runtime.Simulation.FieldWrites.SetDisinfect(limb, BleedDisinfectSeconds);
        return true;
    }

    /// <summary>
    /// 缝合收尾：消毒 + 术后疼痛，**不清空剩余出血**。
    /// 止血手术每针只减掉 0.05 升/分钟（见 <see cref="BleedSuturePlan"/>），
    /// 缝不完的出血要留给下一次手术，所以不能再走 <see cref="StopBleed"/>（它会把出血直接清零）。
    /// 疼痛与消毒都经同步通道写：Framework 里直接写原版字段的位置已被冻结，
    /// 新增写入一律走 FieldWrites / SurgerySideEffectSync。
    /// </summary>
    internal static bool CloseWound(Limb limb)
    {
        if (limb == null) return false;
        SurgerySideEffectSync.AddLimbDelta(limb, 6f, 0f, 0f);
        SurgerySideEffectSync.Disinfect(limb, BleedDisinfectSeconds);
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
            OpCloseWound => CloseWound(limb),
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
                : Runtime.Compat.TogetherCompat.BodyOf(pid!);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return new JObject();

            var limb = body.limbs[limbIndex];
            if (limb == null || limb.dismembered) return new JObject();

            bool ok = op switch
            {
                LimbSurgery.OpStopBleed => LimbSurgery.StopBleed(limb),
                LimbSurgery.OpCloseWound => LimbSurgery.CloseWound(limb),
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

    private static string? PidOf(Body body) => Runtime.Compat.TogetherCompat.PidOf(body);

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
            case LimbSurgery.OpCloseWound:
                LimbSurgery.CloseWound(limb);
                break;
        }
    }
}
