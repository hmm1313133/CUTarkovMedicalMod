using System.Linq;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>R2 第二批针剂的数值核对。期望值是 v0.5 已删除文件里的常量 / 字面量。</summary>
internal static class R2Parity2
{
    public static void Register(TestRunner runner)
    {
        runner.Add("parity sj9: 1200s 体温锁 31℃、第 600s 起胸口肌肉 -0.2/s 与疼痛下限 15、患病 +15、韧性经验 -200", () =>
        {
            var s = Get("sj9");
            Check.Equal(1, s.Phases.Count);
            Check.Close(1200f, s.Phases[0].Duration, 0f);
            var set = s.Phases[0].Ops.Single(o => o.Kind == OpKind.FieldSet);
            Check.Equal(BodyField.Temperature, set.Field);
            Check.Close(31f, set.A, 0f);
            var side = s.FindWindow("side")!;
            Check.Close(600f, side.Start, 0f);
            var muscle = side.Ops.Single(o => o.Kind == OpKind.LimbFieldTick);
            Check.Equal(LimbFilter.Chest, muscle.Limbs);
            Check.Close(-0.2f, muscle.A, 1e-6f);
            Check.Close(0f, muscle.Min, 0f);
            var pain = side.Ops.Single(o => o.Kind == OpKind.LimbFieldFloorTick);
            Check.Equal(BodyField.LimbPain, pain.Field);
            Check.Close(15f, pain.A, 0f);
            Check.Close(15f, s.OnApply.Single(a => a.Kind == ActionKind.AddSickness).Amount, 0f);
            var exp = s.OnApply.Single(a => a.Kind == ActionKind.ReduceExp);
            Check.Equal(SkillStat.Resilience, exp.Stat);
            Check.Close(200f, exp.Amount, 0f);
        });

        runner.Add("parity 3btg: 780s 听觉 +3dB、前 600s 每秒耐力 +0.2、120–240s 每 2 秒饱食 -0.1、600s 起颤抖覆盖 30、韧性经验 +100", () =>
        {
            var s = Get("3btg");
            Check.True(s.Stimulated, "stimulated");
            Check.Close(780f, s.Phases.Single().Duration, 0f);
            Check.Close(3f, s.Phases[0].Ops.Single(o => o.Kind == OpKind.HearingBoost).A, 0f);
            var st = s.FindWindow("stamina")!;
            Check.Close(600f, st.Duration, 0f);
            var stamina = st.Ops.Single();
            Check.Equal(BodyField.Stamina, stamina.Field);
            Check.Close(0.2f, stamina.A, 1e-6f);
            Check.Close(100f, stamina.Max, 0f, "Min(100, ...)");
            var hunger = s.FindWindow("hunger")!;
            Check.Close(120f, hunger.Start, 0f);
            Check.Close(120f, hunger.Duration, 0f);
            var h = hunger.Ops.Single();
            Check.Close(-0.1f, h.A, 1e-6f);
            Check.Close(2f, h.Interval, 0f, "every 2 seconds (unused 0.05/s constant ignored)");
            var tremor = s.FindWindow("tremor")!;
            Check.Close(600f, tremor.Start, 0f);
            Check.Close(180f, tremor.Duration, 0f);
            Check.Close(30f, tremor.Ops.Single(o => o.Kind == OpKind.TremorOverride).A, 0f);
            var exp = s.OnApply.Single(a => a.Kind == ActionKind.AddExp);
            Check.Equal(SkillStat.Resilience, exp.Stat);
            Check.Close(100f, exp.Amount, 0f);
        });

        runner.Add("parity xtg12: 300s 免疫 +70、毒素每秒 -0.1ppm 渐进清除（不锁 0）、前 120s 清除 95% 感染与 70 败血症、第 180s 20% 呕吐、60s 颤抖 60", () =>
        {
            var s = Get("xtg12");
            Check.Equal(2, s.Phases.Count);
            Check.Close(300f, s.FindPhase("detox")!.Duration, 0f);
            Check.Close(60f, s.FindPhase("tremor")!.Duration, 0f);
            var detox = s.FindPhase("detox")!;
            Check.Close(70f, detox.Ops.Single(o => o.Kind == OpKind.ImmunityBonus).A, 0f);
            // 2026-12-06 实机反馈：毒素渐进清除，每秒 0.1 游戏单位（ppm），不再注射瞬间清零、也不再锁 0。
            // 原版 WoundView 用 venomCurrent × 0.1 显示 ppm，所以 1 ppm = 10 代码单位，每秒扣 1 个代码单位。
            Check.Close(10f, CUTarkovMedicalMod.Core.Effects.Xtg12Effect.VenomUnitsPerPpm, 0f, "1 ppm = 10 代码单位");
            Check.Close(1f, CUTarkovMedicalMod.Core.Effects.Xtg12Effect.VenomClearPerSecond, 1e-6f, "0.1 ppm/s = 1 代码单位/s");
            foreach (var field in new[] { BodyField.VenomCurrent, BodyField.VenomTotal })
            {
                var venom = detox.Ops.Single(o => o.Kind == OpKind.FieldTick && o.Field == field);
                Check.Close(-1f, venom.A, 1e-6f, "每秒 -1 代码单位 = -0.1 ppm");
                Check.Close(1f, venom.Interval, 0f, "每秒一次");
                Check.Close(0f, venom.Min, 0f, "下限 0");
            }
            Check.False(s.OnApply.Any(a => a.Kind == ActionKind.AddField && a.Field == BodyField.VenomTotal), "不再注射瞬间清零");
            Check.Close(60f, s.FindPhase("tremor")!.Ops.Single(o => o.Kind == OpKind.TremorOverride).A, 0f);
            var clear = s.FindWindow("clear")!;
            Check.Close(120f, clear.Duration, 0f);
            var inf = clear.Ops.Single(o => o.Kind == OpKind.LimbFieldLinearClear);
            Check.Close(0.95f / 120f, inf.A, 1e-7f, "95% of snapshot over 120 ticks");
            var sepsis = clear.Ops.Single(o => o.Kind == OpKind.FieldTick && o.Field == BodyField.SepticShock);
            Check.Close(-70f / 120f, sepsis.A, 1e-6f, "-70 total (comment said -20%)");
            var vomit = s.FindWindow("vomit")!;
            Check.Close(180f, vomit.Start, 0f);
            Check.Close(0.2f, vomit.OnOpen.Single(a => a.Kind == ActionKind.Chance).Amount, 1e-6f);
            Check.Equal("xtg12.buff_alt", s.FindPhase("tremor")!.Display!.NameKey);
        });

        runner.Add("parity blueblood: 止血、毒液 ×0.3、辐射 -33；前 30s 肌肉 +0.25/s、前 120s 阻断出血；180s 起 60s 免疫 -40、饱食 -0.3/s、33% 呕吐", () =>
        {
            var s = Get("blueblood");
            Check.Close(180f, s.FindPhase("delay")!.Duration, 0f);
            Check.Close(60f, s.FindPhase("side")!.Duration, 0f);
            Check.True(s.OnApply.Any(a => a.Kind == ActionKind.StopAllBleeding), "stop bleeding");
            Check.True(s.OnApply.Count(a => a.Kind == ActionKind.ScaleField && a.Amount == 0.3f) == 2, "venom x0.3 (current + total)");
            var rad = s.OnApply.Single(a => a.Kind == ActionKind.AddField && a.Field == BodyField.RadiationSickness);
            Check.Close(-33f, rad.Amount, 0f, "-33 (comment said -10Gy)");
            Check.Close(0f, rad.Min, 0f);
            var muscle = s.FindWindow("muscle")!;
            Check.Close(30f, muscle.Duration, 0f);
            var m = muscle.Ops.Single();
            Check.Equal(OpKind.LimbFieldRate, m.Kind, "continuous, not per tick");
            Check.Close(0.25f, m.A, 1e-6f);
            Check.Close(120f, s.FindWindow("bleed")!.Duration, 0f);
            var side = s.FindPhase("side")!;
            Check.Close(40f, side.Ops.Single(o => o.Kind == OpKind.ImmunityReduction).A, 0f);
            Check.Close(-0.3f, side.Ops.Single(o => o.Kind == OpKind.FieldTick).A, 1e-6f);
            Check.Close(0.33f, side.OnEnter.Single(a => a.Kind == ActionKind.Chance).Amount, 1e-6f);
        });

        runner.Add("parity obdolbos2: 1800s 恢复惩罚 20%、上限 80%；第一针经验 +350×3 与负重 +10；第二针只提示且负重消失；注射后 300–600s 副作用", () =>
        {
            var s = Get("obdolbos2");
            Check.Close(1f, s.FindPhase("delay")!.Duration, 0f);
            Check.Close(1800f, s.FindPhase("buff")!.Duration, 0f);
            var buff = s.FindPhase("buff")!.Ops;
            Check.Close(0.20f, buff.Single(o => o.Kind == OpKind.StaminaRecoveryPenalty).A, 1e-6f, "20% (comment said 30%)");
            Check.Close(0.80f, buff.Single(o => o.Kind == OpKind.StaminaCapFixed).A, 1e-6f);
            Check.Close(10f, buff.Single(o => o.Kind == OpKind.CarryWeightBonus).A, 0f);
            Check.True(s.FindPhase("permanent")!.Ops.Any(o => o.Kind == OpKind.CarryWeightBonus), "carry stays after buff");
            Check.True(s.FirstInjectionOnlyOps.SetEquals(new[] { "p:buff:2", "p:permanent:0" }), "carry only on first injection");

            var exp = s.OnFirstApply.Where(a => a.Kind == ActionKind.AddExp).ToList();
            Check.Equal(3, exp.Count);
            Check.True(exp.All(e => e.Amount == 350f), "+350 exp (comment said +8 stats)");
            Check.True(new[] { SkillStat.Strength, SkillStat.Resilience, SkillStat.Intelligence }.All(st => exp.Any(e => e.Stat == st)), "STR/RES/INT");
            Check.True(s.OnRepeatApply.Any(a => a.Key == "obdolbos2.ot.2"), "repeat note");
            Check.False(s.OnApply.Any(a => a.Kind == ActionKind.AddExp), "no exp on repeat");

            var side = s.FindWindow("side")!;
            Check.Close(299f, side.Start, 0f, "300s after injection = buff phase second 299");
            Check.Close(300f, side.Duration, 0f);
            Check.True(side.Ops.Any(o => o.Kind == OpKind.LimbFieldTick && o.Limbs == LimbFilter.HeadOrVital && o.A == -0.5f), "head/vital muscle");

            // 第二针起负重加成被排除（时间线层面直接验证）。
            var first = EffectTimeline.ActiveOps(s, 1, 10f, 1).Select(o => o.Value.Kind).ToList();
            var repeat = EffectTimeline.ActiveOps(s, 1, 10f, 2).Select(o => o.Value.Kind).ToList();
            Check.True(first.Contains(OpKind.CarryWeightBonus), "first injection has carry");
            Check.False(repeat.Contains(OpKind.CarryWeightBonus), "repeat injection loses carry");
            Check.Equal("obdolbos2.buff_alt", EffectTimeline.DisplayFor(s, 1, 10f, 2).NameKey);
            Check.Equal("obdolbos2.buff_alt2", EffectTimeline.DisplayFor(s, 1, 400f, 2).NameKey);
            Check.Equal("obdolbos2.buff_side", EffectTimeline.DisplayFor(s, 1, 400f, 1).NameKey);
        });

        runner.Add("parity adrenaline: 原版 epinephrine 20 + oxyline 10，只有一次性提示", () =>
        {
            var s = Get("adrenaline");
            var liquids = s.OnApply.Where(a => a.Kind == ActionKind.InjectLiquid).ToList();
            Check.Equal("epinephrine", liquids[0].Key);
            Check.Close(20f, liquids[0].Amount, 0f);
            Check.Equal("oxyline", liquids[1].Key);
            Check.Close(10f, liquids[1].Amount, 0f);
            Check.True(s.OnApply.Any(a => a.Key == "adrenaline.ot.0"), "note");
            Check.Close(EffectNote.DefaultSeconds, s.Phases.Single().Duration, 0f, "10s like ShowOneTimeEffect");
        });
    }

    private static EffectSpec Get(string id)
    {
        Check.True(EffectCatalog.TryGet(id, out var spec), $"'{id}' in catalog");
        return spec;
    }
}
