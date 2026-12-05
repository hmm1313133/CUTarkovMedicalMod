using System.Linq;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>R2 第三批：Obdolbos 随机结果、叠加、权重与各结果数值核对（期望值来自 v0.5 已删除文件）。</summary>
internal static class R2Parity3
{
    public static void Register(TestRunner runner)
    {
        runner.Add("parity obdolbos: 叠加、全局 1 秒冷却、5 秒延迟、8 个结果总权重 121（注释写 115）", () =>
        {
            Check.True(EffectCatalog.TryGet("obdolbos", out var s), "in catalog");
            Check.True(s.Stacking, "each injection is its own instance");
            Check.Close(1f, s.UseCooldown, 0f);
            Check.Close(5f, s.Phases.Single().Duration, 0f, "delay");
            Check.Equal(8, s.Outcomes.Count);
            Check.Equal(121, EffectCatalog.TotalWeight(s));
            Check.True(s.Outcomes.Select(o => o.Weight).SequenceEqual(new[] { 7, 16, 13, 16, 15, 19, 15, 20 }), "weights");
            Check.True(s.OnApply.Any(a => a.Kind == ActionKind.RecordTemperatureBaseline), "temperature baseline at injection");
        });

        runner.Add("obdolbos: 权重区间与 v0.5 累计判定一致", () =>
        {
            EffectCatalog.TryGet("obdolbos", out var s);
            (int roll, string id)[] cases =
            {
                (0, "godmode"), (6, "godmode"), (7, "mindwipe"), (22, "mindwipe"), (23, "physrecovery"),
                (36, "braindamage"), (52, "instantdeath"), (67, "metabolic"), (86, "combatstim"),
                (101, "radioactive"), (120, "radioactive"),
            };
            foreach (var (roll, id) in cases)
                Check.Equal(id, s.Outcomes[EffectCatalog.PickOutcome(s, roll)].Id, $"roll {roll}");
        });

        runner.Add("obdolbos: 展开后的定义 = 共有延迟 + 结果阶段，结果写进实例状态", () =>
        {
            foreach (var (idx, phase, duration) in new[] { (0, "godmode", 630f), (2, "physrecovery", 600f), (5, "metabolic", 30f), (6, "combatstim", 1200f), (4, "instantdeath", 10f) })
            {
                var inst = new EffectInstance { Id = "obdolbos", Key = "obdolbos#0", Outcome = idx };
                Check.True(EffectCatalog.TryResolve(inst, out var spec), "resolve");
                Check.Equal(2, spec.Phases.Count, "delay + outcome");
                Check.Equal("delay", spec.Phases[0].Id);
                Check.Equal(phase, spec.Phases[1].Id);
                Check.Close(duration, spec.Phases[1].Duration, 0f, phase);
            }
            Check.True(EffectCatalog.TryResolve(new EffectInstance { Id = "obdolbos", Outcome = 0 }, out var a) &&
                       EffectCatalog.TryResolve(new EffectInstance { Id = "obdolbos", Outcome = 0 }, out var b) &&
                       ReferenceEquals(a, b), "expanded spec is cached");
        });

        runner.Add("parity obdolbos 天神下凡: 只在存活时生效、+70 肌肉/表皮、经验 +600×3、免疫 +100 持续 300 秒、各窗口时长", () =>
        {
            var spec = Resolve(0);
            var gm = spec.FindPhase("godmode")!;
            var guard = gm.OnEnter.Single(a => a.Kind == ActionKind.IfAlive);
            Check.True(guard.Then.Count(a => a.Kind == ActionKind.AddLimbsField && a.Amount == 70f && a.Max == 100f) == 2, "muscle + skin");
            Check.True(guard.Then.Count(a => a.Kind == ActionKind.AddExp && a.Amount == 600f) == 3, "exp x3");
            var imm = guard.Then.Single(a => a.Kind == ActionKind.AddImmunityBonus);
            Check.Close(100f, imm.Amount, 0f);
            Check.Close(300f, imm.Min, 0f, "300 seconds");
            Check.True(guard.Then.Any(a => a.Kind == ActionKind.AddOpiate && a.Amount == 25f), "opiate +25");
            foreach (var (id, start, dur) in new[] { ("gm_bleed", 0f, 10f), ("gm_weight", 0f, 20f), ("gm_restore", 0f, 30f), ("gm_clear", 0f, 60f), ("gm_temp", 0f, 180f), ("gm_coma", 600f, 30f) })
            {
                var w = spec.FindWindow(id)!;
                Check.Close(start, w.Start, 0f, id);
                Check.Close(dur, w.Duration, 0f, id);
                Check.True(w.Ops.All(o => o.RequireAlive), $"{id} stops when dead");
            }
            Check.Close(0.2f, spec.FindWindow("gm_bleed")!.Ops.First().B, 0f, "bleeding down to 20%");
            Check.True(spec.FindWindow("gm_restore")!.Ops.Any(o => o.Kind == OpKind.FieldTick && o.Field == BodyField.BloodVolume && o.A == 4f), "blood +4/s");
            Check.True(spec.FindWindow("gm_restore")!.Ops.Any(o => o.Kind == OpKind.FieldRate && o.Field == BodyField.BrainHealth && System.Math.Abs(o.A - 50f / 30f) < 1e-5f), "brain +50 over 30s");
            Check.True(gm.Ops.Any(o => o.Kind == OpKind.Pacemaker && o.A == 72f), "pacemaker 72");
        });

        runner.Add("parity obdolbos 其他结果: 精神抹除疼痛 +70、生理恢复 110、脑损伤 -25、猝死、代谢紊乱、战斗兴奋叠加 +20%/+20%、放射 +33", () =>
        {
            var mw = Resolve(1).FindPhase("mindwipe")!;
            Check.True(mw.OnEnter.Any(a => a.Kind == ActionKind.DrinkLiquid && a.Key == "mindwipe" && a.Amount == 1f && a.Flag), "mindwipe liquid");
            Check.True(mw.OnEnter.Any(a => a.Kind == ActionKind.AddLimbsField && a.Limbs == LimbFilter.HeadOrVital && a.Amount == 70f), "hidden pain");

            var pr = Resolve(2).FindPhase("physrecovery")!;
            Check.True(pr.OnEnter.Count(a => a.Kind == ActionKind.SetField && a.Amount == 110f) == 2, "hunger/thirst = 110");

            Check.True(Resolve(3).FindPhase("braindamage")!.OnEnter.Any(a => a.Kind == ActionKind.AddField && a.Field == BodyField.BrainHealth && a.Amount == -25f && a.Min == 0f), "brain -25");
            Check.True(Resolve(4).FindPhase("instantdeath")!.OnEnter.Any(a => a.Kind == ActionKind.SetField && a.Field == BodyField.BrainHealth && a.Amount == 0f), "brain = 0");

            var mc = Resolve(5).FindPhase("metabolic")!;
            Check.True(mc.Ops.Count(o => o.Kind == OpKind.FieldTick && o.A == -1f && o.Min == 0f) == 2, "hunger/thirst -1/s");
            var drift = mc.Ops.Single(o => o.Kind == OpKind.TemperatureDrift);
            Check.Close(0.05f, drift.A, 1e-6f);
            Check.Close(3f, drift.B, 0f, "cap = injection temperature + 3");

            var cs = Resolve(6).FindPhase("combatstim")!.Ops.Single();
            Check.Equal(OpKind.StackingSpeedBoost, cs.Kind, "stackable, not overwriting");
            Check.Close(0.20f, cs.A, 1e-6f);
            Check.Close(0.20f, cs.B, 1e-6f);

            var ra = Resolve(7).FindPhase("radioactive")!;
            Check.True(ra.OnEnter.Any(a => a.Kind == ActionKind.AddField && a.Field == BodyField.RadiationSickness && a.Amount == 33f), "radiation +33");
            Check.True(ra.OnEnter.Any(a => a.Kind == ActionKind.AddSickness && a.Amount == 30f), "sickness +30");
            Check.True(ra.OnEnter.Any(a => a.Kind == ActionKind.AddExp && a.Stat == SkillStat.Intelligence && a.Amount == 600f), "INT +600");
        });
    }

    private static EffectSpec Resolve(int outcome)
    {
        Check.True(EffectCatalog.TryResolve(new EffectInstance { Id = "obdolbos", Key = "obdolbos#0", Outcome = outcome }, out var spec), "resolve");
        return spec;
    }
}
