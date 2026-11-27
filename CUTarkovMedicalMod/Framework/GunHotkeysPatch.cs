using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 解除 Milky 的「枪械精通」独占：所有角色都能用快捷键
/// 拉栓（E）、卸弹匣（G）、切换保险（V）。
/// 拉栓/卸弹匣沿用原版 marksman* 绑定（原版只对 charType == 1 生效）。
/// 「检查弹药」由武器模组提供（默认 C），本模组不再重复实现。
/// </summary>
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleInput))]
internal static class GunHotkeysPatch
{
    [HarmonyPostfix]
    public static void Postfix(PlayerCamera __instance)
    {
        try
        {
            if (__instance == null || PauseHandler.paused) return;
            if (MinigameBase.main != null && MinigameBase.main.currentMinigame != null) return;

            var body = __instance.body;
            if (body == null || !body.conscious) return;

            // Dune 不使用枪械快捷键（角色说明里已注明）
            if (body.charType == DuneDrugScaling.DuneCharType) return;
            int slot = body.handSlot;
            if (!body.HoldingItem(slot)) return;
            var item = body.GetItem(slot);
            if (item == null) return;
            if (!item.TryGetComponent<GunScript>(out var gun)) return;

            // 拉栓 / 卸弹匣：Milky 走原版逻辑，这里只补其它角色
            if (body.charType != 1)
            {
                if (Input.GetKeyDown(Bind("marksmanrack", KeyCode.E))) __instance.GunRack();
                if (Input.GetKeyDown(Bind("marksmanunload", KeyCode.G))) __instance.GunEjectMag();
            }

            // 切换保险：原版没有任何按键入口，所有角色共用这一个键
            if (Input.GetKeyDown(Bind("gunsafety", KeyCode.V)))
            {
                gun.ToggleSafety();
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log?.LogWarning($"[GunHotkeys] {ex.Message}");
        }
    }

    /// <summary>绑定缺失（设置系统早于补丁初始化）时退回默认键。</summary>
    private static KeyCode Bind(string action, KeyCode fallback)
    {
        var key = KeyBinds.GetBind(action);
        return key == KeyCode.None ? fallback : key;
    }
}

/// <summary>把「切换保险」注册进设置列表（设置 → 输入 里可改键）。</summary>
[HarmonyPatch(typeof(Settings), nameof(Settings.DefaultSettings))]
internal static class GunHotkeyBindsPatch
{
    [HarmonyPostfix]
    public static void Postfix(ref List<Setting> __result)
    {
        if (__result == null) return;
        if (__result.Exists(s => s != null && s.name == "gunsafety")) return;

        __result.Add(new SettingKeybind
        {
            name = "gunsafety",
            value = KeyCode.V,
            apply = delegate { },
            category = Setting.SettingCategory.Input,
        });
        Plugin.Log?.LogInfo("[GunHotkeys] 已注册按键绑定：gunsafety=V");
    }
}

/// <summary>给设置界面补上这个按键的中英文名称（原版 locale 里没有）。</summary>
[HarmonyPatch(typeof(Locale), nameof(Locale.GetOther))]
internal static class GunKeybindLocalePatch
{
    [HarmonyPrefix]
    public static bool Prefix(string str, ref string __result)
    {
        if (str == "gamesetgunsafety")
        {
            __result = I18n.Tr("gun.bind.safety");
            return false;
        }
        return true;
    }
}
