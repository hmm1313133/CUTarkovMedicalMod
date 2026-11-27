using System.Collections.Generic;
using CUCoreLib.Saving;
using CUTarkovMedicalMod.Framework;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Integration;

public sealed class AuthoritativeMedicalSaveProvider : ICustomSaveProvider
{
    internal static readonly Dictionary<string, JObject> Pending = new();
    public int GetVersion() => 2;

    public JToken Capture()
    {
        if (!MedicalAuthorityService.IsAuthority || !KrokMpHelper.IsMultiplayer) return null!;
        var result = new JObject();
        foreach (var pending in Pending) result[pending.Key] = pending.Value;
        var players = EffectBackup.GetBodyToPlayerDict();
        if (players != null)
            foreach (var entry in players)
            {
                if (entry.Key == null) continue;
                string? pid = EffectBackup.InvokeGetPersistentId(entry.Value);
                if (!string.IsNullOrEmpty(pid)) result[pid!] = new JObject
                {
                    ["schema"] = 2, ["effects"] = Eff.Ser(entry.Key),
                    ["bonuses"] = MedicalBonusLedger.Capture(entry.Key),
                    ["organs"] = OrganFunctionState.Get(entry.Key).Capture()
                };
            }
        return result;
    }

    public void Restore(JToken payload, int version, SaveRestoreContext context)
    {
        if (!MedicalAuthorityService.IsAuthority) return;
        Pending.Clear();
        if (payload is not JObject players) return;
        foreach (var player in players.Properties())
            if (player.Value is JObject state) Pending[player.Name] = (JObject)state.DeepClone();
            else if (player.Value.Type == JTokenType.String)
                Pending[player.Name] = new JObject { ["effects"] = player.Value.Value<string>() ?? "" };
    }
}
