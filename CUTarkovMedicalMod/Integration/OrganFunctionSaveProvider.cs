using CUCoreLib.Saving;
using CUTarkovMedicalMod.Framework;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Integration;

public sealed class OrganFunctionSaveProvider : IBodySaveProvider
{
    public int GetVersion() => 1;
    public JToken Capture(Body body)
    {
        if (KrokMpHelper.IsMultiplayer) return null!;
        return OrganFunctionState.Get(body).Capture();
    }
    public void Restore(Body body, JToken payload, int version, SaveRestoreContext context)
    {
        if (!KrokMpHelper.IsMultiplayer && payload is JObject)
            OrganFunctionState.Get(body).Restore(payload);
    }
}
