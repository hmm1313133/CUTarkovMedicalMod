# v0.5.0 — 面向新版本的一步到位架构重写

**目标环境**：Casualties: Unknown **v1.0.2** / Unity 2022.3.62 / BepInEx 5.4.23.5 /
CUCoreLib **1.1** / Together-CasualtiesMP **5.5.5** / HarmonyX **2.9.0.0**

**验证方式**：按用户要求**仅静态分析**（反编译签名 + 编译期 + 启动自检日志），
未做实机联机验证。`dotnet build -c Release` = **0 Error(s) / 0 Warning(s)**
（v0.4.6 baseline 为 39 警告 / 0 错误）。

**兼容性策略**：旧存档只需**不崩溃**，旧效果允许丢失。旧格式被直接忽略，
不再保留 4 套 SaveProvider 与旧档迁移层。

---

## 架构评估结论（重构动因）

| 问题 | 旧实现 | 后果 |
|------|--------|------|
| 物品定义分散 | 8~11 份平行 ID 清单、38 份 `*ItemSystem.cs` 复制粘贴注册样板 | 改一个 ID 要改十几处；`goldenstar` 重复定义 |
| 绕过官方 API | 反射 `Item.GlobalItems`、`CloneItemInfo`、`CreateFallbackItemInfo`、`MergeTags`、`Delegate.CreateDelegate`；`CUCoreLibMode.OnItemsSetup()` 手抄字段 | 与新版本 `Item.Stats` 计算属性/官方注册表冲突 |
| 模板补丁 | `MedicalTemplateFactory` patch `CustomInstantiate.GetOrCreateTemplate` / `ResolvePrefab`；用 `capacity=0 + defaultContents=[{water,0}]` 骗 `"waterbottle"` | 官方 `CustomItemInfo.TemplateItemId` 已够用 |
| IL 注入 | 2 个 `HandlePeriodicChecks` Transpiler 与 CUCoreLib `BodyFormulaPatches.Transpiler` 争同一 IL | **v0.4.5 事故根因**：`MuleEncumberancePatch.Transpiler` 抛 `InvalidOperationException`，`PatchAll()` 中断，36 个后续补丁未安装；v0.4.6 只修了隔离没修根因 |
| 效果状态 4 套表 | `Eff.Ctrl`、`Eff.ESD`、`MedicalEffectStateSchema.Fields`、`Eff.Res` 特例 | 新增字段要同步 4 处 |
| 存档/多人补补丁 | 4 个自定义 SaveProvider + 旧档迁移 + 6 套 MP 层 + 反射 Together 内部类型 | 大量死 `Install()`、无调用者的 `EffectBackup.Tick()` |
| 确定性新版断供 | `SaveCoordinator.GetSavePath`→`TryGetSavePath`；`Item.Stats` 无 `<Stats>k__BackingField`；`ObjectCanBeIgnoredForNetwork` 不存在；`TogetherMpTransport` 签名不匹配；`KrokoshaCasualtiesMP.*` 死类型；`MedicalAuthorityService.Ready` 反射脆弱 | 升级后必然 NPE / 静默失效 |

---

## P0 / P1：确定性断供与真实 Bug 修复

- `ConsoleSpawnPatch.ConfigureNetworkItem` 删除 `<Stats>k__BackingField` 反射（新版 `Item.Stats` 为计算属性）。
- 删除 `TogetherMpTransport`（签名不匹配）、`KrokMpStateBridge` / `KrokMpHealthSyncPatch` / `KrokMpLiquidSyncPatch` / `QolMpSaveCompat` 等依赖不存在类型的死代码。
- `MedicalAuthorityService.Ready` 改为恒真门面；`IsAuthority` 统一到 `MedicalExecution`。
- `EffectBackup.GetBodyToPlayerDict()` 返回 `Dictionary<Body, object>`，修复 `IDictionary.TryGetValue` / `entry.Key` 编译错误；pid/body 解析改走 `MultiplayerApi.ResolveKrokMpType` / `FindKrokMpMember` / `FindKrokMpMethod`。
- 删除两个冲突 Transpiler（`MuleEncumberancePatch`、`ImmunityReductionPatch`），改用 CCLBody + Postfix。
- `EtgStimRegistryPatch`（`Item.SetupItems` Postfix 重复注册）整类删除。
- **3 个真实 NPE**：`CmsKitItemSystem` / `MultiToolItemSystem` 启动 minigame 前判 `MinigameBase.main == null`；`SJ6ItemSystem` 访问 `_body.jumpSpeed` 前判空。
- **更多空值/空 catch 修复**：`SurgeryMenuMinigame._limb.isAbdomen` / `LaunchVanilla` 参数、`OrganRepairMinigame._limb.pain`、`GroundMedicalUsePatch`（3 个静默 catch + Harmony003 误报抑制）、`WoundDropFallback.__instance`、`DuneDrugEffectPatch.category`、`SJ6ItemSystem` 的 `AddBonus`、`OrganDrugExposurePatch` 全量可空注解、`UpdateNotifier` 未用字段、`R1EItemSystem._sideEffectActive` 死字段。
- **安全加固**：`OrganRepairSync` 手术请求缺 `int` 字段从 `?? 99` 放行改为 `?? 0` 拒绝。
- **内存**：`WorldContainerLootSpawner` / `MedcrateStimSpawner` 的 `_processed` HashSet 加上限清理；`OrganRepairMinigame` 的 4 个程序化 Sprite 工厂改为按参数缓存（旧实现每次手术生成上百个不释放的 Texture2D/Sprite）。
- `MedicalItems` 静态构造对重复 ID fail-fast；修正 `3btg` 图标为实际存在的 `3-(b-TG).png`。

## P2：单一定义源 + 官方 API

- 新增 `Core/MedicalItemSpec.cs`：42 个 spec（21 针剂 / 5 液体 / 10  kit / 2 夹板 / 4 器官），
  统一 `Id / Prefab / Capacity / LiquidId / IconFile / Tags / Weight / Value / Recognition /
  Use / EffectId / SystemType / Pools / SpawnFrequency / RecipeId / ContainerId`。
- 新增 `[MedicalUse]` / `[MedicalLiquid]` / `[MedicalEffect]` 特性与 `IMedicalEffectController`；
  36 个使用入口、23 个效果控制器、5 个液体构建器全部标记化（`AluSplint` / `Tigzresq`
  内联 lambda 提取为命名方法）。
- `Core/MedicalRegistrar.RegisterAll()` 一次性通过官方
  `ItemRegistry` / `LiquidRegistry` / `RecipeRegistry` / `LocaleRegistry` /
  `ModOptionsRegistry` / `AssetLoader` / `DropPool` / `SpawnFrequency` 注册，
  使用 `BeginOwnerRegistration(Plugin.ModGuid)` 支持 CUCoreLib ContentReload owner 语义。
- `MedicalCatalog.DefaultItems`、`ConsoleSpawnPatch.CustomItemPrefabs`、
  `OrganSupportItems`、容器掉落权重表全部派生自 `MedicalItems`，删除第二/第三/第四份 ID 清单。
- `Core/MedicalConfig.cs` 统一 5 个选项（BepInEx Config + ModOptionsRegistry 双写）；
  `NightmareSettings` 不再 patch `Settings.EnsureLoaded` / 手动 Add `SettingBool` / 每帧轮询。
- `StimBuffIndicator` → `MoodleRegistry.AddMoodle`；`ItemI18nRegistry` → `LocaleRegistry`；
  `MedAudioCache` → `AssetLoader`；`RecipePatch` → `RecipeRegistry.Register`。
- `Core/MedicalFormula.cs` 用 `CCLBody.Use(body)` 写官方 `BodyFormulaData` 贡献字典。
- `Core/MedicalDiagnostics.cs`：启动校验图标/绑定/效果/液体/ModOption/Harmony 补丁数，
  `Plugin.Run(stage, action)` 逐阶段 try/catch + `[MedicalStartup]` 日志 + `ReportStartup()`。

## P3：BodyStatus 效果 + 主机权威单一信封

- `MedicalEffectStatus : BodyStatus`
  `[StatusOptions(Key="cutarkovmedical.effects", SaveEnabled=true, ClientAuthoritative=false)]`，
  `Controllers` / `Revision` / `Signature`。
- `MedicalStateSerializer` 自描述反射序列化（标量/枚举/Vector/Color/数组/`Dictionary<Limb,float>`），
  取代 4 套手写状态表；忽略 `UnityEngine.Object` / 委托 / byref / 不支持的字典。
- `MedicalEffectBridge`（`Body.Start` Postfix 自动挂载）：主机每 1s 采集快照、
  每帧应用公式；客户端按 `Revision` 变化销毁并重建控制器；`OnDestroy` 复位公式。
- `MedicalSync` 单一 `SyncEnvelope(v3)` 通道 `cutarkovmedical.sync.v3`；
  `Submit` 自动区分客户端→主机与单机/主机本地执行；4 类请求
  （`organ.dose` / `organ.repair` / `prosthesis.install` / `limb.proc`）全部收敛到该通道。
- 删除 23 个死文件（旧集成层、4 套 SaveProvider、旧档迁移、MP 兼容层、模板补丁、
  重复 useAction 补丁、探针/诊断桩等；完整清单见 README 项目结构）。
- `PatchAllIsolated` 保留：HarmonyX 2.9 的 `PatchAll(Assembly)` 仍无逐类异常隔离。

## 已知边界 / 实机待确认

按用户「按静态分析推进」的约束，以下点**未做实机验证**，由启动自检日志覆盖：

1. `MultiplayerApi.IsRunning` 在 CasualtiesMP 5.5.5 的实际取值时机。
2. `StatusRegistry` 网络快照对 `Dictionary<string, JObject>` 的 `JsonSerializer.Populate` 还原行为。
3. `MoodleRegistry.AddMoodle` 的显示/去重时长与旧 `MoodleManager` 直操作是否等价。
4. 4 个 Sync Kind 的端到端往返（客户端提交 → 主机结算 → 广播）。
5. `OrganRepairMinigame`（1645 行）的**完整状态机拆分**未做：本次只完成 Sprite 工厂缓存与
   共享权重/定义抽取。该文件含大量硬编码 UI 坐标与相位字段，在无实机视觉回归的前提下
   强拆极易引入画面回归，建议后续配合截图对比单独进行。
6. 部署环境存在重复 `CUCoreLib.dll`
   （`BepInEx/plugins/CUCoreLib.dll` 与 `BepInEx/plugins/Together/CUCoreLib.dll`），
   BepInEx 会打印 `Skipping [CUCoreLib 1.1] because a newer version exists (CUCoreLib 1.1)`。
   部署前请只保留一份。

---

## 文件变更摘要

- **新增** `Core/` **17 个文件**：
  `MedicalItemSpec` / `MedicalUseAttribute` / `MedicalRegistrar` / `MedicalConfig` /
  `MedicalAssets` / `MedicalLocalization` / `MedicalEffects` / `MedicalEffectStatus` /
  `MedicalEffectBridge` / `MedicalStateSerializer` / `MedicalFormula` / `MedicalSync` /
  `MedicalMoodles` / `MedicalDiagnostics` / `MedicalBootstrap` / `MedicalExecution` /
  `Net48Polyfills`。
- **重写** `Plugin.cs`、`MedicalAuthorityService.cs`、`KrokMpHelper.cs`、
  `EffectBackup.cs`、`StimBuffIndicator.cs`、`ItemI18nRegistry.cs`、`MedAudioCache.cs`、
  `MedicalFramework.cs`、`ConsoleSpawnPatch.cs`、`OrganSupportItems.cs`、
  `OrganDoseSync.cs`、`OrganRepairSync.cs`、`ProsthesisInstallSync.cs`、
  `LimbSurgery.cs`、`RecipePatch.cs`、`NightmareSystem.cs` 等。
- **删除** 23 个死文件。
- **清理** 38 个 `*ItemSystem.cs` 的旧注册样板，净删 5361 行。
- **版本号**：`Plugin.ModVersion` 与 `.csproj` `<Version>` 均为 `0.5.0`。

---

## 分支与提交

本次重构提交在分支 **`refactor/v0.5.0-cucorelib1.1`**（基于 `main`，推送到 `origin`）：

```powershell
git fetch origin
git checkout refactor/v0.5.0-cucorelib1.1
```

随分支一并提交的还有工作区既有的 `vars.targets`（游戏目录从
`Casualties Unknown Demo` 更新为正式版 `Casualties Unknown`）与 `.gitignore`。
`vars.targets` 中的 `BaseGamePath` 是本机绝对路径，clone 后请按 README
「配置游戏路径」一节改成自己的安装位置。

**文档更新记录（v0.5.0 推送时）**：README 补全「分支与提交」与本机路径说明、
把 M.U.L.E. 表格里残留的「Transpiler」改为 `CCLBody` 官方贡献、
修正医疗物品一览标题；本 CHANGELOG 修正 `Core/` 文件数为 17；
`docs/REFACTOR_PLAN.md` 的实施状态补充分支名。

---

## 修订记录：日志驱动热修复（同一分支后续提交）

用户提供 `LogOutput.log`（一次完整的单机→多人→返回主菜单运行）后，按实机日志复核并修复。
模组本身**全程无 Exception / Error，93 个 Harmony 补丁 0 失败，启动自检只有 1 条告警**。

### 已修复（3 项）

1. **游戏内物品变得特别大**（用户报告）
   - 证据：`[GrizzlyKit] Configured spawned item ... localScale=(3.25, 3.25, 3.25)`。
   - 根因：`MedicalRegistrar` 把旧版 `MedicalItemDef.worldSizeMultiplier`
     （2.5 / 3.25 / 1.04…，旧版通过 `AdjustIconToWorldSize` 的 **PPU 除法**放大图标）
     直接写进 `CustomItemInfo.SpriteScale`。CUCoreLib 官方语义完全不同：
     `ItemRegistryPatches.ApplyCustomScale` 会执行
     `item.transform.localScale = Vector3.one * SpriteScale`，并按
     `ResolveInventoryIconScale` 同倍放大背包图标 `sizeDelta` 与
     `ApplySpriteCollision` 生成的碰撞体 → 物品、背包图标、碰撞体一起放大 2.5~3.25 倍。
   - 修复：`info.SpriteScale = 1f`（保持官方默认）。`AssetLoader` 的 `8f` PPU
     是 CUCoreLib 声明的 `PPU_WORLD`，本身正确，不改。
   - `MedicalItemSpec.IconScale` 保留但补注释，明确禁止再写入官方 SpriteScale。

2. **官方 DropPool 生成概率被清零**
   - 证据：`LootPool injected 4 custom items`（42 个物品只进了 4 个官方池）。
   - 根因：`Math.Max(0, (int)Math.Round(spec.SpawnFrequency * multiplier))` 把
     0.35 / 0.5 / 0.6 / 0.4 全部取整成 **0**，且 `FractionalSpawnFrequency` 为 null；
     `DropPoolRegistry.GetEntryCount` 因此返回 0。
   - 修复：改用官方公开重载
     `ItemRegistry.Register(id, info, icon, float frequency)`
     （`ToCustomItemInfo` 对已是 `CustomItemInfo` 的对象原样返回，字段不丢），
     由 `DropPoolRegistry.ValidateSpawnFrequency` 写入小数频率并按小数部分做概率 roll。

3. **启动自检误报 `orphan [MedicalEffect] controller 'goldenstar' has no item`**
   - 根因：`MedicalItemSpec` 里 `Liquid("goldenstar", ...)` 漏了 `effect:`，
     但 `GoldenStarEffectController` 带 `[MedicalEffect("goldenstar")]`。
   - 修复：补 `effect: "goldenstar"`，`consistency issues` 归零。

### 降噪（非功能问题）

- `LiquidContainerRestrictPatch` 拦截自定义药液灌入 minibarrel 是**预期设计**
  （原版 `DistributeMiniBarrels` 会从 `Liquids.Registry` 随机选液体），
  一次世界生成会打 20+ 条 Warning。改为 `LogDebug`，不再刷屏。

### 日志中的环境/第三方问题（非本模组代码，需部署侧处理）

| 现象 | 归属 / 处理 |
|------|-------------|
| `Skipping [CUCoreLib 1.1] because a newer version exists (CUCoreLib 1.1)` | 两份 `CUCoreLib.dll`（`BepInEx/plugins/` 与 `BepInEx/plugins/Together/`）重复加载，请只保留一份 |
| `Skipping CUCoreLib save-provider persistence because KrokMP's active save directory could not be resolved safely` | CUCoreLib 在多人 run + QoL 环境下跳过 SaveProvider 落盘。`MedicalEffectStatus` 的存档依赖它，故**多人局效果不会写入本地存档**；单机 run 正常，多人下靠 `StatusRegistry` 网络同步（主机权威） |
| `Loading [QoL Unknown 1.1.4]` | QoL 实际已安装（旧评估假设未安装）。已删除的 `QolMpSaveCompat` 只影响旧档效果恢复，按约定允许丢失；QoL 自身 `72/72 patchers` 正常 |
| `Failed to patch: MovementCourse_Start_MultiplayerPatch` / `Wearable.CreateSprites` 找不到 / 退出时 `Steamworks is not initialized` | Together / HarmonyX / 其它 mod 与游戏 v1.0.2 的适配问题，与本模组无关 |
| 图标从 `M:\SteamLibrary\...\BepInEx\plugins\CUTarkovMedicalMod\` 加载 | 实际运行目录在 **M: 盘**，而 `vars.targets` 指向 **E: 盘**。构建自动部署没有落到实际游戏目录，重新构建后需手动复制 DLL/资源到 M: 盘插件目录 |

### 已核实为非问题

- `Added 1 liquids`：出自 `LiquidRegistry.LogInitialInjectionSummary`，带
  `LoggedInitialInjection` 只打一次，是**首次注入时的瞬时累计计数**；
  5 个自定义液体最终都生效（日志中 5 种 `*_liquid` 均被 minibarrel 过滤器命中）。
- `Bulk injected 42 items`：38 个 spec + 4 个器官物品全部注册成功。
- `[WorldLoot] ... dropping 1 medicine(s)`：mod 自有的容器/尸体掉落逻辑一直在跑，
  未受官方 DropPool 频率问题影响。
- 全程无 `[Medical] ignored:` / `[MedicalRegistrar]` / `[MedicalSync]` 错误，
  ETG-c 使用、音效、拖拽均正常。

**验证**：`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`。
物品尺寸与官方 DropPool 频率需重新部署后用实机日志复核
（`localScale` 应为 1、启动报告 `consistency issues: 0`、
`LootPool injected` 的数量应远大于 4）。
