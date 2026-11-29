using System.Collections.Generic;
using CUCoreLib.Data;
using CUCoreLib.Registries;
using CUTarkovMedicalMod.Framework;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 物品名/描述统一注册到 CUCoreLib LocaleRegistry（官方负责 Locale.GetString 覆盖、
/// 语言切换与联机快照），并保留我们自己的 CustomItemInfo 引用以便即时刷新。
/// 取代 ItemI18nRegistry 反射 ItemRegistry.RegisteredItems 的写法。
/// </summary>
public static class MedicalLocalization
{
    private static readonly Dictionary<string, CustomItemInfo> _infos =
        new(System.StringComparer.OrdinalIgnoreCase);

    public static void Register(string id, CustomItemInfo info)
    {
        _infos[id] = info;
        LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, id, info.fullName ?? id);
        LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, id + "dsc", info.description ?? "");
    }

    public static void Refresh()
    {
        foreach (var kv in _infos)
        {
            var name = I18n.Tr(kv.Key + ".name");
            var desc = I18n.Tr(kv.Key + ".desc");
            if (!string.IsNullOrEmpty(name)) kv.Value.fullName = name;
            if (!string.IsNullOrEmpty(desc)) kv.Value.description = desc;
            LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, kv.Key, kv.Value.fullName ?? kv.Key);
            LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, kv.Key + "dsc", kv.Value.description ?? "");
        }
    }
}
