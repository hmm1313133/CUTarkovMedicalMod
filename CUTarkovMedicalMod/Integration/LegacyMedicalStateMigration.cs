using CUCoreLib.Saving;
using CUTarkovMedicalMod.Framework;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Integration;

public sealed class LegacyMedicalStateMigration : ICustomSaveProvider
{
    public int GetVersion() => 2;
    public JToken Capture() => null!;

    public void Restore(JToken payload, int version, SaveRestoreContext context)
    {
        if (!MedicalAuthorityService.IsAuthority || payload is not JArray players) return;
        foreach (var player in players)
        {
            string? pid = player["pid"]?.Value<string>();
            var effects = player["effects"];
            if (string.IsNullOrEmpty(pid) || effects == null || AuthoritativeMedicalSaveProvider.Pending.ContainsKey(pid!)) continue;
            string json = effects.Type == JTokenType.String ? effects.Value<string>() ?? "" :
                effects.Type == JTokenType.Array ? effects.ToString(Newtonsoft.Json.Formatting.None) : "";
            AuthoritativeMedicalSaveProvider.Pending[pid!] = new JObject { ["schema"] = 1, ["effects"] = json };
        }
    }
}
