using System;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Framework;
using CUTarkovMedicalMod.Runtime.Invocation;

namespace CUTarkovMedicalMod.Runtime.Interaction;

/// <summary>
/// 手术工具（CMS、多功能工具）的统一入口：手术菜单是需要玩家交互的界面，只能在施救者本机打开。
///
/// Together 下一次「A 对 B 的伤口用 CMS」会触发两次 useLimbAction：A 的客户端（施救者预测）和主机
/// （ForceApplyWoundItem，权威）。v0.5 只判断「是不是主机」，主机会试图在自己屏幕上为客户端打开菜单，
/// 被 Together 拦截后留下 currentMinigame=none 的日志（主机日志 L5402 / L5794 / L5863 / L5905）。
/// 这里按回调角色决定：只有施救者本机打开菜单，主机为客户端执行时什么都不做。
/// 菜单里的结算（手术、器官修复、假肢）仍由各自的 MedicalSync 请求交给主机。
/// </summary>
internal static class SurgeryFlow
{
    public static void OpenMenu(Limb limb, Item item, bool isCms, string logTag, string dismemberedAlertKey) =>
        OpenMenu(limb, item, isCms, logTag, dismemberedAlertKey, bodyUse: false);

    private static void OpenMenu(Limb limb, Item item, bool isCms, string logTag, string dismemberedAlertKey, bool bodyUse)
    {
        try
        {
            if (limb == null || item == null) return;

            var role = MedicalInvocation.Resolve();
            // 肢体用读 Together 记录的施救者；径向菜单「使用」走 UseItem，按是否处于客户端请求内判断。
            bool healerLocal = bodyUse
                ? MedicalInvocation.HealerIsLocalForBodyUse(role)
                : MedicalInvocation.HealerIsLocalForLimbUse(role);
            Plugin.Log.LogInfo($"[{logTag}] LimbAction abdomen={limb.isAbdomen} dismembered={limb.dismembered} " +
                               $"role={role} healerLocal={healerLocal}");

            // 主机为客户端执行、旁观重放：菜单已在施救者本机打开，这里不再开界面。
            if (!healerLocal) return;

            if (limb.dismembered)
            {
                PlayerCamera.main?.DoAlert(I18n.Tr(dismemberedAlertKey), true);
                return;
            }
            if (MinigameBase.main == null)
            {
                Plugin.Log.LogWarning($"[{logTag}] MinigameBase.main is null; cannot open surgery menu.");
                return;
            }

            MinigameBase.main.StartMinigame(new SurgeryMenuMinigame(limb, item, isCms), item);
            var now = MinigameBase.main.currentMinigame;
            Plugin.Log.LogInfo($"[{logTag}] StartMinigame -> currentMinigame={(now != null ? now.GetType().Name : "none")}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[{logTag}] Failed to open surgery menu: {ex}");
        }
    }

    /// <summary>径向菜单「使用」：对当前选中的肢体（没有就腹部）开手术菜单。</summary>
    public static void OpenMenuFromBodyUse(Body body, Item item, bool isCms, string logTag, string dismemberedAlertKey)
    {
        try
        {
            if (body == null) return;
            var limb = PlayerCamera.main != null ? PlayerCamera.main.selectedLimb : null;
            if (limb == null || limb.body != body || limb.dismembered)
            {
                limb = null;
                if (body.limbs != null)
                    foreach (var l in body.limbs)
                        if (l != null && l.isAbdomen) { limb = l; break; }
            }
            if (limb == null) return;
            Plugin.Log.LogInfo($"[{logTag}] useAction -> {limb.fullName} abdomen={limb.isAbdomen}");
            OpenMenu(limb, item, isCms, logTag, dismemberedAlertKey, bodyUse: true);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[{logTag}] useAction failed: {ex.Message}");
        }
    }
}
