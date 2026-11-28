# CUTarkovMedicalMod v0.5.0 重构契约（新版本一步到位适配）

目标环境：游戏 v1.0.2 (Unity 2022.3.62) / BepInEx 5.4.23.5 /
CUCoreLib 1.1 / Together-CasualtiesMP 5.5.5 / HarmonyX 2.9。

用户决策（2026-11-28）：
- 范围：**一步到位做到 P3**（含效果状态迁移、多人权威收敛、小游戏拆分）。
- 验证：**按静态分析推进**，不依赖实机日志；每阶段必须 `dotnet build -c Release` 0 error。
- 兼容：**旧存档只需不崩溃，效果可丢失**（不需要迁移旧 ESD / schema=1/2 数据）。

> **实施状态（v0.5.0 已完成）**：P0 / P1 / P2 全部落地，P3 的
> 「BodyStatus 效果状态 + 主机权威单一 SyncEnvelope + 删除旧 MP/Save 层」已落地；
> `dotnet build -c Release` = **0 Error(s) / 0 Warning(s)**。
> 唯一未做的是 `OrganRepairMinigame`（1645 行）的**完整状态机拆分**——
> 该文件含大量硬编码 UI 坐标与相位字段，在无实机视觉回归的前提下强拆极易引入画面回归，
> 本次只完成 Sprite 工厂缓存与共享定义抽取，留作后续配合截图对比单独进行。
> 详见 [Release/CHANGELOG_v0.5.0.md](../Release/CHANGELOG_v0.5.0.md) 的「已知边界」。
>
> **交付分支**：`refactor/v0.5.0-cucorelib1.1`（基于 `main`，已推送到 `origin`）。
> `git fetch origin && git checkout refactor/v0.5.0-cucorelib1.1` 即可取得全部实现与文档。
> 下文 §2~§7 保留为设计契约与验收依据，具体实现以 `Core/` 与 `Framework/` 现况为准。

---

## 1. 设计原则

1. **单一事实来源**：`Core/MedicalItemSpec.cs` 的 `MedicalItems.All` 是唯一物品表。
   其余所有清单（目录、spawn 映射、i18n key、图标、buff、效果注册表、条件修复 key）
   必须由它派生，禁止再手写第二份 id 列表。
2. **只用官方契约**：CUCoreLib / Together 的公开 Registry、Status、Moodle、Locale、
   AssetLoader、ModOptions、Recipe、Liquid、DropPool、MultiplayerApi、CCLBody。
   禁止反射读依赖的私有字段/方法名；禁止用 Harmony 接管依赖内部实现。
3. **数据与驱动分离**：状态（可存档/可同步）放 `BodyStatus`；每帧逻辑放运行时泵
   （MonoBehaviour），不把私有字段名写进序列化白名单。
4. **主机唯一权威**：客户端只发意图，主机执行并产生状态；状态由 CUCoreLib
   `StatusRegistry` / `MultiplayerPlayerStatusSync` 自动同步，客户端不反向写健康字段。
5. **可观测**：启动自检（清单一致性 / 注册结果 / 反射-free 目标 / 补丁安装汇总）；
   禁止空 `catch {}`；失败必须落一条带目标名的日志。

## 2. 目标文件布局

```
CUTarkovMedicalMod/
├── Plugin.cs                       # 入口：有序初始化 + 自检 + PatchAllIsolated(保留)
├── Core/                           # 新基础设施（本契约定义）
│   ├── MedicalItemSpec.cs          # ★ 单一物品表 + 派生视图
│   ├── MedicalUseAttribute.cs      # [MedicalUse(id)] / [MedicalEffect(id)]
│   ├── MedicalExecution.cs         # 权威判定（薄封装 MultiplayerApi）
│   ├── MedicalConfig.cs            # BepInEx 配置 + ModOptionsRegistry
│   ├── MedicalRegistrar.cs         # 官方注册入口（Awake 一次性）
│   ├── MedicalLocalization.cs      # LocaleRegistry + I18n 薄封装
│   ├── MedicalAssets.cs            # AssetLoader 图标/音频
│   ├── MedicalEffects.cs           # 效果激活/查询门面
│   ├── MedicalEffectStatus.cs      # BodyStatus + 自描述序列化
│   ├── MedicalEffectBridge.cs      # 每 Body 一个运行时泵（MonoBehaviour）
│   ├── MedicalStateSerializer.cs   # 反射自身字段（无外部白名单）
│   ├── MedicalFormula.cs           # CCLBody 贡献 + TimedModifierRegistry
│   ├── MedicalMoodles.cs           # MoodleRegistry 门面
│   ├── MedicalSync.cs              # 单一 SyncEnvelope（ver/session/revision/kind/payload）
│   └── MedicalDiagnostics.cs       # 启动自检与汇总日志
├── Framework/                      # 内容层：每个 *ItemSystem 只保留玩法
│   ├── *ItemSystem.cs              # 只留 XxxUseAction / *EffectController / 数值
│   ├── Organ*/Surgery*/Prosthesis*/# 器官与手术子系统（保留，适配新门面）
│   ├── NightmareSystem.cs / TunnelVisionOverlay.cs / SkillEffectHelper.cs
│   └── ...                         # 少量游戏逻辑修复型补丁（必须保留）
└── Lang/ Framework/Assets/         # 资源
```

## 3. 关键契约（C# 签名）

### 3.1 物品表
```csharp
public enum MedicalPrefab { Syringe, Bruisekit, Splint }
public enum MedicalUseKind { Instant, Drink, Inject, ApplyToLimb, Minigame, Container, Splint, None }

public sealed class MedicalItemSpec {
    public string Id { get; init; } = "";
    public MedicalPrefab Prefab { get; init; }
    public float Capacity { get; init; }          // 0 = 非液体容器
    public string? LiquidId { get; init; }
    public string IconFile { get; init; } = "";   // Framework/Assets 下文件名
    public float IconScale { get; init; } = 1f;
    public string[] Tags { get; init; } = Array.Empty<string>();
    public float Weight { get; init; } = 0.1f;
    public int Value { get; init; } = 10;
    public int Recognition { get; init; } = 8;
    public MedicalUseKind Use { get; init; }
    public string? EffectId { get; init; }        // 关联 BodyStatus 效果
    public string? UseActionMethod { get; init; } // 由 [MedicalUse] 特性取代
    public Type? SystemType { get; init; }        // 内容类型（图标/委托发现）
    public DropPool Pools { get; init; } = DropPool.None;
    public float SpawnFrequency { get; init; } = 1f;
    public string? RecipeId { get; init; }
    public string? ContainerId { get; init; }
    public bool Wearable { get; init; }
}
public static class MedicalItems {
    public static IReadOnlyList<MedicalItemSpec> All { get; }
    public static IReadOnlyDictionary<string, MedicalItemSpec> ById { get; }
    public static bool TryGet(string id, out MedicalItemSpec spec);
    public static IEnumerable<string> Ids { get; }
}
```

### 3.2 使用入口与效果控制器标记
```csharp
[AttributeUsage(AttributeTargets.Method)]
public sealed class MedicalUseAttribute : Attribute { public string Id { get; } }

[AttributeUsage(AttributeTargets.Class)]
public sealed class MedicalEffectAttribute : Attribute { public string Id { get; } }
```
每个 `*ItemSystem` 的 `XxxUseAction(Body, Item)` / `XxxLimbAction(Limb, Item)`
标注 `[MedicalUse("id")]`；注册器一次性扫描程序集绑定委托，不再
`Delegate.CreateDelegate` 散落 38 处。

### 3.3 效果状态（P3 核心）
```csharp
[StatusOptions(Key = "cutarkovmedical.effects", SaveEnabled = true,
               ClientAuthoritative = false)]
public sealed class MedicalEffectStatus : BodyStatus {
    public Dictionary<string, JObject> Controllers { get; set; } = new();
    public int Revision { get; set; }
}
```
- `MedicalStateSerializer.Capture(MonoBehaviour)` / `Restore(MonoBehaviour, JObject)`：
  **反射该控制器自身类型的全部实例字段**（int/float/bool/string/enum/数组/字典），
  不依赖任何外部字段名白名单。字段改名只影响新档（用户已允许旧档效果丢失）。
- `MedicalEffectBridge : MonoBehaviour`：每个 Body 最多一个。
  * 主机/单机：每 1s 把 Body 上所有 `IMedicalEffectController` 快照写入
    `body.GetStatus<MedicalEffectStatus>()` 并 `Revision++`。
  * 客户端：检测 `Revision` 变化 → 由快照重建控制器并 `Restore`。
  * 控制器仍负责自身 `Update()` 玩法逻辑（不经由反射白名单）。
- `MedicalEffects.Activate(Body, string effectId)` / `IsActive` / `Remaining`：
  统一激活门面；内部保证 Bridge 存在、委托给控制器 `ActivateOrRefresh()`。
- **删除**：`Eff.cs`、`MedicalEffectStateSchema.cs`、`EffectBackup.cs`、
  `MedicalEffectSaveProvider`、`AuthoritativeMedicalSaveProvider`、
  `MultiPlayerStateSaveProvider`、`LegacyMedicalStateMigration`、
  `MedicalBonusLedger.cs`。仅保留 `OrganFunctionSaveProvider`（器官状态仍走官方
  `IBodySaveProvider`）。

### 3.4 公式贡献
```csharp
public enum MedicalModifierKind { Immunity, ImmunityReduction, StaminaRegen,
                                  StaminaCap, MaxEncumberance, MaxSpeed, JumpSpeed,
                                  AveragePain }
```
`MedicalFormula` 每帧按 `(Body, kind, source)` 汇总活跃贡献，通过
`using (CCLBody.Use(body))` 写入 `CCLBody.*`。**删除** `MuleEncumberancePatch.Transpiler`
与 `ImmunityReductionPatch.Transpiler`（v0.4.6 changelog 的未修根因），
不再与 CUCoreLib `BodyFormulaPatches` 争抢同一 IL 锚点。

### 3.5 多人（P3）
```csharp
public sealed class SyncEnvelope {
    public int ver = 3;
    public string session = "";      // Guid，进程级
    public long revision;            // 主机单调递增
    public string pid = "";          // 目标玩家持久 id
    public string kind = "";         // UseIntent / Snapshot / ProcedureIntent / ProcedureResult
    public JObject payload = new();
}
```
- 单一通道 `cutarkovmedical.sync.v3`，全部走 `CUCoreLib.Networking.MultiplayerApi`
  （`RegisterServerHandler` / `RegisterClientHandler` / `SendToServer` / `Broadcast`）。
- 主机校验 `pid` 归属、`item` 可达、请求频率；客户端只应用结果。
- 状态同步交给 `StatusRegistry` 自动快照；**不**再手写 30+ 健康字段 JSON、
  **不**再 `ForceHealth` / `Server_QueueSendCharacterHealth` 反射、
  **不**再 `PushClientState` 反向写健康。
- **删除**：`KrokMpStateBridge.cs`、`KrokMpHealthSyncPatch.cs`、`QolMpSaveCompat.cs`、
  `TogetherMpTransport.cs`、`EffectBackup.cs`(含 EffectSyncNetwork)、
  `MedicalUseRequestSync.cs`、`MedicalFieldProtection.cs`、
  `MedicalMindwipeAuthorityPatch.cs`、`MedicalDisconnectSnapshotPatch.cs`、
  `NetworkItemLifecycle.cs`、`MedicalUseActionRepair.cs`、`MedicalTemplateFactory.cs`。
- `KrokMpHelper` / `MedicalAuthorityService` 保留为**薄兼容门面**（公开 API 不变，
  内部转 `MultiplayerApi`），供器官/小游戏文件过渡；最终可删。

### 3.6 注册入口
```csharp
// Plugin.Awake() 中，CUCoreLib 已由 [BepInDependency] 保证先加载
MedicalRegistrar.RegisterAll();     // ItemRegistry / LiquidRegistry / RecipeRegistry /
                                    // LocaleRegistry / MoodleRegistry / ModOptionsRegistry
```
- `ItemRegistry.Register(id, info, icon, spawnFrequency)` + `ToCustomItemInfo(ItemInfo)`；
  `CustomItemInfo` 用 `SpriteScale` / `DropPool` / `SpawnFrequency` / `SpawnComponents` /
  `Container` / `Syringe` / `Bandage` 表达一切，不再手写 PPU、不再 patch
  `CustomInstantiate.GetOrCreateTemplate` / `ResolvePrefab`、不再
  `capacity=0 + defaultContents=[{water,0}]` 骗模板。
- 配方 `RecipeRegistry.Register`；液体 `LiquidRegistry.Register` + `CustomLiquidInfo`
  的 `onDrink/onHealthUse/onApplyToLimb/onInject`（官方已保证网络快照保留回调）。
- 本地化 `LocaleRegistry.Register(LocaleCategory.Item, id, name)` 与 `id+"dsc"`。
- 资源 `AssetLoader.LoadSpriteFromPluginFolder` / `LoadAudioFromPluginFolder`。

### 3.7 保留（游戏逻辑修复型补丁，官方无替代）
`HasTagNullSafetyPatch`、`StimConditionFix`、`MiniBarrelLiquidFilterPatch`、
`LiquidContainerRestrictPatch`、`AquapepsConditionZeroPatch`、`GroundMedicalUsePatch`、
`WoundDropFallback`、`ProstheticGuard`、`DuneDrugEffectPatch`、`OrganDrugExposurePatch`、
`CharSelectModNotesPatch`、`GunHotkeysPatch`、`HoverDescriptionHelper`(删空方法)、
`PatchAllIsolated`（HarmonyX 2.9 的 `PatchAll()` 仍无逐类 try/catch）。

## 4. 已确认的新版本破坏面（必须修）

| 旧做法 | 新版本事实 | 处理 |
|---|---|---|
| `SaveCoordinator.GetSavePath` | 1.1 只有 `TryGetSavePath` | 删 `QolMpSaveCompat` |
| `<Stats>k__BackingField` 反射 | `Item.Stats => GetItem(id)` 计算属性 | 删反射，靠 `ItemRegistry` 注入 |
| `ObjectCanBeIgnoredForNetwork` | 5.5.5 不存在 | 删 |
| `TogetherMpTransport` 按 `Array/IEnumerable` 筛 `Server_SendToClients` | 5.5.5 为 byref 泛型集合，必然失配 | 删，改 `MultiplayerApi` |
| 8 个 `KrokoshaCasualtiesMP.*` fallback | 程序集不存在 | 删 |
| `PackData2_Finalizer` 吞 `KeyNotFoundException` | 液体注册挂在无调用者的 `EffectBackup.Tick()` | 删；用 `LiquidRegistry` |
| `MedicalAuthorityService.Ready` 依赖两个反射解析 | 签名一变所有针剂失效 | 改 `MultiplayerApi`；`Ready` 恒 true + 降级 |
| 两个 transpiler 与 CUCoreLib `BodyFormulaPatches` 同目标 | 叠加顺序风险 | 改 `CCLBody` |
| `MedicalTemplateFactory` Prefix 内 `throw` | 整条生成链抛异常 | 删 |

## 5. 阶段与验收

| 阶段 | 内容 | 验收 |
|---|---|---|
| P0 | 契约/分支/基线/自检 | build 0 error；启动日志含自检汇总 |
| P1 | 修确定性失效 + P0/P1 bug + 删死代码 | build 0 error；无空 catch |
| P2 | 单一物品表、官方注册、统一使用链路、公式/I18n/资源/设置/配方/战利品/Moodle 迁移 | build 0 error；`MedicalItems.All` 唯一 id 表 |
| P3 | BodyStatus 效果、单一 SyncEnvelope、小游戏拆分 | build 0 error；旧档加载不抛异常 |
| 收尾 | 删净死代码、README/CHANGELOG/版本号、静态一致性检查 | build 0 error；`git diff --stat` |

**验证边界**：静态分析 + 编译 + 反编译签名核对；不做实机运行验证。
所有无法静态判定的行为在 `MedicalDiagnostics` 中输出为可核查的启动日志项。
