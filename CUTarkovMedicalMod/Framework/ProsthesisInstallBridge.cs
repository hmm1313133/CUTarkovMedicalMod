using System;
using System.Reflection;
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
            Plugin.Log?.LogWarning($"[ProsthesisInstall] Apply failed: {ex.Message}");
        }
    }

    private static void Begin(Limb limb, Item item, string id)
    {
        if (!TryFindTarget(limb, out var target)) return;

        if (id == WoodId)
        {
            if (IsMultiplayerRunning() && !IsMultiplayerServer())
            {
                if (IsLocalHealer())
                {
                    ProsthesisInstallSync.RequestInstall(limb, WoodId);
                    UnityEngine.Object.Destroy(item.gameObject);
                }
                return;
            }

            target.AttachProsthetic(Item.PegLimbInfo());
            UnityEngine.Object.Destroy(item.gameObject);
            return;
        }

        // 多人：只有治疗者本地启动小游戏；服务器端收到 Together 的 ForceApply
        // 时直接返回，等治疗者小游戏完成后通过 ProsthesisInstallSync 提交安装。
        if (IsMultiplayerRunning())
        {
            if (!IsLocalHealer())
            {
                Plugin.Log?.LogInfo($"[ProsthesisInstall] MP server/proxy: wait for healer's minigame result ({id}).");
                return;
            }
            Plugin.Log?.LogInfo($"[ProsthesisInstall] MP local healer: start minigame for {id}.");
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

    internal static bool IsLocalHealer()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var patchType = asm.GetType("Together.PlayerCamera_ApplyWoundItem_MultiplayerPatch", false);
                if (patchType == null) continue;
                var field = patchType.GetField("last_wounditem_user",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (field?.GetValue(null) is Body healer && healer != null)
                    return healer == PlayerCamera.main?.body;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstall] local healer detection failed: {ex.Message}");
        }

        // 主机在没有记录时按本地治疗者处理
        return IsMultiplayerServer();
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

    internal static bool IsMultiplayerRunning()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var netType = asm.GetType("Together.Net", false);
                if (netType == null) continue;
                var prop = netType.GetProperty("IsRunning",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (prop != null && prop.GetValue(null) is bool running) return running;
                var field = netType.GetField("IsRunning",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (field != null && field.GetValue(null) is bool running2) return running2;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstall] MP detection failed: {ex.Message}");
        }
        return false;
    }

    internal static bool IsMultiplayerServer()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var netType = asm.GetType("Together.Net", false);
                if (netType == null) continue;
                var prop = netType.GetProperty("IsServer",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (prop != null && prop.GetValue(null) is bool server) return server;
                var field = netType.GetField("IsServer",
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                if (field != null && field.GetValue(null) is bool server2) return server2;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstall] MP server detection failed: {ex.Message}");
        }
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
