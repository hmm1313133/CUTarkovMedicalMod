using System.Linq;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// R4：液体药品、外用药、复合维生素、收纳盒的数值核对。期望值是 v0.5 已删除文件里的常量（以代码为准）：
/// Framework/{Ibuprofen,Libatine,GoldenStar,Vaseline,AI2,H2O2,Multivitamin,InjectorBox}ItemSystem.cs。
/// </summary>
internal static class R4Parity
{
    public static void Register(TestRunner runner)
    {
        runner.Add("parity ibuprofen: 免疫 +100 / 耐力恢复 +20% 420 秒、感染 60 秒到 10%、疼痛 30 秒到 30%、败血症 60 秒 −20、心情 −3、420/600 秒 10% 呕吐、620 秒结束、体温 60 秒降 2°C 可叠加", () =>
        {
            var s = Spec("ibuprofen");
            Check.True(s.Hidden, "v0.5 has no buff UI");
            Check.Close(620f, s.TotalDuration, 0f);
            var main = s.FindPhase("main")!;
            Check.Close(420f, main.Duration, 0f);
            Op(main.Ops, OpKind.ImmunityBonus, 100f);
            Op(main.Ops, OpKind.StaminaRecoveryBonus, 0.2f);
            var inf = s.FindWindow("infection")!;
            Check.Close(60f, inf.Duration, 0f);
            Check.Close(0.1f, inf.Ops.Single().B, 0f, "to 10% (log says 50%)");
            Check.True(inf.Ops.Single().SnapOnLeave, "set exactly to 10% at the end");
            Check.Equal(BodyField.LimbInfectionAmount, inf.Ops.Single().Field);
            var pain = s.FindWindow("pain")!;
            Check.Close(30f, pain.Duration, 0f);
            Check.Close(0.3f, pain.Ops.Single().B, 0f);
            Check.Equal(BodyField.LimbPain, pain.Ops.Single().Field);
            var sepsis = s.FindWindow("sepsis")!;
            Check.Close(60f, sepsis.Duration, 0f);
            Check.Close(-20f / 60f, sepsis.Ops.Single().A, 1e-6f);
            Check.Close(0f, sepsis.Ops.Single().Min, 0f);
            Check.Close(0.1f, s.FindPhase("tail")!.OnEnter.Single().Amount, 0f, "vomit at 420s");
            var v600 = s.FindWindow("vomit600")!;
            Check.Close(600f, 420f + v600.Start, 0f, "vomit at 600s");
            Check.Close(0.1f, v600.OnOpen.Single().Amount, 0f);
            var happy = s.OnApply.Single(a => a.Kind == ActionKind.AddField);
            Check.Close(-3f, happy.Amount, 0f);
            Check.Close(-100f, happy.Min, 0f);
            // 文案写「体温降低2°C」但 v0.5 从未实现，2026-12-06 补上（不属于 v0.5 parity，是描述对齐）。
            var cool = s.FindWindow("cooling")!;
            Check.Close(60f, cool.Duration, 0f, "60 秒内降到位");
            Check.Close(-2f / 60f, cool.Ops.Single().A, 1e-6f);
            Check.Close(-2f, cool.Ops.Single().B, 0f, "界限 = 当次服用时体温 −2°C");
            Check.True(s.OnApply.Any(a => a.Kind == ActionKind.RecordTemperatureBaseline),
                "基准每次服用都重记：再喝一口就在当前体温上再降 2°C（叠加）");
            Check.False(s.OnFirstApply.Any(a => a.Kind == ActionKind.RecordTemperatureBaseline),
                "基准不能只记首次，否则降温不叠加");
        });

        runner.Add("parity libatine: 免疫 +80 300 秒、感染 60 秒到 60%、心情 −3、300/420/600 秒 5% 呕吐、620 秒结束", () =>
        {
            var s = Spec("libatine");
            Check.True(s.Hidden, "no buff UI");
            Check.Close(620f, s.TotalDuration, 0f);
            var main = s.FindPhase("main")!;
            Check.Close(300f, main.Duration, 0f);
            Op(main.Ops, OpKind.ImmunityBonus, 80f);
            var inf = s.FindWindow("infection")!;
            Check.Close(60f, inf.Duration, 0f);
            Check.Close(0.6f, inf.Ops.Single().B, 0f);
            Check.Close(0.05f, s.FindPhase("tail")!.OnEnter.Single().Amount, 0f, "vomit at 300s");
            Check.Close(420f, 300f + s.FindWindow("vomit420")!.Start, 0f);
            Check.Close(600f, 300f + s.FindWindow("vomit600")!.Start, 0f);
            Check.Close(-3f, s.OnApply.Single().Amount, 0f);
        });

        runner.Add("parity goldenstar: 作用于被涂抹的肢体；消毒 30、表皮 −5、心情 −5；5 秒后 15 秒内疼痛每帧 Lerp(p, 0.1p, 0.15)、10 秒内意识 ≤ 65", () =>
        {
            var s = Spec("goldenstar");
            Check.True(s.Hidden && s.PerLimb, "hidden, per limb");
            Check.Close(5f, s.FindPhase("delay")!.Duration, 0f);
            var relief = s.FindPhase("relief")!;
            Check.Close(15f, relief.Duration, 0f);
            var lerp = relief.Ops.Single();
            Check.Equal(OpKind.LimbFieldFrameLerp, lerp.Kind);
            Check.Equal(LimbFilter.Target, lerp.Limbs);
            Check.Close(0.15f, lerp.A, 0f);
            Check.Close(0.1f, lerp.B, 0f);
            var cons = s.FindWindow("consciousness")!;
            Check.Close(10f, cons.Duration, 0f);
            Op(cons.Ops, OpKind.FieldCap, 65f);
            Check.Close(30f, s.OnApply.Single(a => a.Kind == ActionKind.LimbDisinfect).Amount, 0f);
            var skin = s.OnApply.Single(a => a.Kind == ActionKind.AddLimbsField);
            Check.Equal(LimbFilter.Target, skin.Limbs);
            Check.Close(-5f, skin.Amount, 0f);
            Check.Close(-5f, s.OnApply.Single(a => a.Kind == ActionKind.AddField).Amount, 0f);
        });

        runner.Add("parity multivitamin: 饱食 +2（上限 120）、免疫 +40 300 秒、耐久 −1/6、无音效", () =>
        {
            var s = Spec("multivitamin");
            Check.True(s.Hidden, "hidden");
            Check.Close(1f / 6f, s.ConditionCost, 1e-6f);
            Check.Equal("", s.UseSound);
            Check.Close(300f, s.TotalDuration, 0f);
            Op(s.Phases.Single().Ops, OpKind.ImmunityBonus, 40f);
            var hunger = s.OnApply.Single();
            Check.Close(2f, hunger.Amount, 0f);
            Check.Close(120f, hunger.Max, 0f);
        });

        runner.Add("parity liquids: 液体字段、每次毫升数、容量、音效与 v0.5 一致", () =>
        {
            void L(string item, string liquid, float value, bool injectable, bool healthUsable, LiquidUseMode mode, float ml, float cap, string sound)
            {
                var d = TopicalDefs.ByItem(item)!;
                Check.Equal(liquid, d.LiquidId, item);
                Check.Close(value, d.ValuePerLiter, 0f, item + " value");
                Check.Equal(injectable, d.Injectable, item + " injectable");
                Check.Close(0f, d.InjectionSickness, 0f, item + " injectionSickness");
                Check.Equal(healthUsable, d.HealthUsable, item + " healthUsable");
                Check.Equal(mode, d.Mode, item + " mode");
                Check.Close(ml, d.Ml, 0f, item + " ml");
                Check.Close(cap, d.Capacity, 0f, item + " capacity");
                Check.Equal(sound, d.Sound, item + " sound");
            }
            L("ibuprofen", "ibuprofen_liquid", 80f, false, false, LiquidUseMode.Drink, 2f, 10f, "bottle");
            L("libatine", "libatine_liquid", 70f, false, false, LiquidUseMode.Drink, 2f, 2f, "bottle");
            L("goldenstar", "goldenstar_liquid", 80f, false, true, LiquidUseMode.ApplyToLimb, 2f, 10f, "vg");
            L("vaseline", "vaseline_liquid", 100f, false, true, LiquidUseMode.ApplyToLimb, 2f, 10f, "vg");
            L("ai2", "ai2_liquid", 70f, true, false, LiquidUseMode.SyringeMinigame, 0f, 100f, "");
            var ai2 = TopicalDefs.ByItem("ai2")!.Color;
            Check.Close(0.95f, ai2.R, 0f); Check.Close(0.92f, ai2.G, 0f); Check.Close(0.85f, ai2.B, 0f);
            var ibu = TopicalDefs.ByItem("ibuprofen")!.Color;
            Check.Close(0.75f, ibu.R, 0f); Check.Close(0.78f, ibu.B, 0f);
            Check.Close(1f, TopicalDefs.ByItem("vaseline")!.Color.G, 0f);
        });

        runner.Add("parity ai2 / vaseline / h2o2: 命名钩子的常量", () =>
        {
            Check.Close(0.1f, Ai2Dose.PerMl, 0f);
            Check.Close(3.3f, Ai2Dose.RadiationReduce, 0f);
            Check.Close(0.2f, Ai2Dose.Opiate, 0f);
            Check.Close(2f, Ai2Dose.InternalBleedReduce, 0f);
            Check.Close(3f, Ai2Dose.Sickness, 0f);
            Check.Close(10f, Ai2Dose.ImmunityReduce, 0f);
            Check.Close(300f, Ai2Dose.ImmunityReduceSeconds, 0f);
            Check.Close(1f, Ai2Dose.FoodWaterCost, 0f);
            Check.Close(2f, VaselineDose.DirtReduce, 0f);
            Check.Close(10f, VaselineDose.SkinHeal, 0f);
            Check.Close(10f, VaselineDose.ClawHealOnArm, 0f);
            Check.Close(480f, H2O2Dose.DisinfectSeconds, 0f);
            Check.Close(90f, H2O2Dose.PainAtNoSkin, 0f);
            Check.Close(1f, H2O2Dose.PainAtFullSkin, 0f);
            Check.Close(0.2f, H2O2Dose.ConditionCost, 0f);
            Check.Close(0.001f, H2O2Dose.ConditionSnapBelow, 0f);
        });

        runner.Add("buff display: 智力不足优先于太阳耀斑 / 无芯片（v0.4 判定顺序）", () =>
        {
            Check.Equal(BuffDisplay.Full, BuffDisplayRules.Choose(recognizable: true, effectsHidden: false));
            Check.Equal(BuffDisplay.NameOnly, BuffDisplayRules.Choose(recognizable: true, effectsHidden: true));
            Check.Equal(BuffDisplay.Unrecognized, BuffDisplayRules.Choose(recognizable: false, effectsHidden: false));
            Check.Equal(BuffDisplay.Unrecognized, BuffDisplayRules.Choose(recognizable: false, effectsHidden: true));
        });

        runner.Add("parity injectorbox: 容量 1.05、单件 0.1、只收 21 种针剂（不含 AI-2）", () =>
        {
            Check.Close(1.05f, InjectorBoxDef.ContainerMaxWeight, 0f);
            Check.Close(0.1f, InjectorBoxDef.ContainerMaxWeightPerItem, 0f);
            Check.Equal(21, InjectorBoxDef.AllowedItems.Length);
            Check.False(InjectorBoxDef.AllowedItems.Contains("ai2"), "AI-2 is not a stim");
            var stims = EffectCatalog.All.Where(e => !e.Hidden).Select(e => e.ItemId).OrderBy(x => x);
            Check.True(stims.SequenceEqual(InjectorBoxDef.AllowedItems.OrderBy(x => x)), "allowed = all migrated stims");
        });
    }

    private static EffectSpec Spec(string id)
    {
        Check.True(EffectCatalog.TryGet(id, out var s), id + " in catalog");
        return s;
    }

    private static void Op(System.Collections.Generic.IEnumerable<OpSpec> ops, OpKind kind, float a)
    {
        var op = ops.SingleOrDefault(o => o.Kind == kind);
        Check.True(op != null, kind + " present");
        Check.Close(a, op!.A, 1e-6f, kind.ToString());
    }
}
