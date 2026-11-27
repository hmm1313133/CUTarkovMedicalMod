using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 通用修复：网络/外部系统可能先创建了自定义医疗物品的 ItemInfo，但没有 useAction。
/// 扫描医疗模组里所有 (Body, Item) 的 *UseAction 静态方法，按 ItemKey 补回委托。
/// </summary>
internal static class MedicalUseActionRepair
{
    private static readonly Dictionary<string, ItemInfo.Use> Actions = new(StringComparer.OrdinalIgnoreCase);
    private static bool _built;
    private static float _lastTick;

    internal static void Tick()
    {
        try
        {
            if (Time.time - _lastTick < 5f) return;
            _lastTick = Time.time;
            if (!_built) Build();
            if (Actions.Count == 0 || Item.GlobalItems == null) return;

            foreach (var kv in Actions)
            {
                if (!ConsoleSpawnPatch.IsCustomMedicalItem(kv.Key)) continue;
                if (!Item.GlobalItems.TryGetValue(kv.Key, out var info) || info == null) continue;
                if (info.useAction != null) continue;
                info.useAction = kv.Value;
                Plugin.Log.LogWarning($"[MedicalUseRepair] Restored useAction for '{kv.Key}'.");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[MedicalUseRepair] tick failed: {ex.Message}");
        }
    }

    private static void Build()
    {
        _built = true;
        var asm = typeof(MedicalUseActionRepair).Assembly;
        foreach (var type in asm.GetTypes())
        {
            string? key = null;
            foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (f.FieldType != typeof(string)) continue;
                if (f.Name.IndexOf("Key", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var v = f.GetValue(null) as string;
                if (!string.IsNullOrEmpty(v) && (ConsoleSpawnPatch.IsCustomMedicalItem(v) || v.IndexOf("_c", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    key = v;
                    break;
                }
            }
            if (key == null) continue;

            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!m.Name.EndsWith("UseAction", StringComparison.Ordinal)) continue;
                var ps = m.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(Body) || ps[1].ParameterType != typeof(Item)) continue;
                try
                {
                    Actions[key] = (ItemInfo.Use)Delegate.CreateDelegate(typeof(ItemInfo.Use), m);
                }
                catch { }
                break;
            }
        }
        Plugin.Log.LogInfo($"[MedicalUseRepair] scanned {Actions.Count} food-style use actions.");
    }
}
