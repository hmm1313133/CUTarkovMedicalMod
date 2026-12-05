using System;
using CUTarkovMedicalMod.Core;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 联机拾取不同步的定位诊断（v0.6 实机反馈：客机拾取物品后主机仍显示物品在原地）。
///
/// Together 的拾取同步链路（反编译 CasualtiesMP.dll 5.5.5 确认）：
/// <code>
/// Body.PickUpItem → Body_PickUpItem_MultiplayerPatch.Postfix
///   → 客户端 && 本地 body && !ItemSync.ItemCanBeIgnoredForNetwork(item) && 已持有
///     → MoveCommit.SubmitLive(item)
///       → TryDescribe: 客户端走 ItemSync.TryGetSyncInfo(item)，拿不到 si 或 si.syncId == 0 就**静默 return false**
///       → Submit → SERVER_ItemMove(228) → 服务端 Commit → Check(body, move)
/// </code>
/// 服务端 <c>Check</c> 的拒绝顺序：StillSyncing（查不到 id，会重试）→ Missing → Taken →
/// Unreachable（<c>CheckIfBodyReachThisItem</c>，默认 maxdist=20，不查遮挡）。
///
/// 因此「客机已拾取、主机仍显示在原地」只有三种可能，这里逐条打日志区分：
/// 1. 客机物品没有网络身份（<c>syncId == 0</c>）→ SubmitLive 静默不提交；
/// 2. 提交了但服务端 <c>Unreachable</c> / <c>Taken</c> 拒绝 → 主机权威副本不动；
/// 3. mod 的 <see cref="GroundMedicalUsePatch"/> / <see cref="WoundDropFallbackPatch"/>
///    Prefix 返回 false 跳过了原版 <c>HandleReleaseDragging</c>，本该发生的移动根本没触发。
///
/// 纯诊断，不改任何行为。定位到具体分支后即可移除。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.PickUpItem))]
internal static class PickupSyncDiagPatch
{
    private static void Postfix(Body __instance, Item item, int slot, bool force)
    {
        try
        {
            if (item == null || !MedicalExecution.IsRunning) return;
            // 只看本 mod 的物品，避免原版物品刷屏。
            if (!ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;

            var syncId = Runtime.Compat.TogetherCompat.ItemSyncIdOf(item);
            var parent = item.transform.parent;
            bool holding = __instance != null && __instance.HoldingItem(item);

            // syncId == 0 是最可疑的一档：Together 的 TryDescribe 会因此静默不提交，
            // 客机本地已进背包、主机完全不知情。
            Plugin.Log.LogInfo($"[PickupDiag] id={item.id} inst={item.GetInstanceID()} slot={slot} force={force} " +
                               $"holding={holding} syncId={syncId} " +
                               $"parent={(parent != null ? parent.name : "-")} " +
                               $"authority={MedicalExecution.IsAuthority} " +
                               $"{(syncId == 0 ? "<== NO NET ID: SubmitLive will silently skip" : string.Empty)} " +
                               $"state: {Runtime.Compat.TogetherCompat.DescribeMoveCommitState(item)}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[PickupDiag] failed: {ex.Message}");
        }
    }
}

/// <summary>
/// 记录 mod 的两个 <c>HandleReleaseDragging</c> Prefix 是否跳过了原版。
/// 跳过原版意味着 <c>body.DoPickupCheck</c> 与 <c>TryPerformUIActions</c> 都不执行，
/// 物品移动不会提交给主机 —— 这是拾取不同步的另一条可能路径。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleReleaseDragging")]
internal static class ReleaseDraggingSkipDiagPatch
{
    private static void Prefix(PlayerCamera __instance)
    {
        try
        {
            if (__instance == null || !MedicalExecution.IsRunning) return;
            var item = __instance.dragItem;
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;

            var parent = item.transform.parent;
            Plugin.Log.LogInfo($"[PickupDiag] release enter id={item.id} inst={item.GetInstanceID()} " +
                               $"parent={(parent != null ? parent.name : "-")} " +
                               $"syncId={Runtime.Compat.TogetherCompat.ItemSyncIdOf(item)}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[PickupDiag] release probe failed: {ex.Message}");
        }
    }
}

/// <summary>
/// 丢弃侧诊断：v0.6 第二轮实机日志显示，客机对同一把 multitool（syncId=81）做了 3 次
/// 「丢回世界 → 再拾起」，主机只落地了第 1 次（11:04:53），第 2、3 次（11:06:44 / 11:07:33）
/// 主机完全没有对应记录，且主机在 11:06:06 自己还能从世界拖起它 —— 说明主机的权威副本
/// 认为它一直在地上。
///
/// Together 的丢弃同步（<c>Body_DropItem_MultiplayerPatch</c>）只在
/// <c>__instance.IsBodyLocal()</c> 时调用 <c>MoveCommit.SubmitLive(item)</c>，而
/// <c>SubmitLive</c> 在 <c>Busy()</c> / <c>_fromNet &gt; 0</c> / <c>_depth &gt; 0</c> /
/// <c>TryDescribe</c> 失败 / <c>Guarded</c> / <c>Latched</c> 时都会**静默退出**。
/// 这里在丢弃前后各打一次状态，区分「网络身份丢了」与「提交被静默丢弃」。
///
/// 纯诊断，不改任何行为。
/// </summary>
[HarmonyPatch(typeof(Body), nameof(Body.DropItem), typeof(Item))]
internal static class DropItemSyncDiagPatch
{
    private static void Prefix(Body __instance, Item item)
    {
        try
        {
            if (item == null || !MedicalExecution.IsRunning) return;
            if (!ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;

            var parent = item.transform.parent;
            bool holding = __instance != null && __instance.HoldingItem(item);
            Plugin.Log.LogInfo($"[DropDiag] BEFORE id={item.id} inst={item.GetInstanceID()} " +
                               $"holding={holding} parent={(parent != null ? parent.name : "-")} " +
                               $"authority={MedicalExecution.IsAuthority} " +
                               $"state: {Runtime.Compat.TogetherCompat.DescribeMoveCommitState(item)}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[DropDiag] prefix failed: {ex.Message}");
        }
    }

    private static void Postfix(Body __instance, Item item)
    {
        try
        {
            if (item == null || !MedicalExecution.IsRunning) return;
            if (!ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;

            var parent = item.transform.parent;
            // 丢弃后 parent 应为 null（回到世界）。若仍在槽位下，说明原版 DropItem 没真正生效。
            Plugin.Log.LogInfo($"[DropDiag] AFTER  id={item.id} inst={item.GetInstanceID()} " +
                               $"parent={(parent != null ? parent.name : "-")} " +
                               $"pos={item.transform.position} " +
                               $"state: {Runtime.Compat.TogetherCompat.DescribeMoveCommitState(item)}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[DropDiag] postfix failed: {ex.Message}");
        }
    }
}
