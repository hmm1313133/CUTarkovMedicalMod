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
            // Tr 找不到 key 时返回 key 本身，所以必须先判断 key 是否存在：
            // 否则注册时写好的描述会被覆盖成 "hepatic_support.desc" 这种字面量（实机反馈 2026-12-06）。
            if (I18n.Has(kv.Key + ".name")) kv.Value.fullName = I18n.Tr(kv.Key + ".name");
            if (I18n.Has(kv.Key + ".desc")) kv.Value.description = I18n.Tr(kv.Key + ".desc");
            LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, kv.Key, kv.Value.fullName ?? kv.Key);
            LocaleRegistry.Register(LocaleRegistry.LocaleCategory.Item, kv.Key + "dsc", kv.Value.description ?? "");
        }
    }
}
