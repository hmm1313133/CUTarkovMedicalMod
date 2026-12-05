using System;
using System.Collections.Generic;

namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 已迁移到新框架的效果定义。物品 id 出现在这里，就由新框架负责使用回调；
/// 同一 id 不允许再有旧的 [MedicalUse] / [MedicalEffect]（测试检查）。
/// </summary>
public static class EffectCatalog
{
    private static readonly List<EffectSpec> _all = new();
    private static readonly Dictionary<string, EffectSpec> _byId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, EffectSpec> _byItem = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, EffectSpec> _resolved = new(StringComparer.OrdinalIgnoreCase);

    static EffectCatalog()
    {
        Add(Sj6Effect.Build());
        // R2 第一批：阶段 + 加成型针剂。
        Add(MildronateEffect.Build());
        Add(TrimadolEffect.Build());
        Add(TwoATwoBtgEffect.Build());
        Add(Sj12Effect.Build());
        Add(Sj1Effect.Build());
        Add(PnbEffect.Build());
        Add(PropitalEffect.Build());
        Add(P22Effect.Build());
        Add(EtgCEffect.Build());
        Add(ZagustinEffect.Build());
        Add(MorphineEffect.Build());
        Add(MuleEffect.Build());
        Add(R1eEffect.Build());
        // R2 第二批。
        Add(Sj9Effect.Build());
        Add(ThreeBtgEffect.Build());
        Add(Xtg12Effect.Build());
        Add(BluebloodEffect.Build());
        Add(Obdolbos2Effect.Build());
        Add(AdrenalineEffect.Build());
        // R2 第三批：随机结果、可叠加。
        Add(ObdolbosEffect.Build());
        // R4：液体药品与外用药（v0.5 没有 buff 界面，都是 Hidden）。
        Add(IbuprofenEffect.Build());
        Add(LibatineEffect.Build());
        Add(GoldenStarEffect.Build());
        Add(MultivitaminEffect.Build());
    }

    public static IReadOnlyList<EffectSpec> All => _all;

    public static bool TryGet(string id, out EffectSpec spec) => _byId.TryGetValue(id ?? "", out spec!);

    public static bool TryGetByItem(string itemId, out EffectSpec spec) => _byItem.TryGetValue(itemId ?? "", out spec!);

    public static bool Contains(string id) => _byId.ContainsKey(id ?? "");

    /// <summary>
    /// 实例实际运行的定义：没有随机结果时就是原定义；有随机结果时是「共有阶段 + 结果阶段」展开后的定义（缓存）。
    /// 时间线、主机推进、表现层都只认这个展开后的定义。
    /// </summary>
    public static bool TryResolve(EffectInstance instance, out EffectSpec spec)
    {
        if (!TryGet(instance.Id, out var baseSpec)) { spec = null!; return false; }
        if (baseSpec.Outcomes.Count == 0) { spec = baseSpec; return true; }
        if (instance.Outcome < 0 || instance.Outcome >= baseSpec.Outcomes.Count) { spec = baseSpec; return true; }

        var key = baseSpec.Id + "#outcome" + instance.Outcome;
        if (_resolved.TryGetValue(key, out spec!)) return true;
        spec = Expand(baseSpec, baseSpec.Outcomes[instance.Outcome]);
        _resolved[key] = spec;
        return true;
    }

    /// <summary>按权重抽取结果序号；roll ∈ [0, 总权重)。纯函数，掷骰由调用方提供。</summary>
    public static int PickOutcome(EffectSpec spec, int roll)
    {
        int acc = 0;
        for (int i = 0; i < spec.Outcomes.Count; i++)
        {
            acc += Math.Max(0, spec.Outcomes[i].Weight);
            if (roll < acc) return i;
        }
        return spec.Outcomes.Count - 1;
    }

    public static int TotalWeight(EffectSpec spec)
    {
        int total = 0;
        foreach (var o in spec.Outcomes) total += Math.Max(0, o.Weight);
        return total;
    }

    private static EffectSpec Expand(EffectSpec baseSpec, OutcomeSpec outcome)
    {
        var spec = new EffectSpec
        {
            Id = baseSpec.Id,
            ItemId = baseSpec.ItemId,
            Stacking = baseSpec.Stacking,
            UseCooldown = baseSpec.UseCooldown,
            Stimulated = baseSpec.Stimulated,
            Hidden = baseSpec.Hidden,
            PerLimb = baseSpec.PerLimb,
            ConditionCost = baseSpec.ConditionCost,
            UseSound = baseSpec.UseSound,
            Display = baseSpec.Display,
            RepeatDisplay = baseSpec.RepeatDisplay,
        };
        spec.Phases.AddRange(baseSpec.Phases);
        spec.Phases.AddRange(outcome.Phases);
        spec.Windows.AddRange(baseSpec.Windows);
        spec.Windows.AddRange(outcome.Windows);
        spec.OnFirstApply.AddRange(baseSpec.OnFirstApply);
        spec.OnRepeatApply.AddRange(baseSpec.OnRepeatApply);
        spec.OnApply.AddRange(baseSpec.OnApply);
        spec.OnRefresh.AddRange(baseSpec.OnRefresh);
        spec.OnComplete.AddRange(baseSpec.OnComplete);
        foreach (var k in baseSpec.FirstInjectionOnlyOps) spec.FirstInjectionOnlyOps.Add(k);
        return spec;
    }

    private static void Add(EffectSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Id))
            throw new InvalidOperationException("EffectSpec.Id must not be empty.");
        if (_byId.ContainsKey(spec.Id))
            throw new InvalidOperationException($"Duplicate effect id '{spec.Id}'.");
        if (!string.IsNullOrEmpty(spec.ItemId) && _byItem.ContainsKey(spec.ItemId))
            throw new InvalidOperationException($"Item '{spec.ItemId}' already bound to an effect.");
        if (spec.Phases.Count == 0 && spec.Outcomes.Count == 0)
            throw new InvalidOperationException($"Effect '{spec.Id}' has no phases.");

        var phaseIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in spec.Phases) phaseIds.Add(p.Id);
        foreach (var o in spec.Outcomes) foreach (var p in o.Phases) phaseIds.Add(p.Id);
        foreach (var w in spec.Windows)
            if (!phaseIds.Contains(w.PhaseId))
                throw new InvalidOperationException($"Effect '{spec.Id}' window '{w.Id}' refers to unknown phase '{w.PhaseId}'.");
        foreach (var o in spec.Outcomes)
            foreach (var w in o.Windows)
                if (!phaseIds.Contains(w.PhaseId))
                    throw new InvalidOperationException($"Effect '{spec.Id}' outcome '{o.Id}' window '{w.Id}' refers to unknown phase '{w.PhaseId}'.");

        _all.Add(spec);
        _byId[spec.Id] = spec;
        if (!string.IsNullOrEmpty(spec.ItemId)) _byItem[spec.ItemId] = spec;
    }
}
