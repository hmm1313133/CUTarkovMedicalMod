using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Framework;

[HarmonyPatch]
internal static class MedicalDisconnectSnapshotPatch
{
    private static bool Prepare() => AccessTools.TypeByName("Together.ScavPlayer") != null;
    private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("Together.ScavPlayer"), "OnDestroy");

    private static void Prefix(object __instance)
    {
        if (!KrokMpHelper.IsMultiplayer || !MedicalAuthorityService.IsAuthority) return;
        var body = AccessTools.Field(__instance.GetType(), "body")?.GetValue(__instance) as Body;
        if (body == null) return;
        var pid = EffectBackup.InvokeGetPersistentId(__instance);
        if (string.IsNullOrEmpty(pid)) return;
        CUTarkovMedicalMod.Integration.AuthoritativeMedicalSaveProvider.Pending[pid!] = new JObject
        {
            ["schema"] = 2, ["effects"] = Eff.Ser(body), ["bonuses"] = MedicalBonusLedger.Capture(body)
        };
    }
}
