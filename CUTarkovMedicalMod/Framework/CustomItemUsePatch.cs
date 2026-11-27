using System;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 我们的 CMS / 多功能钳在原版里 <c>usable = false</c>，导致
/// <see cref="Body.UseItem"/> 直接返回、径向菜单“使用”没有任何效果。
/// 这里在 usable 为 false 时补一次 useAction（只对我们的两件道具生效）。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.UseItem))]
internal static class CustomItemUsePatch
{
    private static bool Prefix(Body __instance, Item item)
    {
        try
        {
            if (item == null || item.Stats == null) return true;
            string id = item.id;
            if (string.IsNullOrEmpty(id)) return true;
            bool ours = id.Equals(CmsKitItemSystem.ItemKey, StringComparison.OrdinalIgnoreCase)
                        || id.Equals(MultiToolItemSystem.ItemKey, StringComparison.OrdinalIgnoreCase);
            if (!ours) return true;
            if (item.Stats.usable) return true;      // 原版会正常调用，不重复
            if (item.Stats.useAction == null) return true;

            Plugin.Log.LogInfo($"[CustomUse] 强制执行 useAction: {id}");
            item.Stats.useAction(__instance, item);
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[CustomUse] {ex.Message}");
            return true;
        }
    }
}
