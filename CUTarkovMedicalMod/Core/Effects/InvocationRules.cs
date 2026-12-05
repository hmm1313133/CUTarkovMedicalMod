namespace CUTarkovMedicalMod.Core.Effects;

/// <summary>
/// 一次物品回调在本机属于哪种执行。Together 下同一次「A 对 B 用物品」会在
/// A 的客户端（预测）、主机（权威）、其他客户端（重放）各触发一次回调。
/// </summary>
public enum InvocationRole
{
    /// <summary>未联机。</summary>
    Solo,
    /// <summary>联机、本机不是主机、施救者是本机：只做本机反馈，不改数值。</summary>
    HealerPredict,
    /// <summary>本机是主机：唯一修改数值的地方。</summary>
    Authority,
    /// <summary>联机、本机不是主机、施救者不是本机：什么都不做。</summary>
    Replay,
}

public static class InvocationRules
{
    /// <param name="running">是否处于联机会话。</param>
    /// <param name="server">本机是否是主机（含专用服务器）。</param>
    /// <param name="replayScope">本次回调是否发生在 Together 的转发重放里。</param>
    public static InvocationRole Resolve(bool running, bool server, bool replayScope)
    {
        if (!running) return InvocationRole.Solo;
        if (server) return InvocationRole.Authority;
        return replayScope ? InvocationRole.Replay : InvocationRole.HealerPredict;
    }

    /// <summary>是否修改数值（推进效果、写原版字段、消耗物品）。</summary>
    public static bool AppliesSimulation(InvocationRole role) =>
        role is InvocationRole.Solo or InvocationRole.Authority;

    /// <summary>
    /// 施救者是否是本机，决定能否播放音效、打开界面。
    /// 主机上只有确认施救者是主机本人时才为 true；无法确认时按「不是本机」处理，
    /// 宁可漏一次音效，也不在主机屏幕上替别人开界面。
    /// </summary>
    /// <summary>
    /// 是否调用 MinigameBase.StartMinigame。默认与界面一致：只有施救者本机打开。
    /// 例外 needsHostCallback：Together 在 StartMinigame 拦截之前先把小游戏回调按物品记下来，
    /// 主机收到客户端的操作时调用的就是这份回调（BandageMinigame 的 OnUse）。这种小游戏主机也必须调用，
    /// 主机屏幕不会因此打开（Together 的 Prefix 在记下回调后返回 false）。旁观重放永远不调用。
    /// </summary>
    public static bool StartsMinigame(InvocationRole role, bool healerLocal, bool needsHostCallback)
    {
        if (role == InvocationRole.Replay) return false;
        if (needsHostCallback && role == InvocationRole.Authority) return true;
        return healerLocal;
    }

    public static bool HealerIsLocal(InvocationRole role, bool healerKnown, bool healerLocal) => role switch
    {
        InvocationRole.Solo => true,
        InvocationRole.HealerPredict => true,
        InvocationRole.Authority => healerKnown && healerLocal,
        _ => false,
    };
}
