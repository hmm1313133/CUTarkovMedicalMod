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

        runner.Add("organ math: 修复只在衰竭时生效，完整度回到本次上限、负担只减 80、支持至少 90 秒", () =>
        {
            var o = new OrganData { LiverIntegrity = 50f, LiverLoad = 120f };
            Check.Equal(RepairResult.NotFailing, OrganMath.Repair(o, true), "not failing: rejected");
            o.LiverIntegrity = 10f;
            Check.Equal(RepairResult.Ok, OrganMath.Repair(o, true), "failing: repaired");
            Check.Close(75f, o.LiverIntegrity, 0f, "第一次修复回到上限 75");
            Check.Close(40f, o.LiverLoad, 0f, "负担只减 80（120 → 40），不再锁到 30");
            Check.Close(90f, o.LiverSupport, 0f);
            Check.Close(600f, o.StaminaPenalty, 0f, "术后虚弱 10 分钟");
            o.KidneyIntegrity = 29f;
            Check.Equal(RepairResult.Ok, OrganMath.Repair(o, false), "kidney failing");
            Check.Close(75f, o.KidneyIntegrity, 0f);
            Check.Equal(1, o.LiverRepairs, "肝已修 1 次");
            Check.Equal(1, o.KidneyRepairs, "肾单独计数");
        });

        runner.Add("organ math: 上限疲劳 75 / 60 / 40，第 4 次起拒绝修复", () =>
        {
            var o = new OrganData();
            for (int i = 0; i < 3; i++)
            {
                o.LiverIntegrity = 10f;
                Check.Equal(RepairResult.Ok, OrganMath.Repair(o, true), $"第 {i + 1} 次修复允许");
                Check.Close(OrganMath.RepairIntegrityCaps[i], o.LiverIntegrity, 0f, "完好度回到本次上限");
            }
            Check.Equal(3, o.LiverRepairs, "已修 3 次");
            o.LiverIntegrity = 10f;
            Check.Equal(RepairResult.Exhausted, OrganMath.Repair(o, true), "第 4 次拒绝");
            Check.Equal(3, o.LiverRepairs, "拒绝时不计数");
            Check.Close(10f, o.LiverIntegrity, 0f, "拒绝时不改完好度");
            o.KidneyIntegrity = 10f;
            Check.Equal(RepairResult.Ok, OrganMath.Repair(o, false), "肾不受肝的次数影响");
            Check.Equal(1, o.KidneyRepairs, "肾单独计数");
            Check.Close(75f, OrganMath.IntegrityCap(o, false), 0f, "肾的上限独立计算");
            Check.Equal(RepairResult.NotFailing, OrganMath.CheckRepair(o, false), "肾修好后不再衰竭");
        });

        runner.Add("organ math: 修复后自愈不超过该器官的完好度上限", () =>
        {
            var o = new OrganData { LiverIntegrity = 10f };
            OrganMath.Repair(o, true);
            Check.Close(75f, OrganMath.IntegrityCap(o, true), 0f, "上限 75");
            float load = 0f, integrity = 74.9f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 10f, OrganMath.LiverFailureThreshold, 0f,
                OrganMath.IntegrityCap(o, true));
            Check.Close(75f, integrity, 1e-4f, "自愈停在 75");

            var fresh = new OrganData();
            Check.Close(100f, OrganMath.IntegrityCap(fresh, true), 0f, "没修过上限是 100");
            float l2 = 0f, i2 = 90f;
            OrganMath.Step(ref l2, ref i2, false, 1f, 10f, OrganMath.LiverFailureThreshold, 0f,
                OrganMath.IntegrityCap(fresh, true));
            Check.Close(90.2f, i2, 1e-4f, "未修复器官自愈照旧");
        });

        runner.Add("organ math: 术后虚弱降低耐力上限 20%，10 分钟后恢复", () =>
        {
            var o = new OrganData { LiverIntegrity = 10f };
            OrganMath.Repair(o, true);
            Check.Close(600f, o.StaminaPenalty, 0f, "术后虚弱 10 分钟");
            Check.False(OrganMath.IsDefault(o), "术后虚弱期间状态要继续复制");
            Check.Close(80f, OrganMath.StaminaCapWithPenalty(100f, 0f, 0.2f), 1e-4f, "无加成时上限 80");
            Check.Close(96f, OrganMath.StaminaCapWithPenalty(100f, 0.2f, 0.2f), 1e-4f, "有加成时按比例降");

            OrganMath.TickSecond(o, new BodyVitals(), 1f);
            Check.Close(599f, o.StaminaPenalty, 1e-4f, "每秒递减");
            o.StaminaPenalty = 1f;
            OrganMath.TickSecond(o, new BodyVitals(), 1f);
            Check.Close(0f, o.StaminaPenalty, 1e-4f, "到期归零");

            var fresh = new OrganData();
            Check.True(OrganMath.IsDefault(fresh), "默认状态");
            fresh.StaminaPenalty = 1f;
            Check.False(OrganMath.IsDefault(fresh), "有术后虚弱时不算默认（要继续复制）");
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
            // 消退与完整度挂钩：完整度 90、肝衰竭阈值 25 → 系数 (90-25)/75 = 0.8667，0.5 × 0.8667 = 0.4333/秒。
            float load = 120f, integrity = 90f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(120f - OrganMath.BaseClearancePerSecond * (90f - 25f) / 75f, load, 1e-4f, "decay 0.5/s × 完整度系数");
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

        runner.Add("organ math: 负担消退与完整度挂钩（完整度 100 原速，衰竭阈值降到 0）", () =>
        {
            Check.Close(1f, OrganMath.ClearanceFactor(100f, OrganMath.LiverFailureThreshold), 1e-5f, "完整度 100 = 原速");
            Check.Close(0f, OrganMath.ClearanceFactor(25f, OrganMath.LiverFailureThreshold), 1e-5f, "肝衰竭阈值 = 0");
            Check.Close(0f, OrganMath.ClearanceFactor(10f, OrganMath.LiverFailureThreshold), 1e-5f, "衰竭后不再消退");
            Check.Close(0.5f, OrganMath.ClearanceFactor(65f, OrganMath.KidneyFailureThreshold), 1e-5f, "肾 65 = (65-30)/70");

            float load = 100f, integrity = 20f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(100f, load, 1e-5f, "衰竭器官负担不再消退");

            load = 100f; integrity = 100f;
            OrganMath.Step(ref load, ref integrity, false, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(99.5f, load, 1e-5f, "完整器官仍是 0.5/秒");

            load = 100f; integrity = 100f;
            OrganMath.Step(ref load, ref integrity, true, 1f, 1f, OrganMath.LiverFailureThreshold, 0f);
            Check.Close(98.5f, load, 1e-5f, "支持剂仍是 ×3");
        });

        runner.Add("organ math: 外部压力与重症侵蚀的阈值（2026-12-06 实机反馈收紧）", () =>
        {
            // 阈值上既不承压也不侵蚀：毒素 0、血容量 60、口渴与饥饿 20、血氧 80。
            var none = new BodyVitals { VenomTotal = 0f, SepticShock = 0f, BloodVolume = 60f, Thirst = 20f, Hunger = 20f, BloodOxygen = 80f };
            var o0 = new OrganData();
            OrganMath.ExternalStress(o0, none, 1f, out var ls0, out var ks0);
            Check.Close(0f, ls0, 1e-5f, "阈值上肝脏不承压");
            Check.Close(0f, ks0, 1e-5f, "阈值上肾脏不承压");
            var e0 = new OrganData();
            OrganMath.SevereErosion(e0, none, 1f);
            Check.Close(100f, e0.LiverIntegrity, 1e-5f, "阈值上肝脏不被侵蚀");
            Check.Close(100f, e0.KidneyIntegrity, 1e-5f, "阈值上肾脏不被侵蚀");

            // 毒素从 0 起算、80 拉满；血容量低于 60 才给肾脏加压。
            var o = new OrganData();
            var v = new BodyVitals { VenomTotal = 80f, SepticShock = 0f, BloodVolume = 59f, Thirst = 50f, Hunger = 50f, BloodOxygen = 100f };
            OrganMath.ExternalStress(o, v, 1f, out var ls, out var ks);
            Check.Close(0.6f, ls, 1e-5f, "venom 80 -> liver 0.6");
            Check.Close(0.4f + 0.2f, ks, 1e-5f, "venom 80 -> kidney 0.4, low blood +0.2");

            // 口渴 / 饥饿降到阈值一半（10）时落在 0.02~0.5 的中点。
            var half = new OrganData();
            OrganMath.ExternalStress(half,
                new BodyVitals { BloodVolume = 100f, Thirst = 10f, Hunger = 10f, BloodOxygen = 100f }, 1f,
                out var lhs, out var khs);
            Check.Close(0.26f, lhs, 1e-5f, "hunger 10 -> liver 0.26");
            Check.Close(0.26f, khs, 1e-5f, "thirst 10 -> kidney 0.26");

            var o2 = new OrganData();
            OrganMath.SevereErosion(o2, new BodyVitals { BloodOxygen = 35f, Thirst = -1f, Hunger = -1f, BloodVolume = 100f }, 1f);
            Check.Close(100f - 0.5f - 1f, o2.LiverIntegrity, 1e-4f, "hypoxia 0.5 + starvation 1");
            Check.Close(100f - 0.5f - 0.5f, o2.KidneyIntegrity, 1e-4f, "hypoxia 0.5 + dehydration 0.5");
        });

        runner.Add("organ math: 影响因素分解与结算汇总一致（健康面板显示用同一份公式）", () =>
        {
            var v = new BodyVitals { VenomTotal = 80f, SepticShock = 60f, BloodVolume = 59f, Thirst = 10f, Hunger = -1f, BloodOxygen = 35f };
            float load = 0f, kidneyLoad = 0f, erosion = 0f, kidneyErosion = 0f;
            for (int i = 0; i < OrganMath.StressorCount; i++)
            {
                var s = OrganMath.StressorAt(v, i);
                load += s.LiverLoad; kidneyLoad += s.KidneyLoad;
                erosion += s.LiverErosion; kidneyErosion += s.KidneyErosion;
            }
            var o = new OrganData();
            OrganMath.ExternalStress(o, v, 1f, out var ls, out var ks);
            Check.Close(load, ls, 1e-5f, "肝负担速率 = 各因素之和");
            Check.Close(kidneyLoad, ks, 1e-5f, "肾负担速率 = 各因素之和");
            var e = new OrganData();
            OrganMath.SevereErosion(e, v, 1f);
            Check.Close(100f - erosion, e.LiverIntegrity, 1e-4f, "肝侵蚀 = 各因素之和");
            Check.Close(100f - kidneyErosion, e.KidneyIntegrity, 1e-4f, "肾侵蚀 = 各因素之和");

            // 单个因素：血氧 35 → 侵蚀拉满 0.5；阈值上不触发。
            var oxy = OrganMath.StressorAt(new BodyVitals { BloodOxygen = 35f }, 5);
            Check.Close(0.5f, oxy.LiverErosion, 1e-5f, "血氧 35 侵蚀拉满");
            Check.Close(OrganMath.HypoxiaThreshold, oxy.Threshold, 0f, "面板显示阈值 80");
            Check.True(oxy.Active, "正在影响");
            Check.False(OrganMath.StressorAt(new BodyVitals { BloodOxygen = 80f }, 5).Active, "阈值上不触发");
            Check.True(float.IsNaN(OrganMath.StressorAt(new BodyVitals { VenomTotal = 10f }, 0).Threshold),
                "毒素没有可显示的阈值（大于 0 即承压）");

            // 支持剂把外界压力降到 30%，面板也要按折算后的速率显示。
            var supported = new OrganData { LiverSupport = 100f };
            OrganMath.ExternalStress(supported, v, 1f, out var lsSupported, out _);
            Check.Close(ls * 0.3f, lsSupported, 1e-5f, "支持剂把压力降到 30%");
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
