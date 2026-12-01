using System;
using CUTarkovMedicalMod.Core;
using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Invocation;
using CUTarkovMedicalMod.Runtime.Presentation;
using CUTarkovMedicalMod.Runtime.Simulation;
using UnityEngine;

namespace CUTarkovMedicalMod.Runtime.Interaction;

/// <summary>
/// 急救包与夹板的使用流程。数值都在 <see cref="FieldWrites"/>，这里只决定「在哪台机器做什么」。
/// </summary>
internal static class KitFlows
{
    private static Sprite? _bandageWrap;

    /// <summary>
    /// 绷带急救包。施救者本机打开小游戏；主机为客户端执行时也调用 StartMinigame（InvocationRules.StartsMinigame 的例外）：
    /// Together 的 StartMinigame Prefix 在拦截之前先把 OnUse 回调按物品同步 id 记下来，
    /// 主机收到客户端的 DoBandageAction 时调用的就是这份回调（BandageMinigame_DoBandageAction_MultiplayerPatch）。
    /// 主机不调用的话，客户端对队友包扎会被服务器拒绝。主机自己的屏幕不会因此打开小游戏（Together 拦截）。
    /// </summary>
    public static void Bandage(Limb limb, Item item, BandageKitDef kit)
    {
        try
        {
            if (limb == null || item == null) return;
            var role = MedicalInvocation.Resolve();
            if (!InvocationRules.StartsMinigame(role, MedicalInvocation.HealerIsLocalForLimbUse(role), needsHostCallback: true)) return;

            var body = limb.body;
            bool thermal = kit.HasThermalMode && limb.isVital && !limb.isHead &&
                           body != null && FieldWrites.TemperatureOf(body) < kit.ColdBelow;
            var rgba = thermal ? kit.ThermalColor : kit.Color;
            var color = new Color(rgba.R, rgba.G, rgba.B, rgba.A);
            if (thermal)
                Plugin.Log.LogInfo($"[{kit.ItemId}] thermal mode: chest, temperature {FieldWrites.TemperatureOf(body!):F1} < {kit.ColdBelow}.");

            MinigameBase.main.StartMinigame(
                new BandageMinigame(normalAngle => FieldWrites.BandageStep(limb, item, kit, normalAngle, thermal), color, limb),
                item);

            _bandageWrap ??= Resources.Load<Sprite>("Special/bandageWrap");
            limb.CreateTemporarySprite(_bandageWrap, 0f, color, scaleLimb: true);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[{kit.ItemId}] limb action failed: {ex}");
        }
    }

    /// <summary>
    /// 夹板。头部 / 躯干 / 已有夹板的肢体不能用（v0.5）。夹板组件与耐久只在修改数值的一端处理，
    /// 客户端通过 HealthSync 的 has_splint 看到夹板；施救者本机播放音效。
    /// </summary>
    public static void Splint(Limb limb, Item item, SplintDef def)
    {
        try
        {
            if (limb == null || item == null) return;
            if (limb.isHead || limb.isVital || limb.GetComponent<SplintLimb>() != null) return;
            var role = MedicalInvocation.Resolve();
            if (role == InvocationRole.Replay) return;
            bool simulate = MedicalInvocation.AppliesSimulation(role);

            if (MedicalInvocation.HealerIsLocalForLimbUse(role) && limb.body != null)
                UseSounds.PlayVanilla("splint", limb.body.transform.position);

            if (simulate) FieldWrites.AttachSplint(limb, def);

            var sprite = MedicalAssets.GetSprite(def.LimbSprite, def.LimbSpritePpu);
            if (sprite != null)
            {
                // 施救者预测端在本机没有夹板组件，主机的 has_splint 约 1 秒后才到；给 3 秒宽限，免得贴图立刻消失。
                float createdAt = Time.time;
                WoundView.LimbCondition remove = simulate
                    ? x => !x.GetComponent<SplintLimb>()
                    : x => Time.time - createdAt > 3f && !x.GetComponent<SplintLimb>();
                limb.CreateTemporarySprite(sprite, -90f, null, scaleLimb: false, 1000f, remove);
            }

            if (!simulate) return;
            FieldWrites.ConsumeCondition(item, def.ConditionCost);
            if (item.condition <= 0f) UnityEngine.Object.Destroy(item.gameObject);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"[{def.ItemId}] splint failed: {ex}");
        }
    }
}
