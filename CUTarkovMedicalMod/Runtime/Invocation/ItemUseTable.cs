using CUTarkovMedicalMod.Core.Effects;
using CUTarkovMedicalMod.Runtime.Interaction;

namespace CUTarkovMedicalMod.Runtime.Invocation;

/// <summary>
/// 物品 id → 使用回调的唯一映射。MedicalRegistrar 只从这里取 useAction / useLimbAction，
/// 不再扫描散落在各物品文件里的 [MedicalUse] 方法。
/// </summary>
internal static class ItemUseTable
{
    public static bool TryResolve(string itemId, out ItemInfo.Use? use, out ItemInfo.UseLimb? useLimb)
    {
        use = null;
        useLimb = null;

        var kit = ItemUseDefs.FindBandageKit(itemId);
        if (kit != null)
        {
            useLimb = (limb, item) => KitFlows.Bandage(limb, item, kit);
            return true;
        }

        var splint = ItemUseDefs.FindSplint(itemId);
        if (splint != null)
        {
            useLimb = (limb, item) => KitFlows.Splint(limb, item, splint);
            return true;
        }

        if (ItemUseDefs.SurgeryTools.TryGetValue(itemId, out var tool))
        {
            useLimb = (limb, item) => SurgeryFlow.OpenMenu(limb, item, tool.isCms, tool.tag, tool.dismemberedKey);
            use = (body, item) => SurgeryFlow.OpenMenuFromBodyUse(body, item, tool.isCms, tool.tag, tool.dismemberedKey);
            return true;
        }

        if (EffectCatalog.TryGetByItem(itemId, out _))
        {
            use = EffectItemUse.Use;
            return true;
        }

        return false;
    }
}
