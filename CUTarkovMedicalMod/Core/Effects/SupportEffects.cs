namespace CUTarkovMedicalMod.Core.Effects;

// 非针剂的持续效果：布洛芬、利巴汀、金星药膏、复合维生素。数值逐项照搬 v0.5（以代码为准），
// 这些物品在 v0.5 都没有 buff 界面，因此都是 Hidden。

/// <summary>
/// 布洛芬（v0.5 IbuprofenEffectController，overdose 恒为 false，过量分支从未执行，不迁移）。
/// 喝一口：免疫 +100、耐力恢复 +20% 各 420 秒；心情 −3；
/// 60 秒内每个肢体感染降到 10%、30 秒内疼痛降到 30%（每帧按快照覆盖）、60 秒内败血症 −20；
/// 第 420 / 600 秒各 10% 概率呕吐；第 620 秒结束。
/// </summary>
public static class IbuprofenEffect
{
    public static EffectSpec Build()
    {
        var spec = new EffectSpec { Id = "ibuprofen", ItemId = "ibuprofen", Hidden = true, UseSound = "" };
        spec.Phases.Add(new PhaseSpec
        {
            Id = "main", Duration = 420f,
            Ops = { OpSpec.ImmunityBonus(100f), OpSpec.StaminaRecoveryBonus(0.2f) },
        });
        spec.Phases.Add(new PhaseSpec
        {
            Id = "tail", Duration = 200f,
            OnEnter = { ActionSpec.Chance(0.1f, ActionSpec.Vomit()) },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "infection", PhaseId = "main", Start = 0f, Duration = 60f,
            Ops = { OpSpec.LimbFieldScaleFromSnapshot(LimbFilter.All, BodyField.LimbInfectionAmount, 0.1f).SnapAtEnd() },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "pain", PhaseId = "main", Start = 0f, Duration = 30f,
            Ops = { OpSpec.LimbFieldScaleFromSnapshot(LimbFilter.All, BodyField.LimbPain, 0.3f).SnapAtEnd() },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "sepsis", PhaseId = "main", Start = 0f, Duration = 60f,
            Ops = { OpSpec.FieldRate(BodyField.SepticShock, -20f / 60f, min: 0f) },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "vomit600", PhaseId = "tail", Start = 180f, Duration = 20f,
            OnOpen = { ActionSpec.Chance(0.1f, ActionSpec.Vomit()) },
        });
        spec.OnApply.Add(ActionSpec.AddField(BodyField.Happiness, -3f, min: -100f));
        return spec;
    }
}

/// <summary>
/// 利巴汀（v0.5 LibatineEffectController）。喝一口：免疫 +80 持续 300 秒；心情 −3；
/// 60 秒内每个肢体感染降到 60%；第 300 / 420 / 600 秒各 5% 概率呕吐；第 620 秒结束。
/// </summary>
public static class LibatineEffect
{
    public static EffectSpec Build()
    {
        var spec = new EffectSpec { Id = "libatine", ItemId = "libatine", Hidden = true, UseSound = "" };
        spec.Phases.Add(new PhaseSpec
        {
            Id = "main", Duration = 300f,
            Ops = { OpSpec.ImmunityBonus(80f) },
        });
        spec.Phases.Add(new PhaseSpec
        {
            Id = "tail", Duration = 320f,
            OnEnter = { ActionSpec.Chance(0.05f, ActionSpec.Vomit()) },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "infection", PhaseId = "main", Start = 0f, Duration = 60f,
            Ops = { OpSpec.LimbFieldScaleFromSnapshot(LimbFilter.All, BodyField.LimbInfectionAmount, 0.6f).SnapAtEnd() },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "vomit420", PhaseId = "tail", Start = 120f, Duration = 20f,
            OnOpen = { ActionSpec.Chance(0.05f, ActionSpec.Vomit()) },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "vomit600", PhaseId = "tail", Start = 300f, Duration = 20f,
            OnOpen = { ActionSpec.Chance(0.05f, ActionSpec.Vomit()) },
        });
        spec.OnApply.Add(ActionSpec.AddField(BodyField.Happiness, -3f, min: -100f));
        return spec;
    }
}

/// <summary>
/// 金星药膏（v0.5 GoldenStarEffectController，挂在被涂抹的肢体上）。每次涂抹：该肢体消毒 30 秒、表皮 −5、心情 −5；
/// 5 秒后的 15 秒内该肢体疼痛每帧 Lerp(p, p × 0.1, 0.15)；5 秒后的 10 秒内意识不高于 65。再次涂抹从头开始。
/// </summary>
public static class GoldenStarEffect
{
    public static EffectSpec Build()
    {
        var spec = new EffectSpec { Id = "goldenstar", ItemId = "goldenstar", Hidden = true, PerLimb = true, UseSound = "" };
        spec.Phases.Add(new PhaseSpec { Id = "delay", Duration = 5f });
        spec.Phases.Add(new PhaseSpec
        {
            Id = "relief", Duration = 15f,
            Ops = { OpSpec.LimbFieldFrameLerp(LimbFilter.Target, BodyField.LimbPain, 0.15f, 0.1f) },
        });
        spec.Windows.Add(new WindowSpec
        {
            Id = "consciousness", PhaseId = "relief", Start = 0f, Duration = 10f,
            Ops = { OpSpec.FieldCap(BodyField.Consciousness, 65f) },
        });
        spec.OnApply.Add(ActionSpec.LimbDisinfect(LimbFilter.Target, 30f));
        spec.OnApply.Add(ActionSpec.AddLimbsField(LimbFilter.Target, BodyField.LimbSkinHealth, -5f, min: 0f));
        spec.OnApply.Add(ActionSpec.AddField(BodyField.Happiness, -5f, min: -100f));
        return spec;
    }
}

/// <summary>
/// 复合维生素（v0.5 MultivitaminItemSystem）。每次服用：饱食 +2（上限 120）、免疫 +40 持续 300 秒（同来源覆盖）、
/// 耐久 −1/6（6 次用完）。没有音效，没有 buff。
/// </summary>
public static class MultivitaminEffect
{
    public static EffectSpec Build()
    {
        var spec = new EffectSpec
        {
            Id = "multivitamin", ItemId = "multivitamin", Hidden = true, ConditionCost = 1f / 6f, UseSound = "",
        };
        spec.Phases.Add(new PhaseSpec
        {
            Id = "boost", Duration = 300f,
            Ops = { OpSpec.ImmunityBonus(40f) },
        });
        spec.OnApply.Add(ActionSpec.AddField(BodyField.Hunger, 2f, max: 120f));
        return spec;
    }
}
