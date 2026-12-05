using System;
using System.Linq;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// v0.6 新框架纯逻辑：时间线推进、回调角色判定、效果定义的数值核对。
/// 数值核对里的期望值是 v0.5 SJ6EffectController 的常量，原样写死，
/// 迁移时数据定义若与旧值不符会直接失败。
/// </summary>
internal static class EffectFrameworkTests
{
    public static void Register(TestRunner runner)
    {
        // ---------------------------------------------------------------- 时间线
        runner.Add("timeline: 阶段边界会把多出的时间带入下一阶段", () =>
        {
            var spec = Sj6Effect.Build();
            int phase = 0; float elapsed = 0f;
            Check.False(EffectTimeline.Advance(spec, ref phase, ref elapsed, 1.5f), "not complete after 1.5s");
            Check.Equal(1, phase, "moved into buff");
            Check.Close(0.5f, elapsed, 1e-4f, "carry-over");
        });

        runner.Add("timeline: 一次跨越全部阶段时标记完成并清零", () =>
        {
            var spec = Sj6Effect.Build();
            int phase = 0; float elapsed = 0f;
            Check.True(EffectTimeline.Advance(spec, ref phase, ref elapsed, 10000f), "complete");
            Check.Equal(spec.Phases.Count, phase);
            Check.Close(0f, elapsed, 1e-6f);
            Check.True(EffectTimeline.IsComplete(spec, phase), "IsComplete");
        });

        runner.Add("timeline: NaN / 负 dt 不推进", () =>
        {
            var spec = Sj6Effect.Build();
            int phase = 1; float elapsed = 10f;
            EffectTimeline.Advance(spec, ref phase, ref elapsed, float.NaN);
            EffectTimeline.Advance(spec, ref phase, ref elapsed, -5f);
            Check.Equal(1, phase);
            Check.Close(10f, elapsed, 1e-6f);
        });

        runner.Add("timeline: 副作用窗口只在增益第 600–900 秒打开", () =>
        {
            var spec = Sj6Effect.Build();
            Check.False(EffectTimeline.IsWindowOpen(spec, "side", 1, 599.9f), "before");
            Check.True(EffectTimeline.IsWindowOpen(spec, "side", 1, 600f), "start");
            Check.True(EffectTimeline.IsWindowOpen(spec, "side", 1, 899.9f), "end");
            Check.False(EffectTimeline.IsWindowOpen(spec, "side", 0, 700f), "wrong phase");
        });

        runner.Add("timeline: 生效操作随阶段与窗口变化，key 稳定", () =>
        {
            var spec = Sj6Effect.Build();
            Check.Equal(0, EffectTimeline.ActiveOps(spec, 0, 0.5f).Count, "delay has no ops");

            var buff = EffectTimeline.ActiveOps(spec, 1, 10f);
            Check.Equal(3, buff.Count, "buff ops");
            Check.True(buff.All(o => o.Key.StartsWith("p:buff:")), "phase keys");

            var side = EffectTimeline.ActiveOps(spec, 1, 650f);
            Check.Equal(5, side.Count, "buff + side ops");
            Check.True(side.Any(o => o.Key == "w:side:0" && o.Value.Kind == OpKind.TunnelVision), "tunnel key");
            Check.True(side.Any(o => o.Key == "w:side:1" && o.Value.Kind == OpKind.Tremor), "tremor key");

            Check.Equal(0, EffectTimeline.ActiveOps(spec, 2, 0f).Count, "completed has no ops");
        });

        runner.Add("timeline: buff 倒计时覆盖延迟 + 增益（与 v0.5 显示一致）", () =>
        {
            var spec = Sj6Effect.Build();
            Check.Close(900.5f, EffectTimeline.CountdownRemaining(spec, 0, 0.5f), 1e-3f, "during delay");
            Check.Close(800f, EffectTimeline.CountdownRemaining(spec, 1, 100f), 1e-3f, "during buff");
            Check.Close(0f, EffectTimeline.CountdownRemaining(spec, 2, 0f), 1e-6f, "after");
            Check.Equal("15:00", EffectTimeline.FormatCountdown(900.4f));
            Check.Equal("0:00", EffectTimeline.FormatCountdown(-3f));
        });

        // ---------------------------------------------------------------- 回调角色
        runner.Add("invocation: 角色判定覆盖单机 / 主机 / 施救者预测 / 旁观重放", () =>
        {
            Check.Equal(InvocationRole.Solo, InvocationRules.Resolve(false, false, false));
            Check.Equal(InvocationRole.Solo, InvocationRules.Resolve(false, true, true), "offline ignores flags");
            Check.Equal(InvocationRole.Authority, InvocationRules.Resolve(true, true, false));
            Check.Equal(InvocationRole.Authority, InvocationRules.Resolve(true, true, true), "host relay scope is still authority");
            Check.Equal(InvocationRole.HealerPredict, InvocationRules.Resolve(true, false, false));
            Check.Equal(InvocationRole.Replay, InvocationRules.Resolve(true, false, true));
        });

        runner.Add("invocation: 只有单机与主机修改数值", () =>
        {
            Check.True(InvocationRules.AppliesSimulation(InvocationRole.Solo), "solo");
            Check.True(InvocationRules.AppliesSimulation(InvocationRole.Authority), "authority");
            Check.False(InvocationRules.AppliesSimulation(InvocationRole.HealerPredict), "predict");
            Check.False(InvocationRules.AppliesSimulation(InvocationRole.Replay), "replay");
        });

        runner.Add("invocation: 主机只在确认施救者是本人时才算本机（防止在主机屏幕替客户端开界面）", () =>
        {
            Check.True(InvocationRules.HealerIsLocal(InvocationRole.Authority, true, true), "host heals");
            Check.False(InvocationRules.HealerIsLocal(InvocationRole.Authority, true, false), "client heals via host");
            Check.False(InvocationRules.HealerIsLocal(InvocationRole.Authority, false, true), "unknown healer");
            Check.True(InvocationRules.HealerIsLocal(InvocationRole.HealerPredict, false, false), "predict is local");
            Check.False(InvocationRules.HealerIsLocal(InvocationRole.Replay, true, true), "replay never local");
        });

        // ---------------------------------------------------------------- 字段同步分类
        runner.Add("fieldsync: 同步字段与非同步字段不重叠，所有 BodyField 常量都已分类", () =>
        {
            foreach (var f in FieldSync.HealthSynced)
                Check.False(FieldSync.NotHealthSynced.Contains(f), $"'{f}' in both");
            Check.True(FieldSync.IsClassified("miscShakeIntensity"), "tremor field");
            Check.True(FieldSync.IsClassified("bloodVolume"), "health-synced field");
            Check.False(FieldSync.IsClassified("notAField"), "unknown field");
            foreach (var f in typeof(BodyField).GetFields())
                Check.True(FieldSync.IsClassified((string)f.GetValue(null)!), $"BodyField.{f.Name} not classified");
        });

        // ---------------------------------------------------------------- 目录
        runner.Add("catalog: 所有定义通过结构校验，物品 id 唯一", () =>
        {
            Check.True(EffectCatalog.All.Count >= 1, "at least sj6");
            Check.Equal(EffectCatalog.All.Count,
                EffectCatalog.All.Select(e => e.ItemId).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "item ids");
            Check.True(EffectCatalog.TryGetByItem("SJ6", out var s) && s.Id == "sj6", "case-insensitive lookup");
        });

        // ---------------------------------------------------------------- 数值核对（v0.5 原值）
        runner.Add("parity sj6: 时长、加成、副作用与 v0.5 完全一致", () =>
        {
            var spec = Sj6Effect.Build();
            Check.Equal("sj6", spec.ItemId);
            Check.True(spec.Stimulated, "stimulated status bar");

            Check.Equal(2, spec.Phases.Count);
            Check.Close(1f, spec.FindPhase("delay")!.Duration, 0f, "ActivationDelay");
            Check.Close(900f, spec.FindPhase("buff")!.Duration, 0f, "BuffDuration");

            var buff = spec.FindPhase("buff")!.Ops;
            Check.Close(0.20f, Op(buff, OpKind.StimulantMultiplier).A, 0f, "SpeedBoost");
            Check.Close(0.20f, Op(buff, OpKind.JumpScale).A, 0f, "JumpBoost");
            Check.Close(0.20f, Op(buff, OpKind.StaminaCapBonus).A, 0f, "StaminaCapBonus (1.20 - 1)");

            var side = spec.Windows.Single(w => w.Id == "side");
            Check.Close(600f, side.Start, 0f, "DebuffDelay");
            Check.Close(300f, side.Duration, 0f, "DebuffDuration");
            Check.Close(0f, Op(side.Ops, OpKind.TunnelVision).A, 0f, "TunnelVisionIntensity");
            Check.Close(0.25f, Op(side.Ops, OpKind.TunnelVision).B, 0f, "TunnelVisionMax");
            Check.Close(4f, Op(side.Ops, OpKind.Tremor).A, 0f, "StimulantTremorIntensity");

            var sick = spec.OnApply.Single(a => a.Kind == ActionKind.AddSickness);
            Check.Close(25f, sick.Amount, 0f, "SicknessOnUse");
            Check.True(spec.OnApply.Any(a => a.Kind == ActionKind.Note && a.Key == "sj6.ot.1" && a.Negative), "sickness note");
            Check.True(spec.OnRefresh.Any(a => a.Kind == ActionKind.Note && a.Key == "sj6.ot.0"), "refresh note");

            var exp = spec.OnComplete.Where(a => a.Kind == ActionKind.ReduceExp).ToList();
            Check.Equal(2, exp.Count);
            Check.Close(90f, exp.Single(a => a.Stat == SkillStat.Strength).Amount, 0f, "StrengthExpPenalty");
            Check.Close(90f, exp.Single(a => a.Stat == SkillStat.Resilience).Amount, 0f, "ResilienceExpPenalty");
        });

        runner.Add("parity sj6: buff 文案 key 与 v0.5 一致", () =>
        {
            var spec = Sj6Effect.Build();
            var main = EffectTimeline.DisplayFor(spec, 1, 10f);
            Check.Equal("sj6.buff", main.NameKey);
            Check.True(main.PositiveKeys.SequenceEqual(new[] { "sj6.pos.0", "sj6.pos.1" }), "positive");
            Check.Equal(0, main.NegativeKeys.Length, "no negatives before side window");

            var side = EffectTimeline.DisplayFor(spec, 1, 650f);
            Check.Equal("sj6.buff_side", side.NameKey);
            Check.True(side.PositiveKeys.SequenceEqual(new[] { "sj6.pos.0", "sj6.pos.1" }), "side keeps positive (v0.5 null passthrough)");
            Check.True(side.NegativeKeys.SequenceEqual(new[] { "sj6.neg.0", "sj6.neg.1" }), "side negative");
        });

        R2Parity.Register(runner);
        R2Parity2.Register(runner);
        R2Parity3.Register(runner);
        OrganParity.Register(runner);
        R3Parity.Register(runner);
        R4Parity.Register(runner);
    }

    private static OpSpec Op(System.Collections.Generic.IEnumerable<OpSpec> ops, OpKind kind) => ops.Single(o => o.Kind == kind);
}
