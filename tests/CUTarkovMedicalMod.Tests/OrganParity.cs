using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Tests;

/// <summary>
/// R3 器官数值核对：OrganMath 的常量与公式逐项照搬 v0.5 OrganFunctionState（已改为只推进、不存数值）。
/// </summary>
internal static class OrganParity
{
    public static void Register(TestRunner runner)
    {
        runner.Add("organ math: 阈值与 v0.5 一致", () =>
        {
            Check.Close(60f, OrganMath.LiverDamageThreshold, 0f);
            Check.Close(80f, OrganMath.KidneyDamageThreshold, 0f);
            Check.Close(25f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(30f, OrganMath.KidneyFailureThreshold, 0f);
            Check.Close(200f, OrganMath.MaxLoad, 0f);
            Check.Equal(LoadStage.Clear, OrganMath.LoadStageOf(29.9f));
            Check.Equal(LoadStage.Mild, OrganMath.LoadStageOf(30f));
            Check.Equal(LoadStage.Moderate, OrganMath.LoadStageOf(55f));
            Check.Equal(LoadStage.Severe, OrganMath.LoadStageOf(70f));
            Check.Equal(LoadStage.Overdrawn, OrganMath.LoadStageOf(100f));
            Check.Equal(OrganStage.Failure, OrganMath.StageOf(true, 24.9f));
            Check.Equal(OrganStage.Damaged, OrganMath.StageOf(true, 59f));
            Check.Equal(OrganStage.Normal, OrganMath.StageOf(false, 80f));
        });

        runner.Add("organ math: 默认状态视为未知以外的「没有衰竭」，并且不需要每秒复制", () =>
        {
            var o = new OrganData();
            Check.True(OrganMath.IsDefault(o), "fresh data is default");
            Check.False(OrganMath.IsFailing(true, o.LiverIntegrity), "liver not failing");
            Check.False(OrganMath.IsFailing(false, o.KidneyIntegrity), "kidney not failing");
            o.LiverLoad = 1f;
            Check.False(OrganMath.IsDefault(o), "any load is replicated");
        });

        runner.Add("organ math: 重复用药在窗口内第 N 次起乘倍率，窗口到期清除", () =>
        {
            var o = new OrganData();
            OrganMath.Dose(o, "x", 10f, 5f, multiplier: 2f, window: 60f, minRepeats: 2);
            Check.Close(10f, o.LiverLoad, 1e-5f, "first dose not boosted");
            OrganMath.Dose(o, "x", 10f, 5f, multiplier: 2f, window: 60f, minRepeats: 2);
            Check.Close(30f, o.LiverLoad, 1e-5f, "second dose x2");
            Check.Close(15f, o.KidneyLoad, 1e-5f);
            OrganMath.TickRecent(o, 61f);
            Check.Equal(0, o.Recent.Count, "window expired");
            OrganMath.Dose(o, "x", 10f, 5f, multiplier: 2f, window: 60f, minRepeats: 2);
            Check.Close(40f, o.LiverLoad, 1e-5f, "after expiry counts as first again");
        });

        runner.Add("organ math: 剂量门槛未达到时不加成", () =>
        {
            var o = new OrganData();
            OrganMath.Dose(o, "y", 10f, 0f, multiplier: 3f, window: 60f, minDose: 60f, minRepeats: 2, doseMl: 20f);
            OrganMath.Dose(o, "y", 10f, 0f, multiplier: 3f, window: 60f, minDose: 60f, minRepeats: 2, doseMl: 20f);
            Check.Close(20f, o.LiverLoad, 1e-5f, "40ml < 60ml: no boost");
            OrganMath.Dose(o, "y", 10f, 0f, multiplier: 3f, window: 60f, minDose: 60f, minRepeats: 2, doseMl: 20f);
            Check.Close(50f, o.LiverLoad, 1e-5f, "60ml reached: x3");
        });

        runner.Add("organ math: 修复只在衰竭时生效，完整度回到 65、负担降到 30、支持至少 90 秒", () =>
        {
            var o = new OrganData { LiverIntegrity = 50f, LiverLoad = 120f };
            Check.False(OrganMath.Repair(o, true), "not failing: rejected");
            o.LiverIntegrity = 10f;
            Check.True(OrganMath.Repair(o, true), "failing: repaired");
            Check.Close(65f, o.LiverIntegrity, 0f);
            Check.Close(30f, o.LiverLoad, 0f);
            Check.Close(90f, o.LiverSupport, 0f);
            o.KidneyIntegrity = 29f;
            Check.True(OrganMath.Repair(o, false), "kidney failing");
            Check.Close(65f, o.KidneyIntegrity, 0f);
        });

        runner.Add("organ math: 支持剂 300 秒，另一器官负担 +1", () =>
        {
            var o = new OrganData();
            OrganMath.Support(o, true);
            Check.Close(300f, o.LiverSupport, 0f);
            Check.Close(1f, o.KidneyLoad, 0f);
        });

        runner.Add("organ math: 负担分档消耗完整度，清空后缓慢自愈，衰竭不自愈", () =>
        {
            float load = 120f, integrity = 90f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(119.5f, load, 1e-5f, "decay 0.5/s");
            Check.Close(88.5f, integrity, 1e-5f, "overdrawn drains 1.5/s");

            load = 10f; integrity = 50f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(50.02f, integrity, 1e-5f, "heals 0.02/s when clear");

            load = 0f; integrity = 20f;
            OrganMath.Step(ref load, ref integrity, true, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(20f, integrity, 1e-5f, "failure never self-heals");

            load = 50f; integrity = 90f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0.3f);
            Check.Close(50f, load, 1e-5f, "external stress pauses decay");
        });

        runner.Add("organ math: 外部压力与重症侵蚀的数值与 v0.5 一致", () =>
        {
            var o = new OrganData();
            var v = new BodyVitals { VenomTotal = 80f, SepticShock = 0f, BloodVolume = 60f, Thirst = 50f, Hunger = 50f, BloodOxygen = 100f };
            OrganMath.ExternalStress(o, v, 1f, out var ls, out var ks);
            Check.Close(0.6f, ls, 1e-5f, "venom 80 -> liver 0.6");
            Check.Close(0.4f + 0.2f, ks, 1e-5f, "venom 80 -> kidney 0.4, low blood +0.2");

            var o2 = new OrganData();
            OrganMath.SevereErosion(o2, new BodyVitals { BloodOxygen = 35f, Thirst = -1f, Hunger = -1f, BloodVolume = 100f }, 1f);
            Check.Close(100f - 0.5f - 1f, o2.LiverIntegrity, 1e-4f, "hypoxia 0.5 + starvation 1");
            Check.Close(100f - 0.5f - 0.5f, o2.KidneyIntegrity, 1e-4f, "hypoxia 0.5 + dehydration 0.5");
        });

        runner.Add("organ math: 肌肉损耗速率（含衰竭附加与 ×4 倍率）", () =>
        {
            var o = new OrganData { LiverIntegrity = 20f, KidneyIntegrity = 100f };
            // 肝衰竭：严重度 1 → (1×0.45)×0.35 + 0.5 = 0.6575，×4 = 2.63
            Check.Close(2.63f, OrganMath.MuscleLossRate(o), 1e-4f);
            Check.Close(0f, OrganMath.MuscleLossRate(new OrganData()), 0f, "healthy organs: no loss");
        });
    }
}
