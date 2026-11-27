using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

[HarmonyPatch]
internal static class MedicalBonusLedger
{
    private static readonly Dictionary<Body, List<JObject>> Entries = new();
    private static bool _restoring;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(ImmunityBonusManager), nameof(ImmunityBonusManager.AddBonus));
        yield return AccessTools.Method(typeof(StaminaBonusManager), nameof(StaminaBonusManager.AddBonus));
        yield return AccessTools.Method(typeof(StaminaCapBonusManager), nameof(StaminaCapBonusManager.AddBonus));
        yield return AccessTools.Method(typeof(ImmunityReductionManager), nameof(ImmunityReductionManager.AddReduction));
    }

    private static void Postfix(MethodBase __originalMethod, object[] __args)
    {
        if (_restoring || !MedicalAuthorityService.IsAuthority || __args[0] is not Body body) return;
        float amount = (float)__args[1];
        float duration = (float)__args[2];
        if (amount <= 0f) return;
        string kind = __originalMethod.DeclaringType == typeof(ImmunityBonusManager) ? "immunity" :
            __originalMethod.DeclaringType == typeof(StaminaBonusManager) ? "recovery" :
            __originalMethod.DeclaringType == typeof(StaminaCapBonusManager) ? "capacity" : "reduction";
        string source = __args.Length > 3 ? (string)__args[3] : "";
        if (!Entries.TryGetValue(body, out var entries)) Entries[body] = entries = new();
        entries.RemoveAll(e => e.Value<float>("expires") > 0f && e.Value<float>("expires") <= Time.time ||
            kind != "reduction" && e.Value<string>("kind") == kind && e.Value<string>("source") == source);
        entries.Add(new JObject { ["kind"] = kind, ["amount"] = amount, ["source"] = source,
            ["expires"] = duration > 0f ? Time.time + duration : -1f });
    }

    internal static JArray Capture(Body body)
    {
        var result = new JArray();
        if (!Entries.TryGetValue(body, out var entries)) return result;
        foreach (var entry in entries)
        {
            float expires = entry.Value<float>("expires");
            if (expires > 0f && expires <= Time.time) continue;
            var saved = (JObject)entry.DeepClone();
            saved.Remove("expires");
            saved["remaining"] = expires > 0f ? expires - Time.time : -1f;
            result.Add(saved);
        }
        return result;
    }

    internal static void Restore(Body body, JArray entries)
    {
        if (Entries.TryGetValue(body, out var previous))
            foreach (var entry in previous)
            {
                string source = entry.Value<string>("source") ?? "";
                ImmunityBonusManager.ClearBonus(body, source);
                StaminaBonusManager.ClearBonus(body, source);
                StaminaCapBonusManager.ClearBonus(body, source);
            }
        Entries.Remove(body);
        ImmunityReductionManager.ClearReductions(body);
        _restoring = true;
        try
        {
            foreach (var token in entries)
            {
                float amount = token.Value<float>("amount"), duration = token.Value<float>("remaining");
                string source = token.Value<string>("source") ?? "";
                switch (token.Value<string>("kind"))
                {
                    case "immunity": ImmunityBonusManager.AddBonus(body, amount, duration, source); break;
                    case "recovery": StaminaBonusManager.AddBonus(body, amount, duration, source); break;
                    case "capacity": StaminaCapBonusManager.AddBonus(body, amount, duration, source); break;
                    case "reduction": ImmunityReductionManager.AddReduction(body, amount, duration); break;
                }
            }
        }
        finally { _restoring = false; }
        var live = new List<JObject>();
        foreach (var token in entries)
        {
            var entry = (JObject)token.DeepClone();
            float remaining = entry.Value<float>("remaining");
            entry.Remove("remaining");
            entry["expires"] = remaining > 0f ? Time.time + remaining : -1f;
            live.Add(entry);
        }
        Entries[body] = live;
    }
}
