namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 汇总指定 Body 的负重加成值，供 Core/MedicalFormula 通过 CCLBody.MaxEncumberance 表达。
/// v0.6：所有负重加成（MULE、2A2-(b-TG)、Obdolbos 2）都已迁到新框架，由 Runtime.Simulation.EffectBonuses 汇总。
/// </summary>
public static class MuleEncumberancePatch
{
    public static float GetEncumberanceBonus(Body body) =>
        body == null ? 0f : Runtime.Simulation.EffectBonuses.CarryWeight(body);
}
