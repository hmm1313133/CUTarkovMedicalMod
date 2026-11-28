using System;
using CUTarkovMedicalMod.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 多人安装：治疗者在本地玩完小游戏后，向服务器发送安装请求；
/// 服务器校验目标肢体后执行 AttachProsthetic，由 Together 自动同步假肢种类。
/// v0.5：统一走 <see cref="MedicalSync"/> 单一 SyncEnvelope 通道。
/// </summary>
internal static class ProsthesisInstallSync
{
    private const string Kind = "prosthesis.install";

    internal static void Install()
    {
        MedicalSync.RegisterKind(Kind, serverHandler: OnInstallRequest);
    }

    internal static void RequestInstall(Limb parent, string itemId)
    {
        try
        {
            if (parent == null || parent.body == null) return;
            var pid = GetLocalPid() ?? "";
            int limbIndex = Array.IndexOf(parent.body.limbs, parent);
            if (limbIndex < 0) return;

            MedicalSync.Submit(Kind, new JObject
            {
                ["pid"] = pid,
                ["limbIndex"] = limbIndex,
                ["itemId"] = itemId,
            }, pid);
            Plugin.Log?.LogInfo($"[ProsthesisInstallSync] submitted install {itemId} at limb {limbIndex}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstallSync] RequestInstall failed: {ex.Message}");
        }
    }

    private static JObject OnInstallRequest(JObject payload)
    {
        try
        {
            if (!MedicalExecution.IsAuthority) return new JObject();

            var pid = payload.Value<string>("pid") ?? "";
            int limbIndex = payload.Value<int?>("limbIndex") ?? -1;
            var itemId = payload.Value<string>("itemId") ?? "";
            if (limbIndex < 0 || string.IsNullOrEmpty(itemId)) return new JObject();

            var body = string.IsNullOrEmpty(pid)
                ? null
                : EffectSyncNetwork.FindBodyByPid(pid!);
            if (body == null || body.limbs == null || limbIndex >= body.limbs.Length) return new JObject();

            var parent = body.limbs[limbIndex];
            Limb? target = null;
            if (parent != null)
                foreach (var connected in parent.connectedLimbs)
                {
                    if (connected != null && connected.dismembered) { target = connected; break; }
                }
            if (target == null) return new JObject();

            if (itemId == "peglimb")
                target.AttachProsthetic(Item.PegLimbInfo());
            else
                target.AttachProsthetic(ProsthesisInstallBridge.BuildInfo(itemId));

            Plugin.Log?.LogInfo($"[ProsthesisInstallSync] server installed {itemId} on '{pid}'.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstallSync] server install failed: {ex.Message}");
        }
        return new JObject();
    }

    private static string? GetLocalPid()
    {
        try
        {
            var body = PlayerCamera.main?.body;
            if (body == null) return null;
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict.TryGetValue(body, out var plr))
                return EffectBackup.InvokeGetPersistentId(plr);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstallSync] pid lookup failed: {ex.Message}");
        }
        return null;
    }
}
