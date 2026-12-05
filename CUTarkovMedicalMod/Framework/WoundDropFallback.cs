using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// CMS / 多功能钳拖到伤口视图上松手时，按**鼠标坐标几何判定**落在哪块肢体图上。
/// 原版只看松开点命中的那个 <see cref="WoundViewLimb"/>，但腹部贴图常被别的肢体图压住，
/// 命中的是别人的判定区（日志确认：拖到腹部得到 abdomen=False），因此要反复拖。
/// 这里取“包含鼠标点的最小肢体图”作为目标肢体（只影响我们自己的两件道具）。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleReleaseDragging")]
internal static class WoundDropFallbackPatch
{
    private static bool Prefix(PlayerCamera __instance, List<RaycastResult> uiCasts)
    {
        try
        {
            // 入口日志：只记鼠标在屏幕右半边（伤口面板一侧）的松开，避免刷屏
            if (Input.mousePosition.x > Screen.width * 0.45f)
            {
                var di = __instance != null ? __instance.dragItem : null;
                string st;
                if (ReferenceEquals(di, null)) st = "null";
                else if (di == null) st = "DESTROYED";
                else st = $"id={di.id} inst={di.GetInstanceID()}";
                Plugin.Log.LogInfo($"[WoundDrop] release {st} frame={Time.frameCount} " +
                                   $"casts={(uiCasts != null ? uiCasts.Count : -1)} mouse={Input.mousePosition} " +
                                   $"view={(WoundView.view != null && WoundView.view.gameObject.activeInHierarchy)}");
            }

            // Unity 的 == 是重载运算符，不会让 C# 可空流分析收窄；用 is null 模式。
            if (__instance is null || __instance == null) return true;
            var item = __instance.dragItem;
            if (item == null || !IsOurItem(item)) return true;

            var view = WoundView.view;
            if (view == null || !view.gameObject.activeInHierarchy) return true;

            var mouse = (Vector2)Input.mousePosition;

            // 伤口视图显示的可能是**队友**的身体，而不是本地玩家。
            // 旧实现固定用 PlayerCamera.main.body（本地），导致联机跨体治疗时
            // 拿到的是自己的 limb，健康面板显示自己、手术包也用在自己身上。
            // 优先取 view.body（视图实际展示的 body）。
            var body = view.body ?? __instance.body ?? PlayerCamera.main?.body;
            if (body?.limbs == null || view.limbImages == null) return true;

            // 原版是否已经命中某个肢体图（用于日志对照）
            int vanillaIdx = -1;
            if (uiCasts != null)
            {
                foreach (var cast in uiCasts)
                {
                    if (cast.gameObject == null) continue;
                    var wv = cast.gameObject.GetComponent<WoundViewLimb>();
                    if (wv != null) vanillaIdx = wv.limb;
                }
            }

            // 几何判定：命中矩形内的优先取最小面积；否则就近吸附（判定框比可见身体小）
            int best = -1;
            float bestArea = float.MaxValue;
            float bestDist = float.MaxValue;
            bool bestInside = false;
            for (int i = 0; i < view.limbImages.Length && i < body.limbs.Length; i++)
            {
                var img = view.limbImages[i];
                if (img == null) continue;
                var irt = img.rectTransform;
                Vector2 local;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(irt, mouse, null, out local))
                    continue;
                var r = irt.rect;
                bool inside = r.Contains(local);
                float dx = Mathf.Max(0f, Mathf.Max(r.xMin - local.x, local.x - r.xMax));
                float dy = Mathf.Max(0f, Mathf.Max(r.yMin - local.y, local.y - r.yMax));
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (inside)
                {
                    float area = Mathf.Abs(r.width * r.height);
                    if (!bestInside || area < bestArea) { best = i; bestArea = area; bestInside = true; bestDist = 0f; }
                }
                else if (!bestInside && dist < bestDist)
                {
                    best = i; bestDist = dist;
                }
            }

            // 就近吸附的允许半径（局部单位）；超出认为不是想用在这个部位上
            const float SnapRadius = 90f;
            if (!bestInside && bestDist > SnapRadius) best = -1;

            int target = best >= 0 ? best : vanillaIdx;
            if (target < 0)
            {
                Plugin.Log.LogInfo($"[WoundDrop] 未匹配到肢体（最近 dist={bestDist:0}）");
                return true;   // 鼠标不在任何肢体图上：交回原版
            }

            var limb = body.limbs[target];
            if (limb == null) return true;

            Plugin.Log.LogInfo($"[WoundDrop] 目标={limb.fullName}(limb {target}, abdomen={limb.isAbdomen}) " +
                               $"几何={best} 距离={bestDist:0} inside={bestInside} 原版命中={vanillaIdx}");

            if (limb.dismembered) return true;
            if (!body.conscious) return true;
            if (!body.aboveMedicalCutoff && item.Stats != null && !item.Stats.ignoreDepression)
            {
                PlayerCamera.main?.DoAlert("alerttoounhappy");
                return true;
            }

            // 肢体判定完就交给原版 ApplyWoundItem，绝不自己调 useLimbAction：
            // Together 的 PlayerCamera_ApplyWoundItem_MultiplayerPatch 挂在 ApplyWoundItem 上，
            // 由它写 applying_on_limb / applying_item / last_wounditem_user 并向主机发
            // SERVER_PlayerCamera_ApplyWoundItem。绕过它时主机读不到施救者，手术菜单永远打不开
            // （v0.6 双端日志：23 次全部 role=Authority healerLocal=False）。
            __instance.selectedLimb = limb;
            try { __instance.ApplyWoundItem(item); }
            catch (Exception ex) { Plugin.Log.LogWarning($"[WoundDrop] ApplyWoundItem failed: {ex}"); }

            // 诊断（排查联机拾取不同步）：这里 return false 会跳过原版 HandleReleaseDragging，
            // 原版的 body.DoPickupCheck / TryPerformUIActions / TryPerformWorldActions 都不执行。
            Plugin.Log.LogInfo($"[PickupDiag] WoundDrop SKIPS vanilla release: id={item.id} " +
                               $"inst={item.GetInstanceID()} syncId={Runtime.Compat.TogetherCompat.ItemSyncIdOf(item)} " +
                               $"limb={limb.fullName}");

            // 复刻原版松开后的收尾：不返回原方法就必须自己清理，
            // 否则拖影(dragImage)会残留、背包不刷新，导致后面几次拖动点不起来
            __instance.dragItem = null;
            if (__instance.dragImage != null) __instance.dragImage.enabled = false;
            try { __instance.UpdateWearables(); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
            try { __instance.RepopulateContainer(); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
            try { PlayerCamera.PlayUISound("click"); } catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
            return false;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[WoundDrop] {ex.Message}");
            return true;
        }
    }

    private static bool IsOurItem(Item item)
    {
        string id = item.id;
        if (string.IsNullOrEmpty(id)) return false;
        return id.Equals("cms", StringComparison.OrdinalIgnoreCase)
            || id.Equals("multitool", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>打开伤口视图时打一次肢体布局日志，方便核对腹部图的位置与大小。</summary>
[HarmonyPatch(typeof(WoundView), nameof(WoundView.Update))]
internal static class WoundViewLayoutDiagPatch
{
    private static WoundView? _logged;

    [HarmonyPostfix]
    public static void Postfix(WoundView __instance)
    {
        if (__instance == null || __instance == _logged) return;
        _logged = __instance;
        try
        {
            // 诊断日志必须描述视图实际展示的身体（可能是队友），不要读本地玩家。
            var body = __instance.body ?? PlayerCamera.main?.body;
            if (body?.limbs == null) return;
            Plugin.Log.LogInfo($"[WoundView] limbs={body.limbs.Length} images={( __instance.limbImages != null ? __instance.limbImages.Length : -1)}");
            for (int i = 0; i < body.limbs.Length; i++)
            {
                var limb = body.limbs[i];
                string imgInfo = "no-image";
                if (__instance.limbImages != null && i < __instance.limbImages.Length &&
                    __instance.limbImages[i] != null)
                {
                    var irt = __instance.limbImages[i].rectTransform;
                    bool hasHitter = __instance.limbImages[i].GetComponent<WoundViewLimb>() != null;
                    if (!hasHitter)
                    {
                        foreach (var wv in __instance.limbImages[i].GetComponentsInChildren<WoundViewLimb>(true))
                        {
                            if (wv != null) { hasHitter = true; break; }
                        }
                    }
                    imgInfo = $"rect={irt.rect.width:0}x{irt.rect.height:0} screen={irt.position} hitter={hasHitter}";
                }
                Plugin.Log.LogInfo($"[WoundView] limb{i} {limb?.fullName} abdomen={limb?.isAbdomen} {imgInfo}");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[WoundView] diag {ex.Message}");
        }
    }
}


/// <summary>诊断：记录每次开始拖动时的物品，用来区分"拖动没起来"和"拖动被清掉"。</summary>
[HarmonyPatch(typeof(PlayerCamera), "HandleStartDragging")]
internal static class DragStartDiagPatch
{
    [HarmonyPostfix]
    public static void Postfix(PlayerCamera __instance)
    {
        try
        {
            var it = __instance != null ? __instance.dragItem : null;
            if (it == null) { Plugin.Log.LogInfo($"[DragStart] none frame={Time.frameCount} mouse={Input.mousePosition}"); return; }
            string parent = it.transform.parent != null ? it.transform.parent.name : "-";
            Plugin.Log.LogInfo($"[DragStart] id={it.id} inst={it.GetInstanceID()} parent={parent} frame={Time.frameCount} mouse={Input.mousePosition}");
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning($"[Medical] ignored: {ex.Message}"); }
    }
}
