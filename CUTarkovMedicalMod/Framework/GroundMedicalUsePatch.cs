using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 允许把地面上的自定义针剂拖到玩家身体/肢体上直接使用。
/// 原版 HandleReleaseDragging 只对 UI 执行径向使用，地面物品释放时只做丢弃/入容器，
/// 所以地面针剂必须先拿进背包。这里在释放时检测：
/// - 物品来自世界（父物体不是 Container）；
/// - 鼠标移动过，且释放点落在 Body/Limb 上；
/// 则直接调用 Body.UseItem，不再执行原版释放逻辑。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleReleaseDragging")]
internal static class GroundMedicalUsePatch
{
    private static bool Prefix(PlayerCamera __instance, List<RaycastResult> uiCasts)
    {
        try
        {
            var item = __instance?.dragItem;
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;

            // 伤口视图开着时，拖放交给伤口面板那条路径（WoundDropFallbackPatch），
            // 否则这里会把 dragItem 吃掉，导致拖到腹部没反应
            var view = WoundView.view;
            if (view != null && view.gameObject.activeInHierarchy) return true;

            // 来自背包/容器的物品仍走原版逻辑，避免影响正常拖拽。
            var parent = item.transform.parent;
            if (parent != null && parent.TryGetComponent<Container>(out _)) return true;

            if (Vector2.Distance(Input.mousePosition, __instance.clickPos) <= 10f) return true;

            var hit = Physics2D.OverlapPoint(
                Camera.main.ScreenToWorldPoint(Input.mousePosition),
                LayerMask.GetMask("Body", "Limb"));
            if (hit == null) return true;

            ConsoleSpawnPatch.ConfigureNetworkItem(item);
            __instance.body.UseItem(item);
            __instance.dragItem = null;
            if (__instance.dragImage != null) __instance.dragImage.enabled = false;
            return false;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>
/// 原版径向菜单使用前再次确保地面自定义针剂标记为 usable。
/// 地面实例的 Stats 可能来自原版 syringe，usable=false 时会被 TryPerformRadialAction 跳过。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "TryPerformRadialAction")]
internal static class GroundMedicalRadialPatch
{
    private static int _lastUsedId;
    private static float _lastUsedTime;

    private static bool Prefix(PlayerCamera __instance, RaycastResult hit)
    {
        try
        {
            var item = __instance?.dragItem;
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;

            // 伤口视图开着时，拖放交给伤口面板那条路径（WoundDropFallbackPatch），
            // 否则这里会把 dragItem 吃掉，导致拖到腹部没反应
            
            if (!hit.gameObject.CompareTag("RadialCenter")) return true;

            // 同一次释放会遍历多个 RaycastResult，只允许同一实例 1 秒内使用一次。
            int id = item.GetInstanceID();
            if (id == _lastUsedId && Time.unscaledTime - _lastUsedTime < 1f) return false;

            ConsoleSpawnPatch.ConfigureNetworkItem(item);
            if (item.Stats != null)
            {
                item.Stats.usable = true;
                item.Stats.usableOnLimb = true;
            }

            _lastUsedId = id;
            _lastUsedTime = Time.unscaledTime;
            __instance.body.UseItem(item);
            __instance.dragItem = null;
            if (__instance.dragImage != null) __instance.dragImage.enabled = false;
            return false;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>
/// 同一自定义医疗物品实例在极短时间内可能被径向、手持、同步等多条路径重复 UseItem。
/// 实例被使用后本应销毁；这里做最后一道去重，避免快速操作刷出多份效果/物品。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.UseItem))]
internal static class DuplicateMedicalUseGuardPatch
{
    private static int _lastItemId;
    private static float _lastTime;

    private static bool Prefix(Item item)
    {
        try
        {
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;
            if (item.GetInstanceID() == _lastItemId && Time.unscaledTime - _lastTime < 1f) return false;
            _lastItemId = item.GetInstanceID();
            _lastTime = Time.unscaledTime;
        }
        catch { }
        return true;
    }
}
