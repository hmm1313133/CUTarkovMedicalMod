using System;
using System.Reflection;
using CUCoreLib.Networking;
using CUTarkovMedicalMod.Core;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 接管钢制假肢 / PEO 的安装：不再按 INT 概率判定，而是打开安装小游戏。
/// 木质假肢（peglimb）按原设计跳过小游戏，直接安装。
/// </summary>
internal static class ProsthesisInstallBridge
{
    private const string SteelId = "steelprosthesis";
    private const string PeoId = "peo";
    private const string WoodId = "peglimb";

    private static bool _applied;

    internal static void TryApplyOnce()
    {
        if (_applied) return;
        if (Item.GlobalItems == null) return;
        Apply();
    }

    internal static void Apply()
    {
        try
        {
            if (Item.GlobalItems == null) return;

            if (Item.GlobalItems.TryGetValue(SteelId, out var steel))
                steel.useLimbAction = (limb, item) => Begin(limb, item, SteelId);
            if (Item.GlobalItems.TryGetValue(PeoId, out var peo))
                peo.useLimbAction = (limb, item) => Begin(limb, item, PeoId);
            if (Item.GlobalItems.TryGetValue(WoodId, out var wood))
                wood.useLimbAction = (limb, item) => Begin(limb, item, WoodId);
            _applied = true;
            Plugin.Log?.LogInfo("[ProsthesisInstall] useLimbAction overrides applied (steel/peo minigame, peglimb direct).");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstall] Apply failed: {ex.Message}");
        }
    }

    private static void Begin(Limb limb, Item item, string id)
    {
        // v0.6：按回调角色分派。Together 下「A 给 B 装假肢」会在 A 的客户端（预测）和主机
        // （ForceApplyWoundItem，权威）各触发一次 useLimbAction：
        // - 木质假肢没有小游戏，由能改数值的一端（单机 / 主机）直接安装，客户端什么都不做；
        //   v0.5 客户端还会再发一次安装请求，主机会重复安装。
        // - 钢制 / PEO 的小游戏只在施救者本机打开，完成后由小游戏把结果交给主机；
        //   主机为客户端执行时不开界面、不弹提示。
        var role = Runtime.Invocation.MedicalInvocation.Resolve();
        bool healerLocal = Runtime.Invocation.MedicalInvocation.HealerIsLocalForLimbUse(role);
        bool simulate = Runtime.Invocation.MedicalInvocation.AppliesSimulation(role);
        Plugin.Log?.LogInfo($"[ProsthesisInstall] {id} role={role} healerLocal={healerLocal}");

        if (id == WoodId)
        {
            if (!simulate) return;
            if (!TryFindTarget(limb, healerLocal, out var woodTarget)) return;
            woodTarget.AttachProsthetic(Item.PegLimbInfo());
            UnityEngine.Object.Destroy(item.gameObject);
            return;
        }

        if (!healerLocal) return;
        if (!TryFindTarget(limb, alert: true, out var target)) return;
        if (MinigameBase.main == null) return;
        if (MinigameBase.main.currentMinigame != null) return;

        var info = BuildInfo(id);
        try
        {
            MinigameBase.main.StartMinigame(new ProsthesisInstallMinigame(limb, target, id, info), item);
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[ProsthesisInstall] StartMinigame failed: {ex}");
        }
    }

    private static bool TryFindTarget(Limb limb, bool alert, out Limb target)
    {
        target = null!;
        if (!limb.isAbdomen && !limb.isVital)
        {
            if (alert) PlayerCamera.main.DoAlert(Locale.GetOther("alertprosthesisbody"));
            return false;
        }

        foreach (var connected in limb.connectedLimbs)
        {
            if (connected.dismembered)
            {
                target = connected;
                return true;
            }
        }

        if (alert) PlayerCamera.main.DoAlert(Locale.GetOther(limb.isVital ? "alertprosthesisarm" : "alertprosthesisleg"));
        return false;
    }

    internal static Limb.ProstheticInfo BuildInfo(string id)
    {
        if (id == PeoId)
        {
            return new Limb.ProstheticInfo
            {
                hasProsthetic = true,
                itemId = "peo",
                forceChange = 0.25f,
                armorChange = 0.6f,
                destroyItem = "titaniumsheet",
                appearancePath = "Sprites/peooverlay",
                maxHoles = 20,
                r = 0.361f,
                g = 0.729f,
                b = 0.729f
            };
        }

        return new Limb.ProstheticInfo
        {
            hasProsthetic = true,
            itemId = "steelprosthesis",
            forceChange = 0f,
            armorChange = 0.2f,
            destroyItem = "scrapmetal",
            appearancePath = "Sprites/steelprosthesisoverlay",
            maxHoles = 15,
            r = 0.5f,
            g = 0.5f,
            b = 0.5f
        };
    }
}

[HarmonyPatch(typeof(Item), nameof(Item.SetupItems))]
internal static class ProsthesisInstallSetupPatch
{
    private static void Postfix() => ProsthesisInstallBridge.Apply();
}


[HarmonyPatch(typeof(MinigameBase), nameof(MinigameBase.EndMinigame))]
internal static class ProsthesisInstallAudioCleanupPatch
{
    private static void Postfix() => ProsthesisInstallMinigame.StopAudioStatic();
}
