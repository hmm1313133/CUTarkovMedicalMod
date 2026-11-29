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
            // v0.5.1：pid 必须取自被安装肢体的 body（目标可能是队友），
            // 不能取本地玩家；服务端用 pid 反查 body 后再取 limbs[limbIndex]。
            // 旧写法 GetLocalPid() + parent.body.limbs 会把假肢装到治疗者身上。
            var pid = GetPidForBody(parent.body) ?? "";
            int limbIndex = Array.IndexOf(parent.body.limbs, parent);
            if (limbIndex < 0) return;

            MedicalSync.Submit(Kind, new JObject
            {
                ["pid"] = pid,
                ["limbIndex"] = limbIndex,
                ["itemId"] = itemId,
            }, pid);
            Plugin.Log?.LogInfo($"[ProsthesisInstallSync] submitted install {itemId} at limb {limbIndex} for '{pid}'.");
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

    /// <summary>按目标 body 反查玩家持久 id；与 OrganRepairSync / LimbProcedureSync 同范式。</summary>
    private static string? GetPidForBody(Body body)
    {
        try
        {
            var dict = EffectBackup.GetBodyToPlayerDict();
            if (dict.TryGetValue(body, out var player) && player != null)
                return EffectBackup.InvokeGetPersistentId(player);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[ProsthesisInstallSync] pid lookup failed: {ex.Message}");
        }
        return null;
    }
}
