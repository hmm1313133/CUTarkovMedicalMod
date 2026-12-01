using CUCoreLib.Helpers;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 从 <see cref="MedicalBodyState"/> 汇总数值加成，供 Core/MedicalFormula 写入 CUCoreLib 的 CCLBody。
/// 只统计主机端已生效的操作（Active），与 v0.5 控制器「生效中才计入」一致。
/// </summary>
internal static class EffectBonuses
{
    /// <summary>负重上限加成：所有生效中的 CarryWeightBonus 相加（与 v0.5 多来源相加一致）。</summary>
    public static float CarryWeight(Body body)
    {
        if (body == null) return 0f;
        var state = body.GetStatus<MedicalBodyState>();
        if (state.Effects.Count == 0) return 0f;

        float total = 0f;
        foreach (var inst in state.Effects.Values)
        {
            if (inst.Completed || !EffectCatalog.TryResolve(inst, out var spec)) continue;
            foreach (var op in EffectTimeline.ActiveOps(spec, inst.Phase, inst.Elapsed, inst.InjectionCount))
                if (op.Value.Kind == OpKind.CarryWeightBonus && inst.Active.ContainsKey(op.Key))
                    total += op.Value.A;
        }
        return total;
    }
}
