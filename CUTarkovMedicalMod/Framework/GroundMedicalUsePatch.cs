using System;
using System.Collections.Generic;
using CUTarkovMedicalMod.Core;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 允许把地面上的自定义针剂拖到玩家身体/肢体上直接使用。
/// 原版 HandleReleaseDragging 只对 UI 执行径向使用，地面物品释放时只做丢弃/入容器，
/// 所以地面针剂必须先拿进背包。这里在释放时检测后直接调用 Body.UseItem。
/// v0.5：补全空值判断、把吞异常改成带目标名的日志（旧版 3 个 catch 全部静默）。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleReleaseDragging")]
internal static class GroundMedicalUsePatch
{
    private static bool Prefix(PlayerCamera __instance, List<RaycastResult> uiCasts)
    {
        try
        {
            if (__instance == null) return true;
            var item = __instance.dragItem;
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;

            // 可穿戴物品（注射器收纳盒）的 useAction 由 CUCoreLib 注入为 Body.WearWearable，
            // 走原版路径即可；这里若强行 usable=true / usableOnLimb=true 并自己调 UseItem，
            // 会在 WearWearable 里因为没有穿戴部位而抛 NullReferenceException（v0.6 实机）。
            if (item.Stats != null && item.Stats.wearable) return true;

            // 伤口视图开着时，拖放交给伤口面板那条路径（WoundDropFallbackPatch）。
            var view = WoundView.view;
            if (view != null && view.gameObject.activeInHierarchy) return true;

            // 来自背包/容器的物品仍走原版逻辑。
            var parent = item.transform.parent;
            if (parent != null && parent.TryGetComponent<Container>(out _)) return true;

            if (Vector2.Distance(Input.mousePosition, __instance.clickPos) <= 10f) return true;

            var camera = Camera.main;
            if (camera == null) return true;
            var hit = Physics2D.OverlapPoint(
                camera.ScreenToWorldPoint(Input.mousePosition),
                LayerMask.GetMask("Body", "Limb"));
            if (hit == null) return true;
            // 命中的可能是队友的 Body/Limb。旧实现固定对 __instance.body（本地玩家）
            // 调用 UseItem，跨体拖放时物品会被用在自己身上；这里改用命中对象所属 body。
            var targetBody = hit.GetComponentInParent<Body>();
            if (targetBody == null)
            {
                var targetLimb = hit.GetComponentInParent<Limb>();
                if (targetLimb != null) targetBody = targetLimb.body;
            }
            targetBody ??= __instance.body;

            // 诊断（排查联机拾取不同步）：这里即将跳过原版 HandleReleaseDragging，
            // 原版里的 body.DoPickupCheck / TryPerformUIActions / TryPerformWorldActions 都不会执行。
            // 若此后主机仍显示物品在原地，说明这次拦截吃掉了本该提交给主机的移动。
            Plugin.Log.LogInfo($"[GroundMedicalUse] INTERCEPT id={item.id} inst={item.GetInstanceID()} " +
                               $"parent={(parent != null ? parent.name : "-")} " +
                               $"syncId={Runtime.Compat.TogetherCompat.ItemSyncIdOf(item)} " +
                               $"target={(targetBody != null ? targetBody.name : "null")} " +
                               $"mp={MedicalExecution.IsRunning} authority={MedicalExecution.IsAuthority}");

            ConsoleSpawnPatch.ConfigureNetworkItem(item);
            targetBody?.UseItem(item);
            __instance.dragItem = null;
            if (__instance.dragImage != null) __instance.dragImage.enabled = false;
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GroundMedicalUse] HandleReleaseDragging failed: {ex.Message}");
            return true;
        }
    }
}

/// <summary>
/// 原版径向菜单使用前再次确保地面自定义针剂标记为 usable。
/// 注意 hit 是值类型参数，不能通过修改它回传（Harmony003）。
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
            if (__instance == null) return true;
            var item = __instance.dragItem;
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return true;

            // 可穿戴物品（注射器收纳盒）的 useAction 由 CUCoreLib 注入为 Body.WearWearable，
            // 走原版路径即可；这里若强行 usable=true / usableOnLimb=true 并自己调 UseItem，
            // 会在 WearWearable 里因为没有穿戴部位而抛 NullReferenceException（v0.6 实机）。
            if (item.Stats != null && item.Stats.wearable) return true;

            // Harmony003：此处只是**读取** hit.gameObject（RaycastResult 是值类型，
            // 补丁参数按值传递，任何写入都不会回传原方法）。BepInEx.Analyzers 对该
            // 可读可写属性的读取存在误报，因此局部抑制并保留显式说明。
#pragma warning disable Harmony003
            var hitObject = hit.gameObject;
#pragma warning restore Harmony003
            if (hitObject == null || !hitObject.CompareTag("RadialCenter")) return true;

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
            __instance.body?.UseItem(item);
            __instance.dragItem = null;
            if (__instance.dragImage != null) __instance.dragImage.enabled = false;
            return false;
        }
        catch (Exception ex)
        {
            // 实机日志 L5107 出现过 NullReferenceException，只打 Message 无法定位；
            // 与 StartMinigame 的 KeyNotFound 兜底一致，改为完整异常（含堆栈）。
            Plugin.Log.LogWarning($"[GroundMedicalUse] TryPerformRadialAction failed: {ex}");
            return true;
        }
    }
}

/// <summary>
/// 同一自定义医疗物品实例在极短时间内可能被径向、手持、同步等多条路径重复 UseItem。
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
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[GroundMedicalUse] duplicate guard failed: {ex.Message}");
        }
        return true;
    }
}
