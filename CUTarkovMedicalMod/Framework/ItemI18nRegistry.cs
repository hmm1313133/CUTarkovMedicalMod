using CUCoreLib.Data;
using CUTarkovMedicalMod.Core;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 兼容门面：保留 Register / CaptureItemInfo / RefreshAll 供 I18n 与
/// OrganSupportItems 调用，内部转发到 <see cref="MedicalLocalization"/>。
/// 不再反射 ItemRegistry.RegisteredItems（internal）、不再手写 key 字典。
/// 物品名/描述的官方本地化与刷新由 CUCoreLib LocaleRegistry 负责。
/// </summary>
public static class ItemI18nRegistry
{
    private static bool _isRefreshing;

    // P0：两个空 Register 重载与全库无调用的 CaptureItemInfo 已删除。
    // 物品名/描述由 MedicalRegistrar 直接走 CUCoreLib LocaleRegistry。

    public static void RefreshAll()
    {
        if (_isRefreshing) return; // 防止 RefreshAll → I18n.Tr → EnsureLoaded → RefreshAll 递归
        _isRefreshing = true;
        try
        {
            MedicalLocalization.Refresh();
            // 语言切换后描述被重写，器官负担段要按新语言补回（Describe 会先去掉旧的一段）。
            OrganBurdenRules.DescribeAll();
        }
        finally { _isRefreshing = false; }
    }
}
