using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 防止 ItemInfo.HasTag 在 actualTags 为 null 时崩溃。
///
/// 崩溃链：
///   某个 ItemInfo 的 actualTags 为 null（SetTags 未被调用或失败）
///   → HasTag() 调用 actualTags.Contains(tag) → ArgumentNullException
///   → 每帧从 HandleGunMenu / HandleBlockPlaceGhost / HandleVisuals 重复调用
///   → 帧率骤降 → 游戏崩溃
///
/// 此补丁在 HasTag 前检查 actualTags，为 null 时返回 false 并记录日志，
/// 便于定位是哪个 ItemInfo 缺少 SetTags 调用。
/// </summary>
[HarmonyPatch(typeof(ItemInfo), nameof(ItemInfo.HasTag))]
public static class HasTagNullSafetyPatch
{
    private static readonly FieldInfo? ActualTagsField =
        AccessTools.Field(typeof(ItemInfo), "actualTags");

    // 同一个 ItemInfo 只告警一次：外部模组（如 WeaponMod 的 keycard）注册时
    // 未调用 SetTags()，HasTag 每帧被调用多次，按帧节流仍会刷屏。
    private static readonly HashSet<string> Warned = new HashSet<string>();

    [HarmonyPrefix]
    public static bool Prefix(ItemInfo __instance, ref bool __result, string tag)
    {
        var actualTags = ActualTagsField?.GetValue(__instance) as string[];
        if (actualTags == null)
        {
            var key = string.IsNullOrEmpty(__instance.fullName) ? "(unnamed)" : __instance.fullName;
            if (Warned.Add(key))
            {
                Plugin.Log.LogWarning(
                    $"[HasTag] actualTags is null for ItemInfo '{key}' " +
                    $"(tags='{__instance.tags}', category='{__instance.category}'). Returning false. " +
                    $"This indicates SetTags() was not called on this ItemInfo.");
            }
            __result = false;
            return false; // 跳过原方法
        }
        return true; // 执行原方法
    }
}
