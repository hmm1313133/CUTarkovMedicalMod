using System;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 在物品描述末尾写入器官负担明细（原版 + 本 mod 物品，含液体按毫升折算的规则）。
///
/// v0.5 在 Item.SetupItems 的 Postfix 与语言刷新后调用 <see cref="OrganBurdenRules.DescribeAll"/>；
/// v0.5.0 重构把那个 Postfix（EtgStimRegistryPatch）整类删除时漏掉了这次调用，物品就不再显示负担（v0.6 实机反馈）。
///
/// 时机：原版 SetupItems 在末尾按 Locale 重写所有描述，CUCoreLib 的 InjectItems Postfix 再写入自定义物品，
/// 所以这里用最低优先级，排在 CUCoreLib 之后；Describe 会先去掉上一次的负担段，重复调用不会叠加。
/// </summary>
[HarmonyPatch(typeof(Item), nameof(Item.SetupItems))]
internal static class OrganBurdenDescriptionPatch
{
    [HarmonyPriority(Priority.Last)]
    private static void Postfix()
    {
        try { OrganBurdenRules.DescribeAll(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[OrganBurden] DescribeAll failed: {ex.Message}"); }
    }
}

/// <summary>
/// 容器内液体的器官负担介绍：原版悬停描述（PlayerCamera.ItemHoverDescription）里，液体那一行只拼 Locale 的液体描述，
/// 不经过 ItemInfo.description，所以 DescribeAll 写进物品描述的负担段对容器里的液体无效
/// （实机反馈 2026-12-06：所有容器中的液体都看不到肝肾负担介绍）。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ItemHoverDescription))]
internal static class OrganLiquidBurdenTooltipPatch
{
    private static void Postfix(Item item, ref (string, string) __result)
    {
        try
        {
            if (item == null) return;
            string block = OrganBurdenRules.DescribeLiquids(item);
            if (block.Length == 0) return;

            // 追加到整段 tooltip 末尾：原版后面还有容量、液体列表、重量、Shift 展开提示，
            // 负担段必须落在这些信息下侧（实机反馈 2026-12-06：插在物品描述后面时看起来浮在上面）。
            __result.Item2 += block;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[OrganBurden] liquid tooltip failed: {ex.Message}");
        }
    }
}
