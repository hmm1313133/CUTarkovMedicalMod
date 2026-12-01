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
    }

    public static IReadOnlyList<EffectSpec> All => _all;

    public static bool TryGet(string id, out EffectSpec spec) => _byId.TryGetValue(id ?? "", out spec!);

    public static bool TryGetByItem(string itemId, out EffectSpec spec) => _byItem.TryGetValue(itemId ?? "", out spec!);

    public static bool Contains(string id) => _byId.ContainsKey(id ?? "");

    private static void Add(EffectSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Id))
            throw new InvalidOperationException("EffectSpec.Id must not be empty.");
        if (_byId.ContainsKey(spec.Id))
            throw new InvalidOperationException($"Duplicate effect id '{spec.Id}'.");
        if (!string.IsNullOrEmpty(spec.ItemId) && _byItem.ContainsKey(spec.ItemId))
            throw new InvalidOperationException($"Item '{spec.ItemId}' already bound to an effect.");
        if (spec.Phases.Count == 0)
            throw new InvalidOperationException($"Effect '{spec.Id}' has no phases.");
        foreach (var w in spec.Windows)
            if (spec.FindPhase(w.PhaseId) == null)
                throw new InvalidOperationException($"Effect '{spec.Id}' window '{w.Id}' refers to unknown phase '{w.PhaseId}'.");

        _all.Add(spec);
        _byId[spec.Id] = spec;
        if (!string.IsNullOrEmpty(spec.ItemId)) _byItem[spec.ItemId] = spec;
    }
}
