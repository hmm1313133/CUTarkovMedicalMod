using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using BepInEx.Logging;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

public interface IMedicalItemGrantSink
{
    bool TryGrantStartingLoadout(object bodyInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log);
    bool TryInjectWorldLoot(object worldGenerationInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log);
}

public static class MedicalInjectionBridge
{
    private static readonly object Lock = new();
    private static IMedicalItemGrantSink? _sink;

    public static void RegisterSink(IMedicalItemGrantSink sink)
    {
        lock (Lock) { _sink = sink; }
    }

    public static bool TryGrantStartingLoadout(object? bodyInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log)
    {
        if (bodyInstance == null || plan.Count == 0) return false;
        var sink = _sink;
        return sink != null && sink.TryGrantStartingLoadout(bodyInstance, plan, log);
    }

    public static bool TryInjectWorldLoot(object? worldGenerationInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log)
    {
        if (worldGenerationInstance == null || plan.Count == 0) return false;
        var sink = _sink;
        return sink != null && sink.TryInjectWorldLoot(worldGenerationInstance, plan, log);
    }
}

public sealed class DefaultMedicalItemGrantSink : IMedicalItemGrantSink
{
    public bool TryGrantStartingLoadout(object bodyInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log)
    {
        if (bodyInstance is not Body body) return false;

        // 空计划表示用户设置了 MaxItems=0，跳过所有起始物品（含保证针剂）
        if (plan.Count == 0)
        {
            log.LogInfo("StartingLoadout plan is empty, skipping all starting items (including guaranteed injectors).");
            return false;
        }

        var bodyType = body.GetType();
        var autoPickUp = AccessTools.Method(bodyType, "AutoPickUpItem", new[] { typeof(Item) });
        var firstEmptySlot = AccessTools.Method(bodyType, "FirstEmptySlot", Type.EmptyTypes);
        var pickUpItemCandidates = ResolvePickUpItemCandidates(bodyType);

        // 全部 14 根针剂每局必发，一根不差
        var mutablePlan = new List<MedicalGrantRequest>(plan);

        // 定义全部针剂（按序保证索引一致）
        var allGuaranteed = new (string source, MedicalGrantRequest request)[]
        {
            ("GuaranteedEtg",       new MedicalGrantRequest(EtgCItemSystem.EtgItemKey,           EtgCItemSystem.EtgDisplayName,           1, "GuaranteedEtg",       EtgCItemSystem.EtgBaseGameItemId)),
            ("GuaranteedZagustin",  new MedicalGrantRequest(ZagustinItemSystem.ItemKey,           ZagustinItemSystem.DisplayName,           1, "GuaranteedZagustin",  ZagustinItemSystem.BaseGameItemId)),
            ("GuaranteedMorphine",  new MedicalGrantRequest(MorphineItemSystem.ItemKey,           MorphineItemSystem.DisplayName,           1, "GuaranteedMorphine",  MorphineItemSystem.BaseGameItemId)),
            ("GuaranteedSJ12",      new MedicalGrantRequest(SJ12ItemSystem.ItemKey,               SJ12ItemSystem.DisplayName,               1, "GuaranteedSJ12",      SJ12ItemSystem.BaseGameItemId)),
            ("GuaranteedMule",      new MedicalGrantRequest(MuleItemSystem.ItemKey,               MuleItemSystem.DisplayName,               1, "GuaranteedMule",      MuleItemSystem.BaseGameItemId)),
            ("GuaranteedPropital",  new MedicalGrantRequest(PropitalItemSystem.ItemKey,           PropitalItemSystem.DisplayName,           1, "GuaranteedPropital",  PropitalItemSystem.BaseGameItemId)),
            ("GuaranteedSJ6",       new MedicalGrantRequest(SJ6ItemSystem.ItemKey,                SJ6ItemSystem.DisplayName,                1, "GuaranteedSJ6",       SJ6ItemSystem.BaseGameItemId)),
            ("GuaranteedSJ1",       new MedicalGrantRequest(Sj1ItemSystem.ItemKey,                Sj1ItemSystem.DisplayName,                1, "GuaranteedSJ1",       Sj1ItemSystem.BaseGameItemId)),
            ("GuaranteedPNB",       new MedicalGrantRequest(PnbItemSystem.ItemKey,                PnbItemSystem.DisplayName,                1, "GuaranteedPNB",       PnbItemSystem.BaseGameItemId)),
            ("GuaranteedObdolbos",  new MedicalGrantRequest(ObdolbosItemSystem.ItemKey,           ObdolbosItemSystem.DisplayName,           1, "GuaranteedObdolbos",  ObdolbosItemSystem.BaseGameItemId)),
            ("GuaranteedSJ9",       new MedicalGrantRequest(Sj9ItemSystem.ItemKey,                Sj9ItemSystem.DisplayName,                1, "GuaranteedSJ9",       Sj9ItemSystem.BaseGameItemId)),
            ("GuaranteedBlueblood", new MedicalGrantRequest(BluebloodItemSystem.ItemKey,          BluebloodItemSystem.DisplayName,          1, "GuaranteedBlueblood", BluebloodItemSystem.BaseGameItemId)),
            ("GuaranteedXTG12",     new MedicalGrantRequest(Xtg12ItemSystem.ItemKey,              Xtg12ItemSystem.DisplayName,              1, "GuaranteedXTG12",     Xtg12ItemSystem.BaseGameItemId)),
        ("GuaranteedMildronate",new MedicalGrantRequest(MildronateItemSystem.ItemKey,         MildronateItemSystem.DisplayName,         1, "GuaranteedMildronate",MildronateItemSystem.BaseGameItemId)),
        ("Guaranteed2A2BTG",    new MedicalGrantRequest(TwoATwoBTGItemSystem.ItemKey,        TwoATwoBTGItemSystem.DisplayName,        1, "Guaranteed2A2BTG",    TwoATwoBTGItemSystem.BaseGameItemId)),
        ("GuaranteedObdolbos2",  new MedicalGrantRequest(Obdolbos2ItemSystem.ItemKey,       Obdolbos2ItemSystem.DisplayName,         1, "GuaranteedObdolbos2", Obdolbos2ItemSystem.BaseGameItemId)),
        ("GuaranteedGoldenStar", new MedicalGrantRequest(GoldenStarItemSystem.ItemKey,       GoldenStarItemSystem.DisplayName,         1, "GuaranteedGoldenStar",GoldenStarItemSystem.BaseGameItemId)),
        ("GuaranteedVaseline",   new MedicalGrantRequest(VaselineItemSystem.ItemKey,         VaselineItemSystem.DisplayName,           1, "GuaranteedVaseline",  VaselineItemSystem.BaseGameItemId)),
        ("GuaranteedLibatine",   new MedicalGrantRequest(LibatineItemSystem.ItemKey,         LibatineItemSystem.DisplayName,           1, "GuaranteedLibatine",  LibatineItemSystem.BaseGameItemId)),
        ("GuaranteedIbuprofen",  new MedicalGrantRequest(IbuprofenItemSystem.ItemKey,        IbuprofenItemSystem.DisplayName,          2, "GuaranteedIbuprofen", IbuprofenItemSystem.BaseGameItemId)),
        ("GuaranteedMultiTool",  new MedicalGrantRequest(MultiToolItemSystem.ItemKey,         MultiToolItemSystem.DisplayName,          1, "GuaranteedMultiTool", MultiToolItemSystem.BaseGameItemId)),
        ("GuaranteedCms",        new MedicalGrantRequest(CmsKitItemSystem.ItemKey,             CmsKitItemSystem.DisplayName,              1, "GuaranteedCms",       CmsKitItemSystem.BaseGameItemId)),
        ("GuaranteedP22",        new MedicalGrantRequest(P22ItemSystem.ItemKey,                 P22ItemSystem.DisplayName,                 1, "GuaranteedP22",       P22ItemSystem.BaseGameItemId)),
        ("Guaranteed3BTG",       new MedicalGrantRequest(ThreeBTGItemSystem.ItemKey,           ThreeBTGItemSystem.DisplayName,             1, "Guaranteed3BTG",      ThreeBTGItemSystem.BaseGameItemId)),
        ("GuaranteedAdrenaline", new MedicalGrantRequest(AdrenalineItemSystem.ItemKey,         AdrenalineItemSystem.DisplayName,           1, "GuaranteedAdrenaline",AdrenalineItemSystem.BaseGameItemId)),
        ("GuaranteedH2O2",       new MedicalGrantRequest(H2O2ItemSystem.ItemKey,               H2O2ItemSystem.DisplayName,                 1, "GuaranteedH2O2",      H2O2ItemSystem.BaseGameItemId)),
        ("GuaranteedMultivitamin", new MedicalGrantRequest(MultivitaminItemSystem.ItemKey,    MultivitaminItemSystem.DisplayName,         1, "GuaranteedMultivitamin", MultivitaminItemSystem.BaseGameItemId)),
    };

        var checkingPredicates = new Func<MedicalGrantRequest, bool>[]
        {
            EtgCItemSystem.IsEtgRequest,
            ZagustinItemSystem.IsZagustinRequest,
            MorphineItemSystem.IsMorphineRequest,
            SJ12ItemSystem.IsSJ12Request,
            MuleItemSystem.IsMuleRequest,
            PropitalItemSystem.IsPropitalRequest,
            SJ6ItemSystem.IsSJ6Request,
            Sj1ItemSystem.IsSj1Request,
            PnbItemSystem.IsPnbRequest,
            ObdolbosItemSystem.IsObdolbosRequest,
            Sj9ItemSystem.IsSj9Request,
            BluebloodItemSystem.IsBluebloodRequest,
            Xtg12ItemSystem.IsXtg12Request,
            MildronateItemSystem.IsMildronateRequest,
            TwoATwoBTGItemSystem.IsTwoATwoBTGRequest,
            Obdolbos2ItemSystem.IsObdolbos2Request,
            GoldenStarItemSystem.IsGoldenStarRequest,
            VaselineItemSystem.IsVaselineRequest,
            LibatineItemSystem.IsLibatineRequest,
            IbuprofenItemSystem.IsIbuprofenRequest,
            MultiToolItemSystem.IsMultiToolRequest,
            CmsKitItemSystem.IsCmsRequest,
            P22ItemSystem.IsP22Request,
            ThreeBTGItemSystem.Is3BTGRequest,
            AdrenalineItemSystem.IsAdrenalineRequest,
            H2O2ItemSystem.IsH2O2Request,
            MultivitaminItemSystem.IsMultivitaminRequest,
        };

        for (var i = 0; i < allGuaranteed.Length; i++)
        {
            var (_, request) = allGuaranteed[i];
            var predicate = checkingPredicates[i];
            if (!mutablePlan.Any(predicate))
                mutablePlan.Insert(i, request);
        }

        // 针剂装入 medkit 发放，其它物品直接发放，避免开局库存被针剂挤占
        var injectorRequests = new List<MedicalGrantRequest>();
        var otherRequests = new List<MedicalGrantRequest>();
        foreach (var request in mutablePlan)
        {
            if (IsInjectorRequest(request))
                injectorRequests.Add(request);
            else
                otherRequests.Add(request);
        }

        var any = false;

        if (injectorRequests.Count > 0)
        {
            any |= GrantMedkitWithInjectors(
                body, injectorRequests, autoPickUp, firstEmptySlot, pickUpItemCandidates, log);
        }

        foreach (var request in otherRequests)
        {
            any |= GrantSingleItem(body, request, autoPickUp, firstEmptySlot, pickUpItemCandidates, log);
        }

        return any;
    }

    /// <summary>
    /// 判断是否为自定义针剂（装入 medkit 的对象）。
    /// </summary>
        private static bool IsInjectorRequest(MedicalGrantRequest request)
        => EtgCItemSystem.IsEtgRequest(request)
           || ZagustinItemSystem.IsZagustinRequest(request)
           || MorphineItemSystem.IsMorphineRequest(request)
           || SJ12ItemSystem.IsSJ12Request(request)
           || MuleItemSystem.IsMuleRequest(request)
           || PropitalItemSystem.IsPropitalRequest(request)
           || SJ6ItemSystem.IsSJ6Request(request)
           || PnbItemSystem.IsPnbRequest(request)
           || Sj1ItemSystem.IsSj1Request(request)
           || ObdolbosItemSystem.IsObdolbosRequest(request)
           || Sj9ItemSystem.IsSj9Request(request)
           || BluebloodItemSystem.IsBluebloodRequest(request)
           || Xtg12ItemSystem.IsXtg12Request(request)
           || MildronateItemSystem.IsMildronateRequest(request)
           || TwoATwoBTGItemSystem.IsTwoATwoBTGRequest(request)
           || Obdolbos2ItemSystem.IsObdolbos2Request(request)
           || GoldenStarItemSystem.IsGoldenStarRequest(request)
           || VaselineItemSystem.IsVaselineRequest(request)
           || LibatineItemSystem.IsLibatineRequest(request)
           || IbuprofenItemSystem.IsIbuprofenRequest(request)
           || MultiToolItemSystem.IsMultiToolRequest(request)
           || CmsKitItemSystem.IsCmsRequest(request)
           || TrimadolItemSystem.IsTrimadolRequest(request)
           || P22ItemSystem.IsP22Request(request)
           || ThreeBTGItemSystem.Is3BTGRequest(request)
           || AdrenalineItemSystem.IsAdrenalineRequest(request)
           || H2O2ItemSystem.IsH2O2Request(request)
           || MultivitaminItemSystem.IsMultivitaminRequest(request);

    /// <summary>
    /// 判断是否为自定义物品（针剂 + 药品）。
    /// 自定义物品通过容器刷新系统（WorldContainerLootSpawner / CorpseLootSpawner）刷新，
    /// 不作为地面掉落物生成。
    /// </summary>
    private static bool IsCustomItem(MedicalGrantRequest request)
        => true;  // 所有医疗模组物品都通过容器/尸体系统生成，不作为地面掉落

    /// <summary>
    /// 发放一个 medkit，并将所有针剂装入其中（通过原生 Container.LoadItem）。
    /// medkit 创建失败、或某根针剂装不入容器时，回退为直接发放该针剂。
    /// </summary>
    private static bool GrantMedkitWithInjectors(
        Body body, IReadOnlyList<MedicalGrantRequest> injectorRequests,
        MethodInfo? autoPickUp, MethodInfo? firstEmptySlot,
        IReadOnlyList<MethodInfo> pickUpItemCandidates, ManualLogSource log)
    {
        var medkitRequest = new MedicalGrantRequest("medkit", "Medkit", 1, "StartingMedkit", "medkit");
        var medkit = CreateMedicalItem(medkitRequest);
        if (medkit == null)
        {
            log.LogWarning("Could not create starting medkit; falling back to direct injector grants.");
            var any = false;
            foreach (var request in injectorRequests)
                any |= GrantSingleItem(body, request, autoPickUp, firstEmptySlot, pickUpItemCandidates, log);
            return any;
        }

        medkit.transform.position = body.transform.position;

        var container = GetItemContainer(medkit);
        log.LogInfo($"Starting medkit spawned, container present = {container != null}.");

        foreach (var request in injectorRequests)
        {
            var spawnCount = Math.Max(1, request.Count);
            for (var i = 0; i < spawnCount; i++)
            {
                var injector = CreateMedicalItem(request);
                if (injector == null)
                {
                    log.LogWarning($"Could not create injector '{request.SpawnItemId}'.");
                    continue;
                }

                // 先配置（修改 id/耐久/图标/标记），使 Container.CanHoldItem 能读到自定义 tags
                ConfigureCustomItem(injector, request);

                if (container != null && TryLoadItemIntoContainer(container, injector))
                {
                    log.LogInfo($"Loaded injector '{request.SpawnItemId}' into medkit ({i + 1}/{spawnCount}).");
                    continue;
                }

                // 回退：直接发放该针剂
                log.LogInfo($"Could not load '{request.SpawnItemId}' into medkit; granting directly ({i + 1}/{spawnCount}).");
                TryPlaceItemInInventory(body, injector, request, autoPickUp, firstEmptySlot, pickUpItemCandidates, log);
            }
        }

        // 拾取 medkit（内含针剂）
        var granted = TryPlaceItemInInventory(body, medkit, medkitRequest, autoPickUp, firstEmptySlot, pickUpItemCandidates, log);
        if (granted)
            log.LogInfo("Granted starting medkit with injectors inside.");
        else
            log.LogWarning("Failed to place starting medkit in inventory.");
        return granted;
    }

    /// <summary>
    /// 创建并直接发放单个物品（非针剂路径，保留原有 拾取→配置 顺序）。
    /// </summary>
    private static bool GrantSingleItem(
        Body body, MedicalGrantRequest request,
        MethodInfo? autoPickUp, MethodInfo? firstEmptySlot,
        IReadOnlyList<MethodInfo> pickUpItemCandidates, ManualLogSource log)
    {
        var spawnCount = Math.Max(1, request.Count);
        var any = false;
        for (var i = 0; i < spawnCount; i++)
        {
            var item = CreateMedicalItem(request);
            if (item == null)
            {
                log.LogWarning($"Could not create loadout item '{request.SpawnItemId}'.");
                continue;
            }

            if (TryPlaceItemInInventory(body, item, request, autoPickUp, firstEmptySlot, pickUpItemCandidates, log))
            {
                // 放置成功后配置（先放后配，避免重量/容器校验被自定义属性干扰）
                ConfigureCustomItem(item, request);
                any = true;
            }
        }
        return any;
    }

    /// <summary>
    /// 尝试将已创建的物品放入玩家库存：AutoPickUpItem → PickUpItem(slot) → 丢在身边。
    /// 不负责 ConfigureCustomItem，由调用方按需配置。
    /// </summary>
    private static bool TryPlaceItemInInventory(
        Body body, Item item, MedicalGrantRequest request,
        MethodInfo? autoPickUp, MethodInfo? firstEmptySlot,
        IReadOnlyList<MethodInfo> pickUpItemCandidates, ManualLogSource log)
    {
        // 策略1: AutoPickUpItem（最可靠）
        if (autoPickUp != null)
        {
            try
            {
                autoPickUp.Invoke(body, new object[] { item });
                log.LogInfo($"Granted via AutoPickUpItem: {request.SpawnItemId}.");
                return true;
            }
            catch (Exception ex)
            {
                log.LogWarning($"AutoPickUpItem '{request.SpawnItemId}' threw: {ex.Message}");
            }
        }

        // 策略2: PickUpItem with slot
        var slotIndex = ResolveSlotIndex(firstEmptySlot?.Invoke(body, Array.Empty<object>()));
        if (slotIndex >= 0 && TryInvokePickUpItem(body, item, slotIndex, true, pickUpItemCandidates))
        {
            log.LogInfo($"Granted via PickUpItem: {request.SpawnItemId}.");
            return true;
        }

        // 策略3: 生成在世界中
        if (TryDropNearBody(body, item, request, log))
        {
            log.LogInfo($"Dropped near body: {request.SpawnItemId}.");
            return true;
        }

        return false;
    }

    /// <summary>
    /// 通过反射获取 Item 的 Container（公共属性 container 或私有字段 cont）。
    /// </summary>
    private static object? GetItemContainer(Item item)
    {
        var prop = AccessTools.PropertyGetter(typeof(Item), "container");
        if (prop != null) return prop.Invoke(item, null);
        var field = AccessTools.Field(typeof(Item), "cont");
        return field?.GetValue(item);
    }

    /// <summary>
    /// 将物品装入容器。Container.LoadItem 内部有距离检查（&lt;10），故先把物品定位到容器位置；
    /// 并通过反射调用以规避对 Container 成员可见性的假设。
    /// 成功判定：物品 transform 已被 SetParent 为容器 transform 的子级。
    /// </summary>
    private static bool TryLoadItemIntoContainer(object container, Item item)
    {
        try
        {
            if (container is not Component containerComponent) return false;

            var loadMethod = AccessTools.Method(container.GetType(), "LoadItem", new[] { typeof(Item) });
            if (loadMethod == null) return false;

            // 满足 LoadItem 内部的距离检查
            item.transform.position = containerComponent.transform.position;

            loadMethod.Invoke(container, new object[] { item });

            // 验证：LoadItem 成功会把物品 SetParent 到容器 transform
            return item.transform.parent == containerComponent.transform;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 根据请求类型配置自定义针剂（ETG-c 或 Zagustin）。
    /// </summary>
    private static void ConfigureCustomItem(Item item, MedicalGrantRequest request)
    {
        if (EtgCItemSystem.IsEtgRequest(request))
            EtgCItemSystem.ConfigureSpawnedItem(item, request);
        else if (ZagustinItemSystem.IsZagustinRequest(request))
            ZagustinItemSystem.ConfigureSpawnedItem(item, request);
        else if (MorphineItemSystem.IsMorphineRequest(request))
            MorphineItemSystem.ConfigureSpawnedItem(item, request);
        else if (SJ12ItemSystem.IsSJ12Request(request))
            SJ12ItemSystem.ConfigureSpawnedItem(item, request);
        else if (MuleItemSystem.IsMuleRequest(request))
            MuleItemSystem.ConfigureSpawnedItem(item, request);
        else if (PropitalItemSystem.IsPropitalRequest(request))
            PropitalItemSystem.ConfigureSpawnedItem(item, request);
        else if (SJ6ItemSystem.IsSJ6Request(request))
            SJ6ItemSystem.ConfigureSpawnedItem(item, request);
        else if (PnbItemSystem.IsPnbRequest(request))
            PnbItemSystem.ConfigureSpawnedItem(item, request);
        else if (Sj1ItemSystem.IsSj1Request(request))
            Sj1ItemSystem.ConfigureSpawnedItem(item, request);
        else if (ObdolbosItemSystem.IsObdolbosRequest(request))
            ObdolbosItemSystem.ConfigureSpawnedItem(item, request);
        else if (Sj9ItemSystem.IsSj9Request(request))
            Sj9ItemSystem.ConfigureSpawnedItem(item, request);
        else if (BluebloodItemSystem.IsBluebloodRequest(request))
            BluebloodItemSystem.ConfigureSpawnedItem(item, request);
        else if (Xtg12ItemSystem.IsXtg12Request(request))
            Xtg12ItemSystem.ConfigureSpawnedItem(item, request);
        else if (MildronateItemSystem.IsMildronateRequest(request))
            MildronateItemSystem.ConfigureSpawnedItem(item, request);
        else if (TwoATwoBTGItemSystem.IsTwoATwoBTGRequest(request))
            TwoATwoBTGItemSystem.ConfigureSpawnedItem(item, request);
        else if (Obdolbos2ItemSystem.IsObdolbos2Request(request))
            Obdolbos2ItemSystem.ConfigureSpawnedItem(item, request);
        else if (GrizzlyKitItemSystem.IsGrizzlyKitRequest(request))
            GrizzlyKitItemSystem.ConfigureSpawnedItem(item, request);
        else if (AfakKitItemSystem.IsAfakKitRequest(request))
            AfakKitItemSystem.ConfigureSpawnedItem(item, request);
        else if (IfakKitItemSystem.IsIfakKitRequest(request))
            IfakKitItemSystem.ConfigureSpawnedItem(item, request);
        else if (SalewaKitItemSystem.IsSalewaKitRequest(request))
            SalewaKitItemSystem.ConfigureSpawnedItem(item, request);
        else if (AI2ItemSystem.IsAi2Request(request))
            AI2ItemSystem.ConfigureSpawnedItem(item, request);
        else if (GoldenStarItemSystem.IsGoldenStarRequest(request))
            GoldenStarItemSystem.ConfigureSpawnedItem(item, request);
        else if (VaselineItemSystem.IsVaselineRequest(request))
            VaselineItemSystem.ConfigureSpawnedItem(item, request);
        else if (LibatineItemSystem.IsLibatineRequest(request))
            LibatineItemSystem.ConfigureSpawnedItem(item, request);
        else if (IbuprofenItemSystem.IsIbuprofenRequest(request))
            IbuprofenItemSystem.ConfigureSpawnedItem(item, request);
        else if (MultiToolItemSystem.IsMultiToolRequest(request))
            MultiToolItemSystem.ConfigureSpawnedItem(item, request);
        else if (CmsKitItemSystem.IsCmsRequest(request))
            CmsKitItemSystem.ConfigureSpawnedItem(item, request);
        else if (TrimadolItemSystem.IsTrimadolRequest(request))
            TrimadolItemSystem.ConfigureSpawnedItem(item, request);
        else if (AluSplintItemSystem.IsAluSplintRequest(request))
            AluSplintItemSystem.ConfigureSpawnedItem(item, request);
        else if (TigzresqItemSystem.IsTigzresqRequest(request))
            TigzresqItemSystem.ConfigureSpawnedItem(item, request);
        else if (P22ItemSystem.IsP22Request(request))
            P22ItemSystem.ConfigureSpawnedItem(item, request);
        else if (ThreeBTGItemSystem.Is3BTGRequest(request))
            ThreeBTGItemSystem.ConfigureSpawnedItem(item, request);
        else if (AdrenalineItemSystem.IsAdrenalineRequest(request))
            AdrenalineItemSystem.ConfigureSpawnedItem(item, request);
        else if (H2O2ItemSystem.IsH2O2Request(request))
            H2O2ItemSystem.ConfigureSpawnedItem(item, request);
        else if (MultivitaminItemSystem.IsMultivitaminRequest(request))
            MultivitaminItemSystem.ConfigureSpawnedItem(item, request);
    }

    public bool TryInjectWorldLoot(object worldGenerationInstance, IReadOnlyList<MedicalGrantRequest> plan, ManualLogSource log)
    {
        if (worldGenerationInstance is not WorldGeneration world) return false;

        var generateEntityAtPos = AccessTools.Method(world.GetType(), "GenerateEntityAtPos",
            new[] { typeof(Vector2), typeof(GameObject) });
        if (generateEntityAtPos == null) return false;

        var spawnBase = GetSpawnBase(world);
        var any = false;

        foreach (var request in plan)
        {
            // 自定义物品通过容器刷新系统（WorldContainerLootSpawner / CorpseLootSpawner）刷新，
            // 不再作为地面掉落物生成
            if (IsCustomItem(request))
            {
                log.LogInfo($"World loot '{request.ItemKey}' is custom item, skipping ground drop (spawns from containers).");
                continue;
            }

            var spawnCount = Math.Max(1, request.Count);
            for (var i = 0; i < spawnCount; i++)
            {
                try
                {
                    var prefab = CreateWorldSpawnPrefab(request);
                    if (prefab == null) continue;

                    generateEntityAtPos.Invoke(world, new object[] { spawnBase, prefab });
                    any = true;
                }
                catch (Exception ex)
                {
                    log.LogWarning($"World loot '{request.SpawnItemId}' failed: {ex.Message}");
                }
            }
        }

        return any;
    }

    private static Item? CreateMedicalItem(MedicalGrantRequest request)
    {
        // 策略1: Resources.Load 加载预制体
        try
        {
            var prefab = Resources.Load<GameObject>(request.SpawnItemId);
            if (prefab != null)
            {
                var go = UnityEngine.Object.Instantiate(prefab);
                var item = go.GetComponent<Item>();
                if (item != null) return item;
                UnityEngine.Object.Destroy(go);
            }
        }
        catch { }

        return null;
    }

    private static GameObject? CreateWorldSpawnPrefab(MedicalGrantRequest request)
    {
        var item = CreateMedicalItem(request);
        if (item == null) return null;

        // 配置自定义针剂（修改 id/耐久/图标/marker），否则世界掉落物会是原生 syringe
        ConfigureCustomItem(item, request);

        var root = new GameObject($"MedicalWorldPrefab_{request.SpawnItemId}");
        item.transform.SetParent(root.transform, false);
        item.transform.localPosition = Vector3.zero;

        var drop = item.gameObject.GetComponent<FreshItemDrop>();
        if (drop == null) drop = item.gameObject.AddComponent<FreshItemDrop>();
        drop.enabled = true;

        return root;
    }

    private static List<MethodInfo> ResolvePickUpItemCandidates(Type bodyType)
    {
        return bodyType
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(m => string.Equals(m.Name, "PickUpItem", StringComparison.Ordinal))
            .Where(m => { var args = m.GetParameters(); return args.Length > 0 && args[0].ParameterType == typeof(Item); })
            .OrderByDescending(m => m.GetParameters().Length)
            .ToList();
    }

    private static int ResolveSlotIndex(object? nullableIndex)
    {
        if (nullableIndex == null) return -1;
        var t = nullableIndex.GetType();
        var hasValue = t.GetProperty("HasValue")?.GetValue(nullableIndex) as bool?;
        if (hasValue != true) return -1;
        var value = t.GetProperty("Value")?.GetValue(nullableIndex);
        return value != null ? Convert.ToInt32(value) : -1;
    }

    private static bool TryInvokePickUpItem(object body, Item item, int slotIndex, bool force, IReadOnlyList<MethodInfo> candidates)
    {
        foreach (var method in candidates)
        {
            var parameters = method.GetParameters();
            var args = new object?[parameters.Length];
            var ok = true;

            for (var i = 0; i < parameters.Length; i++)
            {
                var pt = parameters[i].ParameterType;
                if (i == 0 && pt == typeof(Item)) { args[i] = item; continue; }
                if (pt == typeof(int)) { args[i] = slotIndex; continue; }
                if (pt == typeof(bool)) { args[i] = force; continue; }

                var underlying = Nullable.GetUnderlyingType(pt);
                if (underlying == typeof(int)) { args[i] = slotIndex >= 0 ? Activator.CreateInstance(pt, slotIndex) : null; continue; }
                if (parameters[i].HasDefaultValue) { args[i] = parameters[i].DefaultValue; continue; }
                if (!pt.IsValueType) { args[i] = null; continue; }
                if (pt.IsEnum) { args[i] = Activator.CreateInstance(pt); continue; }
                ok = false; break;
            }

            if (!ok) continue;

            try
            {
                method.Invoke(body, args);
                return true;
            }
            catch { }
        }
        return false;
    }

    private static bool TryDropNearBody(Body body, Item item, MedicalGrantRequest request, ManualLogSource log)
    {
        try
        {
            var world = WorldGeneration.world;
            if (world != null)
            {
                var genMethod = AccessTools.Method(world.GetType(), "GenerateEntityAtPos",
                    new[] { typeof(Vector2), typeof(GameObject) });
                if (genMethod != null)
                {
                    var drop = item.gameObject.GetComponent<FreshItemDrop>();
                    if (drop == null) drop = item.gameObject.AddComponent<FreshItemDrop>();
                    drop.enabled = true;

                    var col = item.gameObject.GetComponent<BoxCollider2D>();
                    if (col == null) col = item.gameObject.AddComponent<BoxCollider2D>();

                    // 根据当前 Sprite 大小调整碰撞箱
                    var sr = item.GetComponent<SpriteRenderer>();
                    if (sr != null && sr.sprite != null)
                    {
                        var bounds = sr.sprite.bounds;
                        col.size = new Vector2(bounds.size.x, bounds.size.y);
                        col.offset = Vector2.zero;
                    }

                    genMethod.Invoke(world, new object[] { (Vector2)body.transform.position, item.gameObject });
                    return true;
                }
            }

            item.transform.position = body.transform.position + new Vector3(0.6f, 0f, 0f);
            item.gameObject.layer = LayerMask.NameToLayer("Ground");
            item.gameObject.SetActive(true);
            return true;
        }
        catch (Exception ex)
        {
            log.LogWarning($"Drop failed for '{request.SpawnItemId}': {ex.Message}");
            return false;
        }
    }

    private static Vector2 GetSpawnBase(WorldGeneration world)
    {
        var body = world.body;
        return body != null ? (Vector2)body.transform.position : Vector2.zero;
    }
}

[HarmonyPatch]
public static class MedicalSpawnHooks
{
    private static ManualLogSource? _log;
    private static bool _startingLoadoutGrantedThisRun;

    public static bool WasStartingLoadoutGrantedThisRun => _startingLoadoutGrantedThisRun;

    public static void SetLog(ManualLogSource log) => _log = log;

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.Start))]
    [HarmonyPrefix]
    static void ResetRunState() => _startingLoadoutGrantedThisRun = true;

    internal static void MarkGrantedFromRetry(int items)
    {
        _startingLoadoutGrantedThisRun = true;
    }

    public static void ForceDebugGrantCurrentRun() => _startingLoadoutGrantedThisRun = false;

    public static void TickGlobalGrantFallback() { /* 开局发放已禁用 */ }

}

[HarmonyPatch]
public static class MedicalWorldLootHooks
{
    private static ManualLogSource? _log;
    public static void SetLog(ManualLogSource log) => _log = log;

    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.FinishWorldGeneration))]
    [HarmonyPostfix]
    static void Postfix()
    {
        if (!MedicalFrameworkApi.IsInitialized || MedicalFrameworkApi.EffectiveMode == MedicalFeatureMode.Disabled)
            return;

        // 多人模式下仅主机执行世界掉落生成，客户端通过 KrokMP 同步接收物品
        if (!KrokMpHelper.ShouldSpawnLoot)
            return;

        var plan = MedicalFrameworkApi.BuildWorldLoot();
        if (plan.Count == 0) return;

        MedicalInjectionBridge.TryInjectWorldLoot(WorldGeneration.world, plan, _log ?? Plugin.Log);
    }
}
