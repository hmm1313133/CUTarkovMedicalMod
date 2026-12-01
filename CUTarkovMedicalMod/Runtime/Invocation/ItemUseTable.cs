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

        // 液体药品先于效果目录：布洛芬 / 利巴汀 / 金星药膏的效果由液体回调触发，不走 EffectItemUse。
        var liquid = TopicalDefs.ByItem(itemId);
        if (liquid != null)
        {
            switch (liquid.Mode)
            {
                case LiquidUseMode.Drink: use = (body, item) => LiquidFlows.Drink(body, item, liquid); break;
                case LiquidUseMode.ApplyToLimb: useLimb = (limb, item) => LiquidFlows.ApplyToLimb(limb, item, liquid); break;
                case LiquidUseMode.SyringeMinigame: useLimb = (limb, item) => LiquidFlows.Syringe(limb, item, liquid); break;
            }
            return true;
        }

        if (string.Equals(itemId, "h2o2", System.StringComparison.OrdinalIgnoreCase))
        {
            useLimb = LiquidFlows.H2O2;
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
