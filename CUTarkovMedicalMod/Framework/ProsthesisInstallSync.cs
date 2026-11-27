using System;
using CUCoreLib.Networking;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人安装：治疗者在本地玩完小游戏后，向服务器发送安装请求；
/// 服务器校验目标肢体后执行 AttachProsthetic，由 Together 自动同步假肢种类。
/// </summary>
internal static class ProsthesisInstallSync
{
    private const string Channel = "cutarkov.prosthesis.install";
    private static bool _installed;

    internal static void Install()
    {
        if (_installed) return;
        try
        {
            MultiplayerApi.RegisterServerHandler(Channel, OnInstallRequest);
            _installed = true;
            Plugin.Log?.LogInfo("[ProsthesisInstallSync] server handler registered.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstallSync] Install failed: {ex.Message}");
        }
    }

    internal static void RequestInstall(Limb parent, string itemId)
    {
        try
        {
            if (parent?.body == null) return;
            var pid = GetLocalPid();
            if (string.IsNullOrEmpty(pid))
            {
                Plugin.Log?.LogWarning("[ProsthesisInstallSync] no local persistent id; cannot request install.");
                return;
            }

            int limbIndex = Array.IndexOf(parent.body.limbs, parent);
            if (limbIndex < 0) return;

            var payload = new JObject
            {
                ["pid"] = pid,
                ["limbIndex"] = limbIndex,
                ["itemId"] = itemId
            };
            MultiplayerApi.SendToServer(Channel, payload);
            Plugin.Log?.LogInfo($"[ProsthesisInstallSync] requested install {itemId} at limb {limbIndex} for {pid}.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstallSync] RequestInstall failed: {ex.Message}");
        }
    }

    private static JToken? OnInstallRequest(JToken payload)
    {
        try
        {
            string pid = payload["pid"]?.Value<string>() ?? "";
            int limbIndex = payload["limbIndex"]?.Value<int>() ?? -1;
            string itemId = payload["itemId"]?.Value<string>() ?? "";
            if (string.IsNullOrEmpty(pid) || limbIndex < 0 || string.IsNullOrEmpty(itemId)) return null;

            var body = FindBodyByPid(pid);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return null;

            var parent = body.limbs[limbIndex];
            Limb? target = null;
            foreach (var connected in parent.connectedLimbs)
            {
                if (connected.dismembered) { target = connected; break; }
            }
            if (target == null) return null;

            if (itemId == "peglimb")
                target.AttachProsthetic(Item.PegLimbInfo());
            else
                target.AttachProsthetic(ProsthesisInstallBridge.BuildInfo(itemId));

            Plugin.Log?.LogInfo($"[ProsthesisInstallSync] server installed {itemId} on {pid} limb {limbIndex}.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ProsthesisInstallSync] OnInstallRequest failed: {ex.Message}");
        }
        return null;
    }

    private static Body? FindBodyByPid(string pid)
    {
        var dict = EffectBackup.GetBodyToPlayerDict();
        if (dict == null) return null;
        foreach (var entry in dict)
        {
            var p = EffectBackup.InvokeGetPersistentId(entry.Value);
            if (p == pid) return entry.Key;
        }
        return null;
    }

    private static string? GetLocalPid()
    {
        try
        {
            var body = PlayerCamera.main?.body;
            if (body == null) return null;
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict == null) return null;
            if (dict.TryGetValue(body, out var plr))
                return EffectBackup.InvokeGetPersistentId(plr);
        }
        catch { }
        return null;
    }
}
