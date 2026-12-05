namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>右下角 buff 的显示方式（与 v0.4 StimBuffIndicator 一致）。</summary>
public enum BuffDisplay
{
    /// <summary>名称、倒计时、正负效果、一次性提示全部显示。</summary>
    Full,
    /// <summary>太阳耀斑 / 无芯片层：显示正确名称与倒计时，不显示效果描述。</summary>
    NameOnly,
    /// <summary>智力不足以识别该物品：显示「某种药剂」与倒计时，描述为通用文案。</summary>
    Unrecognized,
}

public static class BuffDisplayRules
{
    /// <summary>智力不足优先于层级修饰（v0.4：先判定识别，再判定太阳耀斑 / 无芯片）。</summary>
    public static BuffDisplay Choose(bool recognizable, bool effectsHidden) =>
        !recognizable ? BuffDisplay.Unrecognized : effectsHidden ? BuffDisplay.NameOnly : BuffDisplay.Full;
}
