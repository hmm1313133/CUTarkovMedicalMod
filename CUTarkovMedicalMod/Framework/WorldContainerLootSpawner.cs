using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 世界容器战利品刷新系统。
/// 
/// 分类规则：
/// - 注射针剂类（etg, blueblood, mildronate, morphine, mule, obdolbos, obdolbos2, pnb,
///   propital, sj1, sj6, sj9, sj12, 2a2btg, xtg12, zagustin）→ 仅医疗箱刷新
/// - 药品类（ai2, goldenstar, vaseline, libatine, ibuprofen, grizzlykit, afak, ifak,
///   salewa, multitool, cms）→ 医疗箱、尸体、物资箱刷新
/// 
/// 机制：
/// - 医疗箱（medcrate）被破坏时：30% 掉 1~2 药品（针剂由 MedcrateStimSpawner 独立刷新，不互斥）
/// - 物资箱（containercrate）被破坏时：15% 掉 1~3 药品
/// - 尸体（corpse）生成时：10% 掉 1 药品
/// </summary>

/// <summary>
/// 医疗箱和物资箱的战利品掉落（BuildingEntity 被破坏时触发）。
///
/// 正式版把摧毁逻辑从 Update() 移到了 CheckDamage()（health 属性的 setter 内调用），
/// 所以这里改挂 CheckDamage 的 Postfix：
/// - CUCoreLib 1.2 对已知建筑会用自己的前缀接管掉落并 return false，
///   前缀返回 false 后排在后面的前缀会被跳过，但 Postfix 一定会执行；
/// - CheckDamage 每次受伤都会被调用，因此必须在 Postfix 里判断 health &lt; 0.5。
/// </summary>
[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.CheckDamage))]
public static class WorldContainerLootSpawner
{
    private static readonly HashSet<int> _processed = new();

    /// <summary>针剂权重表（仅医疗箱）</summary>
    internal static readonly (string itemKey, int weight)[] WeightedStims =
    {
        (EtgCItemSystem.EtgItemKey, 3),
        (BluebloodItemSystem.ItemKey, 5),
        (MildronateItemSystem.ItemKey, 7),
        (MorphineItemSystem.ItemKey, 9),
        (MuleItemSystem.ItemKey, 5),
        (ObdolbosItemSystem.ItemKey, 6),
        (Obdolbos2ItemSystem.ItemKey, 7),
        (R1EItemSystem.ItemKey, 5),
        (TrimadolItemSystem.ItemKey, 5),
        (PnbItemSystem.ItemKey, 9),
        (PropitalItemSystem.ItemKey, 6),
        (Sj1ItemSystem.ItemKey, 8),
        (SJ6ItemSystem.ItemKey, 7),
        (Sj9ItemSystem.ItemKey, 5),
        (SJ12ItemSystem.ItemKey, 7),
        (TwoATwoBTGItemSystem.ItemKey, 6),
        (Xtg12ItemSystem.ItemKey, 6),
        (ZagustinItemSystem.ItemKey, 3),
        (AdrenalineItemSystem.ItemKey, 4),
        (P22ItemSystem.ItemKey, 5),
        (ThreeBTGItemSystem.ItemKey, 7),
    };

    /// <summary>药品权重表（医疗箱、物资箱、尸体）</summary>
    private static readonly (string itemKey, int weight)[] WeightedMedicines =
    {
        (AI2ItemSystem.ItemKey, 8),
        (GoldenStarItemSystem.ItemKey, 10),
        (VaselineItemSystem.ItemKey, 14),
        (LibatineItemSystem.ItemKey, 11),
        (IbuprofenItemSystem.ItemKey, 10),
        (GrizzlyKitItemSystem.ItemKey, 4),
        (AfakKitItemSystem.ItemKey, 6),
        (IfakKitItemSystem.ItemKey, 10),
        (SalewaKitItemSystem.ItemKey, 8),
        (MultiToolItemSystem.ItemKey, 2),
        (CmsKitItemSystem.ItemKey, 4),
        (AluSplintItemSystem.ItemKey, 6),
        (TigzresqItemSystem.ItemKey, 4),
        (H2O2ItemSystem.ItemKey, 8),
        (MultivitaminItemSystem.ItemKey, 10),
        (AquapepsItemSystem.ItemKey, 10),
        (OrganSupportItems.LiverId, 7),
        (OrganSupportItems.KidneyId, 7),
    };

    internal static int TotalStimWeight { get; }
    private static readonly int TotalMedicineWeight;
    private static Dictionary<string, System.Action<Item>>? _configurators;
    private static bool _configuratorsBuilt;

    static WorldContainerLootSpawner()
    {
        TotalStimWeight = 0;
        foreach (var (_, w) in WeightedStims)
            TotalStimWeight += w;

        TotalMedicineWeight = 0;
        foreach (var (_, w) in WeightedMedicines)
            TotalMedicineWeight += w;
    }

    [HarmonyPostfix]
    private static void Postfix(BuildingEntity __instance)
    {
        if (__instance == null) return;

        // 多人模式下仅主机执行容器战利品生成
        if (!KrokMpHelper.ShouldSpawnLoot) return;

        // CheckDamage 每次受伤都会走一遍；只有血量跌破阈值才是"被摧毁"。
        // 不可摧毁建筑会把血量归零但不掉东西，直接跳过。
        if (__instance.indestructible) return;
        if (__instance.health >= 0.5f) return;

        int instanceId = __instance.GetInstanceID();
        if (_processed.Contains(instanceId)) return;
        _processed.Add(instanceId);

        string goName = __instance.gameObject.name.ToLowerInvariant();
        string buildingId = (__instance.id ?? "").ToLowerInvariant();

        bool isMedcrate = goName.Contains("medcrate") || buildingId == "medcrate";
        bool isContainerCrate = goName.Contains("containercrate") || buildingId == "containercrate";

        if (!isMedcrate && !isContainerCrate) return;

        BuildConfigurators();

        if (isMedcrate)
        {
            // 医疗箱：30% 掉 1~2 药品
            if (Random.value <= 0.30f)
            {
                int count = Random.Range(1, 3);
                Plugin.Log.LogInfo($"[WorldLoot] Medcrate broken, dropping {count} medicine(s).");
                for (int i = 0; i < count; i++)
                {
                    string key = PickWeighted(WeightedMedicines, TotalMedicineWeight);
                    string prefab = GetPrefabForKey(key);
                    SpawnItem(key, __instance.transform.position, prefab);
                }
            }

            // 针剂刷新合并到这里（原 MedcrateStimSpawner 的独立 Prefix），
            // 这样 CheckDamage 上只保留一个模组 Postfix。
            MedcrateStimSpawner.Roll(__instance);
        }
        else if (isContainerCrate)
        {
            // 物资箱：15% 掉 1~3 药品
            if (Random.value <= 0.15f)
            {
                int count = Random.Range(1, 4);
                Plugin.Log.LogInfo($"[WorldLoot] Containercrate broken, dropping {count} medicine(s).");
                for (int i = 0; i < count; i++)
                {
                    string key = PickWeighted(WeightedMedicines, TotalMedicineWeight);
                    string prefab = GetPrefabForKey(key);
                    SpawnItem(key, __instance.transform.position, prefab);
                }
            }
        }
    }

    internal static string PickWeighted((string itemKey, int weight)[] table, int totalWeight)
    {
        int roll = Random.Range(1, totalWeight + 1);
        int accum = 0;
        foreach (var (key, weight) in table)
        {
            accum += weight;
            if (roll <= accum) return key;
        }
        return table[table.Length - 1].itemKey;
    }

    private static string GetPrefabForKey(string itemKey)
    {
        // 药品类物品基于 bruisekit 预制体
        return "bruisekit";
    }

    internal static void SpawnItem(string itemKey, Vector3 position, string prefabName)
    {
        try
        {
            Vector2 pos = position + new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(1f, 3f));
            float rot = Random.Range(0f, 360f);

            // 使用 Utils.Create 代替 Resources.Load + Instantiate，
            // 使 CUCoreLib 拦截创建自定义物品，并触发 KrokMP 网络注册
            var go = Utils.Create(itemKey, pos, rot);
            if (go == null)
            {
                Plugin.Log.LogWarning($"[WorldLoot] Utils.Create failed for '{itemKey}'");
                return;
            }

            var item = go.GetComponent<Item>();
            if (item == null)
            {
                Object.Destroy(go);
                return;
            }

            if (_configurators != null && _configurators.TryGetValue(itemKey, out var configurator))
            {
                configurator(item);
            }
            else
            {
                item.id = itemKey;
                item.SetCondition(1f);
            }

            go.AddComponent<FreshItemDrop>();
            Plugin.Log.LogInfo($"[WorldLoot] Spawned {itemKey} at {pos}");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[WorldLoot] Failed to spawn '{itemKey}': {ex.Message}");
        }
    }

    private static void BuildConfigurators()
    {
        if (_configuratorsBuilt) return;
        _configuratorsBuilt = true;
        _configurators = new Dictionary<string, System.Action<Item>>(System.StringComparer.OrdinalIgnoreCase);

        // 针剂
        foreach (var (itemKey, _) in WeightedStims)
        {
            var capKey = itemKey;
            var req = new MedicalGrantRequest(capKey, capKey, 1, "WorldContainerLoot");
            _configurators[capKey] = (item) => ConfigureItem(capKey, req, item);
        }

        // 药品
        foreach (var (itemKey, _) in WeightedMedicines)
        {
            var capKey = itemKey;
            var req = new MedicalGrantRequest(capKey, capKey, 1, "WorldContainerLoot");
            _configurators[capKey] = (item) => ConfigureItem(capKey, req, item);
        }
    }

    private static void ConfigureItem(string itemKey, MedicalGrantRequest req, Item item)
    {
        // 针剂
        if (OrganSupportItems.Matches(itemKey))
            OrganSupportItems.Configure(item, itemKey);
        else if (PropitalItemSystem.IsPropitalRequest(req))
            PropitalItemSystem.ConfigureSpawnedItem(item, req);
        else if (PnbItemSystem.IsPnbRequest(req))
            PnbItemSystem.ConfigureSpawnedItem(item, req);
        else if (MuleItemSystem.IsMuleRequest(req))
            MuleItemSystem.ConfigureSpawnedItem(item, req);
        else if (SJ6ItemSystem.IsSJ6Request(req))
            SJ6ItemSystem.ConfigureSpawnedItem(item, req);
        else if (SJ12ItemSystem.IsSJ12Request(req))
            SJ12ItemSystem.ConfigureSpawnedItem(item, req);
        else if (Sj1ItemSystem.IsSj1Request(req))
            Sj1ItemSystem.ConfigureSpawnedItem(item, req);
        else if (Sj9ItemSystem.IsSj9Request(req))
            Sj9ItemSystem.ConfigureSpawnedItem(item, req);
        else if (EtgCItemSystem.IsEtgRequest(req))
            EtgCItemSystem.ConfigureSpawnedItem(item, req);
        else if (ZagustinItemSystem.IsZagustinRequest(req))
            ZagustinItemSystem.ConfigureSpawnedItem(item, req);
        else if (BluebloodItemSystem.IsBluebloodRequest(req))
            BluebloodItemSystem.ConfigureSpawnedItem(item, req);
        else if (Xtg12ItemSystem.IsXtg12Request(req))
            Xtg12ItemSystem.ConfigureSpawnedItem(item, req);
        else if (MildronateItemSystem.IsMildronateRequest(req))
            MildronateItemSystem.ConfigureSpawnedItem(item, req);
        else if (TwoATwoBTGItemSystem.IsTwoATwoBTGRequest(req))
            TwoATwoBTGItemSystem.ConfigureSpawnedItem(item, req);
        else if (MorphineItemSystem.IsMorphineRequest(req))
            MorphineItemSystem.ConfigureSpawnedItem(item, req);
        else if (ObdolbosItemSystem.IsObdolbosRequest(req))
            ObdolbosItemSystem.ConfigureSpawnedItem(item, req);
        else if (Obdolbos2ItemSystem.IsObdolbos2Request(req))
            Obdolbos2ItemSystem.ConfigureSpawnedItem(item, req);
        else if (R1EItemSystem.IsR1ERequest(req))
            R1EItemSystem.ConfigureSpawnedItem(item, req);
        else if (TrimadolItemSystem.IsTrimadolRequest(req))
            TrimadolItemSystem.ConfigureSpawnedItem(item, req);
        else if (AdrenalineItemSystem.IsAdrenalineRequest(req))
            AdrenalineItemSystem.ConfigureSpawnedItem(item, req);
        else if (P22ItemSystem.IsP22Request(req))
            P22ItemSystem.ConfigureSpawnedItem(item, req);
        else if (ThreeBTGItemSystem.Is3BTGRequest(req))
            ThreeBTGItemSystem.ConfigureSpawnedItem(item, req);
        else if (InjectorBoxItemSystem.IsInjectorBoxRequest(req))
            InjectorBoxItemSystem.ConfigureSpawnedItem(item, req);
        else if (AluSplintItemSystem.IsAluSplintRequest(req))
            AluSplintItemSystem.ConfigureSpawnedItem(item, req);
        else if (TigzresqItemSystem.IsTigzresqRequest(req))
            TigzresqItemSystem.ConfigureSpawnedItem(item, req);
        // 药品
        else if (AI2ItemSystem.IsAi2Request(req))
            AI2ItemSystem.ConfigureSpawnedItem(item, req);
        else if (GoldenStarItemSystem.IsGoldenStarRequest(req))
            GoldenStarItemSystem.ConfigureSpawnedItem(item, req);
        else if (VaselineItemSystem.IsVaselineRequest(req))
            VaselineItemSystem.ConfigureSpawnedItem(item, req);
        else if (LibatineItemSystem.IsLibatineRequest(req))
            LibatineItemSystem.ConfigureSpawnedItem(item, req);
        else if (IbuprofenItemSystem.IsIbuprofenRequest(req))
            IbuprofenItemSystem.ConfigureSpawnedItem(item, req);
        else if (GrizzlyKitItemSystem.IsGrizzlyKitRequest(req))
            GrizzlyKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (AfakKitItemSystem.IsAfakKitRequest(req))
            AfakKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (IfakKitItemSystem.IsIfakKitRequest(req))
            IfakKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (SalewaKitItemSystem.IsSalewaKitRequest(req))
            SalewaKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (MultiToolItemSystem.IsMultiToolRequest(req))
            MultiToolItemSystem.ConfigureSpawnedItem(item, req);
        else if (CmsKitItemSystem.IsCmsRequest(req))
            CmsKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (H2O2ItemSystem.IsH2O2Request(req))
            H2O2ItemSystem.ConfigureSpawnedItem(item, req);
        else if (MultivitaminItemSystem.IsMultivitaminRequest(req))
            MultivitaminItemSystem.ConfigureSpawnedItem(item, req);
        else if (AquapepsItemSystem.IsAquapepsRequest(req))
            AquapepsItemSystem.ConfigureSpawnedItem(item, req);
        else
        {
            item.id = itemKey;
            item.SetCondition(1f);
        }
    }
}

/// <summary>
/// 空投舱(LifePod)和空投胶囊(DropCapsule)的针剂掉落。
/// LifePod: 15% 掉 1 针剂；DropCapsule: 20% 掉 1 针剂。
/// 通过 WorldGeneration.GenerateLifePods / GenerateDropCapsules 期间的 Container.Awake 触发。
/// </summary>
public static class PodStimSpawner
{
    internal static bool InLifePodGen = false;
    internal static bool InDropCapsuleGen = false;

    private static readonly HashSet<int> _processed = new();

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateLifePods))]
    public static class GenerateLifePodsPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => InLifePodGen = true;
        [HarmonyPostfix]
        public static void Postfix() => InLifePodGen = false;
    }

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateDropCapsules))]
    public static class GenerateDropCapsulesPatch
    {
        [HarmonyPrefix]
        public static void Prefix() => InDropCapsuleGen = true;
        [HarmonyPostfix]
        public static void Postfix() => InDropCapsuleGen = false;
    }

    [HarmonyPatch(typeof(Container), nameof(Container.Awake))]
    public static class ContainerAwakePatch
    {
        [HarmonyPostfix]
        public static void Postfix(Container __instance)
        {
            if (!InLifePodGen && !InDropCapsuleGen) return;
            if (!KrokMpHelper.ShouldSpawnLoot) return;

            int id = __instance.GetInstanceID();
            if (_processed.Contains(id)) return;
            _processed.Add(id);

            var pos = __instance.transform.position;
            float chance = InDropCapsuleGen ? 0.20f : 0.15f;

            if (Random.value <= chance)
            {
                string key = WorldContainerLootSpawner.PickWeighted(
                    WorldContainerLootSpawner.WeightedStims,
                    WorldContainerLootSpawner.TotalStimWeight);
                WorldContainerLootSpawner.SpawnItem(key, pos, "syringe");
                Plugin.Log.LogInfo($"[PodStim] Spawned {key} at {pos} ({(InDropCapsuleGen ? "DropCapsule" : "LifePod")})");
            }
        }
    }
}

/// <summary>
/// 尸体战利品刷新（CorpseScript.Start 时触发）。
/// 尸体生成时，在其附近掉落 0~2 药品。
/// </summary>
[HarmonyPatch(typeof(CorpseScript), nameof(CorpseScript.Start))]
public static class CorpseLootSpawner
{
    private static readonly (string itemKey, int weight)[] WeightedMedicines =
    {
        (AI2ItemSystem.ItemKey, 8),
        (GoldenStarItemSystem.ItemKey, 10),
        (VaselineItemSystem.ItemKey, 14),
        (LibatineItemSystem.ItemKey, 11),
        (IbuprofenItemSystem.ItemKey, 10),
        (GrizzlyKitItemSystem.ItemKey, 4),
        (AfakKitItemSystem.ItemKey, 6),
        (IfakKitItemSystem.ItemKey, 10),
        (SalewaKitItemSystem.ItemKey, 8),
        (MultiToolItemSystem.ItemKey, 2),
        (CmsKitItemSystem.ItemKey, 4),
        (AluSplintItemSystem.ItemKey, 6),
        (TigzresqItemSystem.ItemKey, 4),
        (H2O2ItemSystem.ItemKey, 8),
        (MultivitaminItemSystem.ItemKey, 10),
        (AquapepsItemSystem.ItemKey, 10),
        (OrganSupportItems.LiverId, 7),
        (OrganSupportItems.KidneyId, 7),
    };

    private static readonly int TotalMedicineWeight;
    private static Dictionary<string, System.Action<Item>>? _configurators;
    private static bool _configuratorsBuilt;

    static CorpseLootSpawner()
    {
        TotalMedicineWeight = 0;
        foreach (var (_, w) in WeightedMedicines)
            TotalMedicineWeight += w;
    }

    [HarmonyPostfix]
    private static void Postfix(CorpseScript __instance)
    {
        // 多人模式下仅主机执行尸体战利品生成
        if (!KrokMpHelper.ShouldSpawnLoot) return;

        try
        {
            // 尸体：10% 掉 1 药品
            if (Random.value > 0.15f) return;

            int count = 1;

            Plugin.Log.LogInfo($"[WorldLoot] Corpse spawned, dropping {count} medicine(s).");

            BuildConfigurators();

            for (int i = 0; i < count; i++)
            {
                string key = PickWeighted();
                SpawnItem(key, __instance.transform.position);
            }
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[WorldLoot] Corpse loot failed: {ex.Message}");
        }
    }

    private static string PickWeighted()
    {
        int roll = Random.Range(1, TotalMedicineWeight + 1);
        int accum = 0;
        foreach (var (key, weight) in WeightedMedicines)
        {
            accum += weight;
            if (roll <= accum) return key;
        }
        return WeightedMedicines[WeightedMedicines.Length - 1].itemKey;
    }

    private static void SpawnItem(string itemKey, Vector3 position)
    {
        try
        {
            Vector2 pos = position + new Vector3(Random.Range(-1f, 1f), Random.Range(0.5f, 2f));
            float rot = Random.Range(0f, 360f);

            // 使用 Utils.Create 代替 Resources.Load + Instantiate，
            // 使 CUCoreLib 拦截创建自定义物品，并触发 KrokMP 网络注册
            var go = Utils.Create(itemKey, pos, rot);
            if (go == null)
            {
                Plugin.Log.LogWarning($"[WorldLoot] Utils.Create failed for '{itemKey}'");
                return;
            }

            var item = go.GetComponent<Item>();
            if (item == null)
            {
                Object.Destroy(go);
                return;
            }

            if (_configurators != null && _configurators.TryGetValue(itemKey, out var configurator))
            {
                configurator(item);
            }
            else
            {
                item.id = itemKey;
                item.SetCondition(1f);
            }

            go.AddComponent<FreshItemDrop>();
            Plugin.Log.LogInfo($"[WorldLoot] Spawned {itemKey} at {pos} (from corpse)");
        }
        catch (System.Exception ex)
        {
            Plugin.Log.LogWarning($"[WorldLoot] Failed to spawn '{itemKey}' from corpse: {ex.Message}");
        }
    }

    private static void BuildConfigurators()
    {
        if (_configuratorsBuilt) return;
        _configuratorsBuilt = true;
        _configurators = new Dictionary<string, System.Action<Item>>(System.StringComparer.OrdinalIgnoreCase);

        foreach (var (itemKey, _) in WeightedMedicines)
        {
            var capKey = itemKey;
            var req = new MedicalGrantRequest(capKey, capKey, 1, "CorpseLoot");
            _configurators[capKey] = (item) => ConfigureItem(capKey, req, item);
        }
    }

    private static void ConfigureItem(string itemKey, MedicalGrantRequest req, Item item)
    {
        if (AI2ItemSystem.IsAi2Request(req))
            AI2ItemSystem.ConfigureSpawnedItem(item, req);
        else if (GoldenStarItemSystem.IsGoldenStarRequest(req))
            GoldenStarItemSystem.ConfigureSpawnedItem(item, req);
        else if (VaselineItemSystem.IsVaselineRequest(req))
            VaselineItemSystem.ConfigureSpawnedItem(item, req);
        else if (LibatineItemSystem.IsLibatineRequest(req))
            LibatineItemSystem.ConfigureSpawnedItem(item, req);
        else if (IbuprofenItemSystem.IsIbuprofenRequest(req))
            IbuprofenItemSystem.ConfigureSpawnedItem(item, req);
        else if (GrizzlyKitItemSystem.IsGrizzlyKitRequest(req))
            GrizzlyKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (AfakKitItemSystem.IsAfakKitRequest(req))
            AfakKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (IfakKitItemSystem.IsIfakKitRequest(req))
            IfakKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (SalewaKitItemSystem.IsSalewaKitRequest(req))
            SalewaKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (MultiToolItemSystem.IsMultiToolRequest(req))
            MultiToolItemSystem.ConfigureSpawnedItem(item, req);
        else if (CmsKitItemSystem.IsCmsRequest(req))
            CmsKitItemSystem.ConfigureSpawnedItem(item, req);
        else if (AluSplintItemSystem.IsAluSplintRequest(req))
            AluSplintItemSystem.ConfigureSpawnedItem(item, req);
        else if (TigzresqItemSystem.IsTigzresqRequest(req))
            TigzresqItemSystem.ConfigureSpawnedItem(item, req);
        else if (H2O2ItemSystem.IsH2O2Request(req))
            H2O2ItemSystem.ConfigureSpawnedItem(item, req);
        else if (MultivitaminItemSystem.IsMultivitaminRequest(req))
            MultivitaminItemSystem.ConfigureSpawnedItem(item, req);
        else if (AquapepsItemSystem.IsAquapepsRequest(req))
            AquapepsItemSystem.ConfigureSpawnedItem(item, req);
        else
        {
            item.id = itemKey;
            item.SetCondition(1f);
        }
    }
}
