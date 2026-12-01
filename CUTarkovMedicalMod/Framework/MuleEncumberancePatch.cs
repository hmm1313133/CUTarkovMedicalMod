namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 汇总指定 Body 的负重加成值，供 Core/MedicalFormula 通过 CCLBody.MaxEncumberance 表达。
/// v0.6：新框架里的 CarryWeightBonus 操作由 Runtime.Simulation.EffectBonuses 汇总，
/// 这里只再加上尚未迁移的旧控制器（Obdolbos2）。原先位于 MuleItemSystem.cs，迁移 MULE 时移出。
/// </summary>
public static class MuleEncumberancePatch
{
    public static float GetEncumberanceBonus(Body body)
    {
        if (body == null) return 0f;
        var bonus = Runtime.Simulation.EffectBonuses.CarryWeight(body);
        var obd2 = body.GetComponent<Obdolbos2EffectController>();
        if (obd2 != null && obd2.IsCarryWeightActive)
            bonus += Obdolbos2EffectController.CarryWeightBonus;
        return bonus;
    }
}
