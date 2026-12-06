using System.Reflection;
using HarmonyLib;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>
/// 原版 <c>Body.HandlePeriodicChecks</c> 里的两个定时器：<c>halfSecondCheckTime</c>（越过 0.5 秒后归零）与
/// <c>secondCheckTime</c>（越过 1 秒后归零）。immunity、bleedClottingSpeed 这类派生值只在归零那一帧重算。
///
/// HandlePeriodicChecks 每帧都会被调用，所以任何「每周期一次」的修正都必须先判断本帧是否发生了重算：
/// 无条件应用等于每帧重复一次（免疫力减幅曾因此在 0 与正确值之间来回跳动）。
///
/// 字段名解析失败（游戏改版）时一次性告警并让所有判断返回 false：宁可不生效，也不要每帧重复应用。
/// </summary>
internal static class PeriodicChecks
{
    private static readonly FieldInfo? HalfSecondField = AccessTools.Field(typeof(Body), "halfSecondCheckTime");
    private static readonly FieldInfo? SecondField = AccessTools.Field(typeof(Body), "secondCheckTime");
    private static bool _warned;

    /// <summary>halfSecondCheckTime 当前值（字段缺失时为 0）。</summary>
    internal static float HalfSecond(Body body) => Read(HalfSecondField, body);

    /// <summary>secondCheckTime 当前值（字段缺失时为 0）。</summary>
    internal static float Second(Body body) => Read(SecondField, body);

    /// <summary>本帧原版是否执行了每 0.5 秒的那次重算（计时器越过阈值后被归零）。</summary>
    internal static bool HalfSecondTicked(Body body, float before) => Ticked(HalfSecondField, body, before);

    /// <summary>本帧原版是否执行了每 1 秒的那次重算。</summary>
    internal static bool SecondTicked(Body body, float before) => Ticked(SecondField, body, before);

    private static float Read(FieldInfo? field, Body body)
        => field != null && body != null ? (float)(field.GetValue(body) ?? 0f) : 0f;

    private static bool Ticked(FieldInfo? field, Body body, float before)
    {
        if (field == null)
        {
            WarnOnce();
            return false;
        }
        return Read(field, body) < before;
    }

    private static void WarnOnce()
    {
        if (_warned) return;
        _warned = true;
        Plugin.Log.LogWarning("[PeriodicChecks] 原版定时器字段缺失（halfSecondCheckTime / secondCheckTime），" +
                              "每周期一次的修正将不再应用。");
    }
}
