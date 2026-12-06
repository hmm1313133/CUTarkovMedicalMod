using System;
using System.Collections.Generic;
using System.Linq;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// R2 第一批针剂的数值核对。期望值是 v0.5 对应 *ItemSystem.cs 的代码常量 / 字面量（已删除的文件），
/// 原样写死在这里：数据定义若与旧值不符会直接失败。
/// </summary>
internal static class R2Parity
{
    public static void Register(TestRunner runner)
    {
        runner.Add("parity mildronate: 1500s 增益、上限 +10%、恢复 +50%、前 900s 每秒饱食/水分 -0.1、纤颤 ×0.8", () =>
        {
            var s = Get("mildronate");
            Check.True(s.Stimulated, "stimulated");
            Phases(s, ("delay", 1f), ("buff", 1500f));
            var buff = s.FindPhase("buff")!.Ops;
            Check.Close(0.10f, One(buff, OpKind.StaminaCapBonus).A, 1e-6f, "cap");
            Check.Close(0.50f, One(buff, OpKind.StaminaRecoveryBonus).A, 1e-6f, "recovery");
            Check.True(IndexOf(buff, OpKind.StaminaCapBonus) < IndexOf(buff, OpKind.StaminaRecoveryBonus), "cap before recovery (v0.5 order)");
            var drain = Window(s, "drain", "buff", 0f, 900f);
            Ticks(drain.Ops, BodyField.Hunger, -0.1f, 1f, min: 0f);
            Ticks(drain.Ops, BodyField.Thirst, -0.1f, 1f, min: 0f);
            var fib = s.OnApply.Single(a => a.Kind == ActionKind.ScaleField);
            Check.Equal(BodyField.FibrillationProgress, fib.Field);
            Check.Close(0.8f, fib.Amount, 1e-6f, "fibrillation x(1-0.20)");
            Notes(s.OnRefresh, "mildronate.ot.0");
            Notes(s.OnApply, "mildronate.ot.1");
            Check.Equal(0, s.FindPhase("delay")!.Display!.PositiveKeys.Length, "delay clears descriptions");
        });

        runner.Add("parity trimadol: 360s 每秒耐力 +1（上限 100）、阿片 +30、第 5 秒起每秒饱食/水分 -0.2", () =>
        {
            var s = Get("trimadol");
            Check.True(s.Stimulated, "stimulated");
            Phases(s, ("delay", 1f), ("buff", 360f));
            var rate = One(s.FindPhase("buff")!.Ops, OpKind.FieldRate);
            Check.Equal(BodyField.Stamina, rate.Field);
            Check.Close(1f, rate.A, 0f, "+1/s");
            Check.Close(100f, rate.Max, 0f, "cap 100");
            Check.Close(30f, s.OnApply.Single(a => a.Kind == ActionKind.AddOpiate).Amount, 0f, "opiate");
            var drain = Window(s, "drain", "buff", 5f, 355f);
            Ticks(drain.Ops, BodyField.Hunger, -0.2f, 1f, min: 0f);
            Ticks(drain.Ops, BodyField.Thirst, -0.2f, 1f, min: 0f);
            Check.False(s.FindPhase("buff")!.Ops.Any(o => o.Kind == OpKind.StaminaRecoveryBonus), "no +80% recovery (comment only)");
        });

        runner.Add("parity 2a2btg: 1200s 负重 +4、心情 +5（上限 100）、前 900s 每秒水分 -0.1", () =>
        {
            var s = Get("2a2btg");
            Check.False(s.Stimulated, "not stimulated");
            Phases(s, ("delay", 1f), ("buff", 1200f));
            Check.Close(4f, One(s.FindPhase("buff")!.Ops, OpKind.CarryWeightBonus).A, 0f, "carry +4 (comment said +7)");
            var mood = s.OnApply.Single(a => a.Kind == ActionKind.AddField);
            Check.Equal(BodyField.Happiness, mood.Field);
            Check.Close(5f, mood.Amount, 0f);
            Check.Close(100f, mood.Max, 0f);
            Ticks(Window(s, "drain", "buff", 0f, 900f).Ops, BodyField.Thirst, -0.1f, 1f, min: 0f);
            Check.True(s.OnApply.Any(a => a.Kind == ActionKind.Note && a.Key == "2a2btg.ot.1" && a.Args.SequenceEqual(new[] { "5" })), "note arg");
        });

        runner.Add("parity sj12: 降温 -0.05/s（基准 -4）、600s 每秒饱食/水分 +0.2（上限 105）、120s 升温 +0.15/s（基准 +4）", () =>
        {
            var s = Get("sj12");
            Phases(s, ("delay", 1f), ("buff", 600f), ("debuff", 120f));
            var buff = s.FindPhase("buff")!.Ops;
            var cool = One(buff, OpKind.TemperatureDrift);
            Check.Close(-0.05f, cool.A, 1e-6f);
            Check.Close(-4f, cool.B, 0f);
            Ticks(buff, BodyField.Hunger, 0.2f, 1f, max: 105f);
            Ticks(buff, BodyField.Thirst, 0.2f, 1f, max: 105f);
            var heat = One(s.FindPhase("debuff")!.Ops, OpKind.TemperatureDrift);
            Check.Close(0.15f, heat.A, 1e-6f, "literal 0.15 (comment said 0.05)");
            Check.Close(4f, heat.B, 0f);
            Check.True(s.OnFirstApply.Any(a => a.Kind == ActionKind.RecordTemperatureBaseline), "baseline only on first apply");
            Check.False(s.OnApply.Any(a => a.Kind == ActionKind.RecordTemperatureBaseline), "refresh keeps baseline");
            Check.Close(4f, s.OnApply.Single(a => a.Kind == ActionKind.AddSickness).Amount, 0f, "sickness");
            var weight = s.OnApply.Single(a => a.Kind == ActionKind.AddField && a.Field == BodyField.WeightOffset);
            Check.Close(-6f, weight.Amount, 0f, "weight");
            Check.Equal("sj12.buff_side", s.FindPhase("debuff")!.Display!.NameKey);
            Check.Equal("", s.FindPhase("debuff")!.CountdownGroup, "debuff counts down on its own");
        });

        runner.Add("parity sj1: 300s 上限 +10%、恢复 +50%、每秒饱食/水分 -0.1、患病 +10、阿片 +5", () =>
        {
            var s = Get("sj1");
            Check.True(s.Stimulated, "stimulated");
            Phases(s, ("delay", 1f), ("buff", 300f));
            var buff = s.FindPhase("buff")!.Ops;
            Check.Close(0.10f, One(buff, OpKind.StaminaCapBonus).A, 1e-6f);
            Check.Close(0.50f, One(buff, OpKind.StaminaRecoveryBonus).A, 1e-6f);
            Ticks(buff, BodyField.Hunger, -0.1f, 1f, min: 0f);
            Ticks(buff, BodyField.Thirst, -0.1f, 1f, min: 0f);
            Check.Close(10f, s.OnApply.Single(a => a.Kind == ActionKind.AddSickness).Amount, 0f);
            Check.Close(5f, s.OnApply.Single(a => a.Kind == ActionKind.AddOpiate).Amount, 0f);
            Notes(s.OnApply, "sj1.ot.1", "sj1.ot.2");
        });

        runner.Add("parity pnb: 指甲修复、前 120s 每秒肌肉 +0.2、增益结束力量经验 -200、60s 颤抖 4", () =>
        {
            var s = Get("pnb");
            Phases(s, ("delay", 1f), ("buff", 300f), ("side", 60f));
            var heal = Window(s, "heal", "buff", 0f, 120f);
            var muscle = heal.Ops.Single(o => o.Kind == OpKind.LimbFieldTick);
            Check.Equal(BodyField.LimbMuscleHealth, muscle.Field);
            Check.Close(0.2f, muscle.A, 1e-6f);
            Check.Close(100f, muscle.Max, 0f);
            Check.True(heal.Ops.Any(o => o.Kind == OpKind.FieldTick && o.Field == BodyField.ClawHealth && o.Min == 100f), "claw restored each tick");
            Check.True(s.FindPhase("buff")!.OnEnter.Any(a => a.Field == BodyField.ClawHealth && a.Min == 100f), "claw restored on buff start");
            var side = s.FindPhase("side")!;
            Check.Close(200f, side.OnEnter.Single(a => a.Kind == ActionKind.ReduceExp && a.Stat == SkillStat.Strength).Amount, 0f);
            Check.Close(4f, One(side.Ops, OpKind.Tremor).A, 0f, "tremor");
            Check.Equal("pnb.buff_side", side.Display!.NameKey);
            Check.Equal("pnb.buff_alt", heal.Display!.NameKey);
            Check.Equal("pnb.buff_alt2", s.FindPhase("buff")!.Display!.NameKey);
        });

        runner.Add("parity propital: 900s 每秒肌肉/表皮 +0.2、阿片 +20、患病 +10、第 180s 经验 -90/-90、第 600s 起管视+颤抖", () =>
        {
            var s = Get("propital");
            Phases(s, ("delay", 1f), ("buff", 900f));
            var buff = s.FindPhase("buff")!.Ops;
            Check.True(buff.Any(o => o.Kind == OpKind.LimbFieldTick && o.Field == BodyField.LimbMuscleHealth && o.A == 0.2f && o.Max == 100f), "muscle");
            Check.True(buff.Any(o => o.Kind == OpKind.LimbFieldTick && o.Field == BodyField.LimbSkinHealth && o.A == 0.2f && o.Max == 100f), "skin");
            Check.Close(20f, s.OnApply.Single(a => a.Kind == ActionKind.AddOpiate).Amount, 0f);
            Check.Close(10f, s.OnApply.Single(a => a.Kind == ActionKind.AddSickness).Amount, 0f);
            var penalty = Window(s, "penalty", "buff", 180f, 720f);
            var exp = penalty.OnOpen.Where(a => a.Kind == ActionKind.ReduceExp).ToList();
            Check.Equal(SkillStat.Resilience, exp[0].Stat, "RES first");
            Check.Equal(SkillStat.Strength, exp[1].Stat, "then STR");
            Check.True(exp.All(e => e.Amount == 90f), "-90 each");
            var side = Window(s, "side", "buff", 600f, 300f);
            var tv = One(side.Ops, OpKind.TunnelVision);
            Check.Close(0f, tv.A, 0f);
            Check.Close(0.25f, tv.B, 0f);
            Check.Close(4f, One(side.Ops, OpKind.Tremor).A, 0f);
        });

        runner.Add("parity p22: 660s、前 600s 肌肉伤害 -30%、第 60s 起只显示（v0.5 负值加成从未生效）", () =>
        {
            var s = Get("p22");
            Check.True(s.Stimulated, "stimulated");
            Phases(s, ("main", 660f));
            Check.Close(0.30f, One(Window(s, "reduce", "main", 0f, 600f).Ops, OpKind.MuscleDamageReduction).A, 1e-6f);
            var side = Window(s, "side", "main", 60f, 600f);
            Check.Equal(0, side.Ops.Count, "stamina -10% never applied in v0.5");
            Check.True(side.OnOpen.Any(a => a.Kind == ActionKind.Note && a.Key == "p22.ot.1" && a.Negative), "note");
        });

        runner.Add("parity etg_c: 60s 每秒肌肉 +1、血容量每秒 +0.1L（补到满）；之后胸痛 +40、力量经验 -200、20s 每秒饱食/水分 -1", () =>
        {
            var s = Get("etg_c");
            Phases(s, ("buff", 60f), ("debuff", 20f));
            var buff = s.FindPhase("buff")!.Ops;
            Check.True(buff.Any(o => o.Kind == OpKind.LimbFieldTick && o.Field == BodyField.LimbMuscleHealth && o.A == 1f && o.Max == 100f), "muscle +1");
            var blood = buff.Single(o => o.Kind == OpKind.BloodVolumeLiters);
            Check.Close(0.1f, blood.A, 1e-6f, "0.1L/秒（游戏显示的升数）");
            Check.Close(100f, blood.Max, 0f, "内部刻度满值 100");
            Check.True(blood.Soft, "只补到满，不把已高于 100 的压回");
            Check.False(buff.Any(o => o.Kind == OpKind.FieldTick && o.Field == BodyField.BloodVolume),
                "不再用固定内部增量（角色 bloodScale 不同，升数不等量）");
            var debuff = s.FindPhase("debuff")!;
            var pain = debuff.OnEnter.Single(a => a.Kind == ActionKind.AddFirstLimbField);
            Check.Equal(LimbFilter.VitalNonHead, pain.Limbs);
            Check.Close(40f, pain.Amount, 0f, "chest pain 40 (comment said 15)");
            Check.True(pain.Then.Any(a => a.Key == "etg_c.ot.1"), "note only when a chest limb exists");
            Check.Close(200f, debuff.OnEnter.Single(a => a.Kind == ActionKind.ReduceExp).Amount, 0f);
            Ticks(debuff.Ops, BodyField.Hunger, -1f, 1f, min: 0f);
            Ticks(debuff.Ops, BodyField.Thirst, -1f, 1f, min: 0f);
        });

        runner.Add("parity zagustin: 止血、黏度 +50、600s 阻断出血、每秒水分 -0.3 共 119 次", () =>
        {
            var s = Get("zagustin");
            Phases(s, ("main", 600f));
            One(s.FindPhase("main")!.Ops, OpKind.BlockBleeding);
            Check.True(s.OnApply.Any(a => a.Kind == ActionKind.StopAllBleeding), "stop bleeding");
            var visc = s.OnApply.Single(a => a.Kind == ActionKind.AddField);
            Check.Equal(BodyField.BloodViscosity, visc.Field);
            Check.Close(50f, visc.Amount, 0f);
            var side = s.FindWindow("side")!;
            Ticks(side.Ops, BodyField.Thirst, -0.3f, 1f, min: 0f);
            Check.Equal(119, TickCount(side.Duration, 1f), "v0.5 drained 119 times");
        });

        runner.Add("parity cu_morphine: 阿片 +100、原版 Eat(-10) 与 Drink(-15)、buff 10 秒", () =>
        {
            var s = Get("cu_morphine");
            Phases(s, ("display", 10f));
            Check.Close(100f, s.OnApply.Single(a => a.Kind == ActionKind.AddOpiate).Amount, 0f, "opiate (comment said 35)");
            Check.Close(-10f, s.OnApply.Single(a => a.Kind == ActionKind.CallEat).Amount, 0f);
            Check.Close(-15f, s.OnApply.Single(a => a.Kind == ActionKind.CallDrink).Amount, 0f);
            Check.True(IndexOf(s.OnApply, ActionKind.AddOpiate) < IndexOf(s.OnApply, ActionKind.CallEat), "opiate before eat");
        });

        runner.Add("parity mule: 2400s 负重 +10、意识上限 90（每 0.5s）、前 1500s 每秒肌肉 -0.1、患病 +10", () =>
        {
            var s = Get("mule");
            Phases(s, ("delay", 1f), ("buff", 2400f));
            var buff = s.FindPhase("buff")!.Ops;
            Check.Close(10f, One(buff, OpKind.CarryWeightBonus).A, 0f);
            var cap = One(buff, OpKind.FieldCap);
            Check.Equal(BodyField.Consciousness, cap.Field);
            Check.Close(90f, cap.A, 0f);
            Check.Close(0.5f, cap.Interval, 0f);
            var drain = Window(s, "debuff", "buff", 0f, 1500f).Ops.Single(o => o.Kind == OpKind.LimbFieldTick);
            Check.Close(-0.1f, drain.A, 1e-6f, "muscle -0.1 (comment said -0.2)");
            Check.Close(0f, drain.Min, 0f);
            Check.Close(10f, s.OnApply.Single(a => a.Kind == ActionKind.AddSickness).Amount, 0f);
        });

        runner.Add("parity r1e: 心情 +15、180s 脑 +30/创伤 -40、60s 患病 -65/听力 -50、30–90s 饱食 -1/体重 -0.04、300s 中风 -200、120s 20% 纤颤 +10", () =>
        {
            var s = Get("r1e");
            Phases(s, ("main", 180f), ("tail", 120f));
            var main = s.FindPhase("main")!.Ops;
            Rate(main, BodyField.BrainHealth, 30f / 180f);
            Rate(main, BodyField.TraumaAmount, -40f / 180f);
            Rate(main, BodyField.StrokeAmount, -200f / 300f);
            Rate(s.FindPhase("tail")!.Ops, BodyField.StrokeAmount, -200f / 300f);
            Check.True(main.Any(o => o.Kind == OpKind.FieldEqualsPhaseRemaining && o.Field == BodyField.BrainGrowSickness), "RNRS moodle driver");
            var cleanse = Window(s, "cleanse", "main", 0f, 60f).Ops;
            Rate(cleanse, BodyField.SicknessAmount, -65f / 60f);
            Rate(cleanse, BodyField.HearingLoss, -50f / 60f);
            var side = Window(s, "side", "main", 30f, 60f).Ops;
            Rate(side, BodyField.Hunger, -1f);
            Rate(side, BodyField.WeightOffset, -0.04f);
            var chance = Window(s, "fibrillation", "main", 120f, 60f).OnOpen.Single(a => a.Kind == ActionKind.Chance);
            Check.Close(0.20f, chance.Amount, 1e-6f, "20% (comment said 30%)");
            Check.True(chance.Then.Any(a => a.Kind == ActionKind.SetFlag && a.Field == BodyField.FibrillationForced && a.Flag), "forced");
            Check.True(chance.Then.Any(a => a.Kind == ActionKind.AddField && a.Field == BodyField.FibrillationProgress && a.Amount == 10f), "+10");
            var mood = s.OnApply.Single(a => a.Kind == ActionKind.AddField);
            Check.Close(15f, mood.Amount, 0f);
            Check.Close(-100f, mood.Min, 0f);
            Check.Close(100f, mood.Max, 0f);
        });

        // ---------------------------------------------------------------- 时间线工具
        runner.Add("timeline: 周期累加器按间隔触发并保留余数", () =>
        {
            float acc = 0f;
            Check.Equal(0, EffectTimeline.Ticks(ref acc, 0.6f, 1f));
            Check.Equal(1, EffectTimeline.Ticks(ref acc, 0.6f, 1f));
            Check.Close(0.2f, acc, 1e-5f);
            Check.Equal(2, EffectTimeline.Ticks(ref acc, 2.0f, 1f));
        });

        runner.Add("timeline: 软钳制不把已越界的值拉回，硬钳制会", () =>
        {
            Check.Close(100f, EffectTimeline.SoftClamp(99.5f, 100.3f, float.NaN, 100f), 0f, "tops up to cap");
            Check.Close(120f, EffectTimeline.SoftClamp(120f, 120.8f, float.NaN, 100f), 0f, "already above: unchanged");
            Check.Close(100f, EffectTimeline.Clamp(120.8f, float.NaN, 100f), 0f, "hard clamp pulls back");
        });

        runner.Add("timeline: 阶段进入事件与分组倒计时", () =>
        {
            var s = Get("pnb");
            int phase = 0; float elapsed = 0f;
            var entered = new List<int>();
            EffectTimeline.Advance(s, ref phase, ref elapsed, 301.5f, entered);
            Check.True(entered.SequenceEqual(new[] { 1, 2 }), "entered buff then side");
            Check.Equal(2, phase);
            Check.Close(60f - 0.5f, EffectTimeline.CountdownRemaining(s, 2, 0.5f), 1e-4f, "side counts its own 60s");
            Check.Close(300f + 0.5f, EffectTimeline.CountdownRemaining(s, 0, 0.5f), 1e-4f, "v0.5 delay showed delay+buff only");
        });
    }

    private static EffectSpec Get(string id)
    {
        Check.True(EffectCatalog.TryGet(id, out var spec), $"'{id}' in catalog");
        return spec;
    }

    private static void Phases(EffectSpec s, params (string id, float duration)[] expected)
    {
        Check.Equal(expected.Length, s.Phases.Count, $"{s.Id} phase count");
        for (int i = 0; i < expected.Length; i++)
        {
            Check.Equal(expected[i].id, s.Phases[i].Id, $"{s.Id} phase {i}");
            Check.Close(expected[i].duration, s.Phases[i].Duration, 1e-4f, $"{s.Id} phase '{expected[i].id}' duration");
        }
    }

    private static WindowSpec Window(EffectSpec s, string id, string phase, float start, float duration)
    {
        var w = s.FindWindow(id);
        Check.True(w != null, $"{s.Id} window '{id}'");
        Check.Equal(phase, w!.PhaseId, $"{s.Id} window '{id}' phase");
        Check.Close(start, w.Start, 1e-4f, $"{s.Id} window '{id}' start");
        Check.Close(duration, w.Duration, 1e-4f, $"{s.Id} window '{id}' duration");
        return w;
    }

    private static OpSpec One(IEnumerable<OpSpec> ops, OpKind kind)
    {
        var found = ops.Where(o => o.Kind == kind).ToList();
        Check.Equal(1, found.Count, $"exactly one {kind}");
        return found[0];
    }

    private static int IndexOf(List<OpSpec> ops, OpKind kind) => ops.FindIndex(o => o.Kind == kind);
    private static int IndexOf(List<ActionSpec> actions, ActionKind kind) => actions.FindIndex(a => a.Kind == kind);

    private static void Ticks(IEnumerable<OpSpec> ops, string field, float amount, float interval,
        float min = float.NaN, float max = float.NaN)
    {
        var op = ops.Single(o => o.Kind == OpKind.FieldTick && o.Field == field);
        Check.Close(amount, op.A, 1e-6f, $"{field} per tick");
        Check.Close(interval, op.Interval, 0f, $"{field} interval");
        if (!float.IsNaN(min)) Check.Close(min, op.Min, 0f, $"{field} min");
        if (!float.IsNaN(max)) Check.Close(max, op.Max, 0f, $"{field} max");
    }

    private static void Rate(IEnumerable<OpSpec> ops, string field, float perSecond)
    {
        var op = ops.Single(o => o.Kind == OpKind.FieldRate && o.Field == field);
        Check.Close(perSecond, op.A, 1e-5f, $"{field} per second");
    }

    private static void Notes(IEnumerable<ActionSpec> actions, params string[] keys)
    {
        foreach (var k in keys)
            Check.True(actions.Any(a => a.Kind == ActionKind.Note && a.Key == k), $"note '{k}'");
    }

    /// <summary>窗口 [0, duration) 内按 interval 触发的次数（与 EffectRunner 的累加器一致）。</summary>
    private static int TickCount(float duration, float interval)
    {
        float acc = 0f;
        int n = 0;
        const float dt = 1f / 60f;
        for (float t = 0f; t < duration; t += dt) n += EffectTimeline.Ticks(ref acc, dt, interval);
        return n;
    }
}
