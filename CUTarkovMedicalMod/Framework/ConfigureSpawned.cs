using System.Collections.Generic;
using CUTarkovMedicalMod.Core.Effects;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 本 mod 手动生成物品（控制台回退、容器 / 尸体 / 医疗箱掉落、网络物品补配置）后的统一配置，
/// 取代各物品文件里的 ConfigureSpawnedItem。贴图、碰撞箱、容器属性由 CUCoreLib 在 Item.Start 统一设置。
/// 液体药品与 v0.5 一致：把容器内容替换成满容量的本药液体（生成模板来自原版水瓶，可能带着水）。
/// </summary>
internal static class ConfigureSpawned
{
    public static void Apply(Item item, string itemId)
    {
        if (item == null) return;
        if (OrganSupportItems.Matches(itemId))
        {
            OrganSupportItems.Configure(item, itemId);
            return;
        }

        item.id = itemId;
        item.SetCondition(1f);

        var liquid = TopicalDefs.ByItem(itemId);
        if (liquid == null) return;
        var wat = item.GetComponent<WaterContainerItem>();
        bool added = wat == null;
        if (added) wat = item.gameObject.AddComponent<WaterContainerItem>();
        wat!.stack = new List<LiquidStack> { new(liquid.LiquidId, liquid.Capacity) };
        if (!added) wat.UpdateCondition();
    }
}
