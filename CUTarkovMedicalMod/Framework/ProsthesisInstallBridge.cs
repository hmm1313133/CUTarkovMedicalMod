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
        if (!TryFindTarget(limb, out var target)) return;

        // v0.5.1：统一 host-authoritative。旧版用 IsLocalHealer() 反射 Together 私有
        // 字段判断「谁在操刀」，Together 5.5.5 下客户端恒为 False，导致木质假肢
        // 不发请求、钢/PEO 小游戏根本不启动。现在菜单在调用端打开，结算统一由
        // MedicalSync 交给主机；非权威端绝不直接 AttachProsthetic。
        bool clientSide = !MedicalExecution.IsAuthority;

        if (id == WoodId)
        {
            if (clientSide)
                ProsthesisInstallSync.RequestInstall(limb, WoodId);
            else
                target.AttachProsthetic(Item.PegLimbInfo());
            UnityEngine.Object.Destroy(item.gameObject);
            return;
        }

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

    private static bool TryFindTarget(Limb limb, out Limb target)
    {
        target = null!;
        if (!limb.isAbdomen && !limb.isVital)
        {
            PlayerCamera.main.DoAlert(Locale.GetOther("alertprosthesisbody"));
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

        PlayerCamera.main.DoAlert(Locale.GetOther(limb.isVital ? "alertprosthesisarm" : "alertprosthesisleg"));
        return false;
    }

    /// <summary>联机是否运行：改用 CUCoreLib 官方 MultiplayerApi，不再反射 Together.Net 私有状态。</summary>
    internal static bool IsMultiplayerRunning() => MedicalExecution.IsRunning;

    /// <summary>是否服务器：与 MedicalExecution.IsAuthority 共用同一个权威源。</summary>
    internal static bool IsMultiplayerServer() => MultiplayerApi.IsServer;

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
