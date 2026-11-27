using System;
using HarmonyLib;

namespace CUTarkovMedicalMod.Framework;

/// <summary>临时诊断：记录自定义针剂的食物式使用入口。</summary>
[HarmonyPatch(typeof(Body), nameof(Body.UseItemInHand))]
internal static class StimUseInHandProbe
{
    private static void Prefix(Body __instance)
    {
        try
        {
            int slot = __instance.handSlot;
            if (!__instance.HoldingItem(slot)) return;
            var item = __instance.GetItem(slot);
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;
            var s = item.Stats;
            Plugin.Log.LogInfo($"[StimUse] UseItemInHand id={item.id} stats={(s != null)} usable={s?.usable} lmb={s?.usableWithLMB} useActionNull={s?.useAction == null}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[StimUse] probe failed: {ex.Message}"); }
    }
}

[HarmonyPatch(typeof(Body), nameof(Body.UseItem))]
internal static class StimUseItemProbe
{
    private static void Prefix(Item item)
    {
        try
        {
            if (item == null || !ConsoleSpawnPatch.IsCustomMedicalItem(item.id)) return;
            var s = item.Stats;
            Plugin.Log.LogInfo($"[StimUse] UseItem id={item.id} stats={(s != null)} usable={s?.usable} lmb={s?.usableWithLMB} useActionNull={s?.useAction == null}");
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"[StimUse] probe failed: {ex.Message}"); }
    }
}
