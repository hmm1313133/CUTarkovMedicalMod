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

> 后续双端日志复核（见下方「修订记录 B」）确认：三项修复均已生效
> （`consistency issues: 0`、item 级 `localScale=(1.00, 1.00, 1.00)`、
> `spawn frequency path: fractional-api`）。
> **`LootPool injected 4` 是小数频率的正常表现**，不是失败证据：
> 38 个 spec 的概率是 0.35 / 0.5 / 0.6（多数 roll 不命中），
> 只有 4 个器官物品沿用默认频率 1 会稳定注入。上面「应远大于 4」的预期作废。

---

## 修订记录 B：联机双端日志驱动修复

用户提供两份联机日志（约 730KB）：

| 文件 | 行数 | 角色 | 本机玩家 |
|------|------|------|----------|
| `LogOutput.log` | 1544 | **客户端（用户）** | `yxmaos2349` |
| `LogOutput (1).log` | 4362 | **主机（队友）** | `Lan` |

判定依据：客户端日志有 `### STARTING GAME (RECEIVED ANNOUNCEMENT FROM SERVER) ###`、
`CLIENT: Waiting at WorldPlacePlayer...`、`Client receiver: SetBlock`；
主机日志有 `Start Host clicked!`、`side=host` ×109、
`SERVER: Received WorldPlacePlayer from PLR(... yxmaos2349)`。

**读取策略**：文件过大不适合整份读入上下文。用两个子代理各啃一份做定向 grep，
主代理并行用精确正则抓关键行并交叉验证，最后合并结论；UI 诊断日志
（WoundView 肢体 dump、`[skin] species-sync`）用去重统计而非逐行读取。

### 上一轮修复的复核结果

两端启动报告均为 `consistency issues: 0`、93 补丁 0 失败；
item 级 `localScale` 只有 `(1.00, 1.00, 1.00)`（主机日志 L1992/L2033）；
主机日志 L1146 `[Loot] spawn frequency path: fractional-api`。
→ `SpriteScale`、`FractionalSpawnFrequency`、`goldenstar` 三项修复**均已部署生效**。

### 新报问题 1：仍有部分物品特别大

- `transform.localScale` 已正常，放大来自**图标像素尺寸不统一**：
  多数图标 16×16（8 PPU → 2 世界单位），但
  `grizzlykit_icon.png` **64×64** → 8 单位、`multitool.png` **59×22** → 7.4 单位、
  `cms.png` **32×16** → 4 单位、`Tigzresq.png` / `salewa_icon.png` 16×29 / 16×28。
  旧版 `AdjustIconToWorldSize` 会按模板尺寸归一化，重构时被删掉了。
- **修复**：[MedicalAssets.cs](CUTarkovMedicalMod/Core/MedicalAssets.cs) 新增
  `ResolveIconPpu()`，读 PNG IHDR 宽高，按
  `PPU = 8 × max(w,h) / 16` 反算，把所有图标统一到约 2 个世界单位。
  非 PNG（webp）保持官方默认 8 PPU。
- 日志里的 `No item icon was found` ×219 / `Icon is null ... falling back to base prefab sprite` ×12
  全是**武器模组**物品，与医疗模组无关；若看到的是枪械/弹药盒偏大，需到 WeaponMod 侧处理。

### 新报问题 2：手术包跨体治疗失效 / 健康面板显示自己

日志证据链：

- 客户端（L1022/L1027/L1406/L1452）：
  `[MultiTool] LimbAction ... mp=True localHealer=False` →
  `[MultiTool] skip surgery menu: not local healer.`（共 4 次，一次都没打开菜单）。
- 主机（L3521/L3620/L3637/L3651）：`[SurgeryMenu] Start ok`、5 张手术贴图加载成功，
  随后 L3528 等 4 次
  `[MultiTool] Failed to open surgery menu: The given key 'CUTarkovMedicalMod.Framework.SurgeryMenuMinigame' was not present in the dictionary.`
- 全程**没有任何 `[MedicalSync]` 业务报文 / pid / Submit / reject**，说明请求根本没走到同步阶段，
  不是「目标 body 解析不到」。
- 健康面板：`WoundDropFallback` 固定用 `PlayerCamera.main.body`（本地玩家）取
  `limbs[target]`，跨体治疗时拿到的是自己的肢体；`GroundMedicalUsePatch` 也固定对
  `__instance.body` 调用 `UseItem`，拖到队友身上却用给自己。

**修复（5 项）**：

1. [WoundDropFallback.cs](CUTarkovMedicalMod/Framework/WoundDropFallback.cs)：
   `body` 优先取 `view.body`（伤口视图实际展示的 body），不再固定本地玩家。
2. [GroundMedicalUsePatch.cs](CUTarkovMedicalMod/Framework/GroundMedicalUsePatch.cs)：
   从 `Physics2D.OverlapPoint` 命中的 Body/Limb 解析目标 body，再调用 `UseItem`。
3. [CmsKitItemSystem.cs](CUTarkovMedicalMod/Framework/CmsKitItemSystem.cs) /
   [MultiToolItemSystem.cs](CUTarkovMedicalMod/Framework/MultiToolItemSystem.cs)：
   移除旧 `if (mp && !localHealer) return;` 守卫。该守卫依赖 Together 私有字段
   `last_wounditem_user` 反射，在 5.5.5 下客户端恒为 False，导致客户端永远打不开菜单；
   新架构是「主机唯一权威 + 客户端发意图」，菜单在调用端打开，结算统一走 `MedicalSync`。
4. 同上两个文件：`StartMinigame` 增加 `KeyNotFoundException` 兜底 ——
   `Start()` 已执行且 `currentMinigame` 已设置时说明 UI 实际已创建，不视为失败；
   同时把日志从 `ex.Message` 改为完整 `ex`（含堆栈），下一轮日志即可定位
   这个按自定义 Minigame 类型名查字典的第三方补丁。
5. [HasTagNullSafetyPatch.cs](CUTarkovMedicalMod/Framework/HasTagNullSafetyPatch.cs)：
   从「每 60 帧」节流改为按 ItemInfo 名称去重（原日志中同一条 Warning 刷了 **646** 次，
   来源是 WeaponMod 的 keycard 未调用 `SetTags()`，不是本模组缺陷）。

### 环境 / 第三方问题（部署侧处理，非本模组代码）

| 现象 | 说明 |
|------|------|
| 两份 `CUCoreLib.dll` 并存 | 两端都有 `Skipping [CUCoreLib 1.1] because a newer version exists`，请只留一份 |
| `Skipping CUCoreLib save-provider persistence ...` | 主机 L1729；多人局效果不落盘，靠 `StatusRegistry` 同步 |
| `autoupdater_patcher` 重复 key、`Wearable.CreateSprites` 找不到、`MovementCourse_Start` patch 失败 | 其它 mod / 游戏 v1.0.2 适配问题 |
| `Client receiver: SetBlock (55)` ×14 + `IndexOutOfRange`、`CUCoreLib multiplayer bridge failed to send` ×5 | 客户端断开/会话关闭后 Together 与 CUCoreLib 仍在收发包，属时序问题 |
| 主机路径 `F:\...\Casualties Unknown Demo\...`、客户端另一台机器 | 两端安装路径不同，重新构建后需分别复制 DLL/资源 |
| `[HasTag]` ×646、`No item icon` ×219、`species-sync-skip` ×346 | 刷屏，本轮已对本模组的 `[HasTag]` 去重；其余属其它 mod |

### 待实机复核

- 物品尺寸（尤其 grizzlykit / multitool / cms）是否恢复正常；
- 两端能否打开手术菜单、健康面板是否显示**目标**玩家；
- `KeyNotFound` 的完整堆栈（本轮已加日志），用于定位第三方补丁根因；
- 若两端都打开菜单，确认 `MedicalSync` 不会重复结算（新架构下结算由主机权威执行）。

**验证**：`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`。

---

## 修订记录 C：全库同类问题盘查 + 本地测试用例库

**触发**：确认「手术包跨体治疗是程序写错了」之后，用户要求盘查全库是否还有同类问题，
并写一个可推送的本地测试库。完整报告见 [docs/AUDIT_2026-11-28.md](docs/AUDIT_2026-11-28.md)。

**方法**：3 个只读子代理分块审计（跨体 body / 旧版适配残留 / 同步与状态一致性），
主代理交叉验证关键行，对照 `.devtools/api/*.api.txt` 与 5.5.5 / v1.0.2 反编译源码。
共扫描 111~114 个 `.cs`。

### 结论：不是孤例，同一根因还有 6 条链路

1. **pid 与 limbs 索引必须来自同一个 body** —— 服务器 handler 用 `payload["pid"]`
   反查 body 后取 `body.limbs[limbIndex]`，取错就「装到治疗者身上」或「静默丢弃」；
2. **权威判定只能有一个源** —— `MedicalExecution.IsAuthority`（CUCoreLib `MultiplayerApi`）。
   旧的 `IsLocalHealer()`（反射 Together `last_wounditem_user`）、
   `IsMultiplayerRunning/Server()`（反射 `Together.Net`）、
   `KrokMpHelper.IsMultiplayer && !MedicalAuthorityService.IsAuthority` 都是第二、第三套口径。

### 已修复 8 项

| # | 文件 | 修复 |
|---|------|------|
| 1 | `Framework/OrganDoseSync.cs` | 删除 `if (localBody != body) return;`（跨体给药被静默丢弃），pid 改 `GetPidForBody(body)`，未解析时告警 |
| 2 | `Framework/ProsthesisInstallSync.cs` | `GetLocalPid()` → `GetPidForBody(parent.body)`，修复跨体装假肢装错人 |
| 3 | `Framework/ProsthesisInstallBridge.cs` | 删除坏反射 `IsLocalHealer()` 与两处守卫，改 `!MedicalExecution.IsAuthority` 分流 |
| 4 | 同上 | `IsMultiplayerRunning/Server` 改用官方 `MultiplayerApi`，消除双权威源；全库不再有 `asm.GetType("Together.` |
| 5 | `Framework/LimbSurgery.cs` | `PerformOnTarget` 统一 host-authoritative；客户端 pid 未解析时禁止本地结算 |
| 6 | `Framework/OrganRepairMinigame.cs` | `IsClientSide` / `ApplyProcedure` / 注射结算三处统一 `MedicalExecution.IsAuthority` |
| 7 | `Framework/WoundDropFallback.cs` | 诊断 patch 改读 `__instance.body`，不再打印自己的 limbs |
| 8 | `CmsKitItemSystem.cs` / `MultiToolItemSystem.cs` | 移除残留的 `IsLocalHealer()` 诊断调用，改记 `authority=` |

**附带修正**：

- **`KeyNotFoundException` 根因更正**：不是第三方补丁，是 **Together 5.5.5 自身**
  `MinigameMPManager.GetMinigameTypeId(Type)` 用 `TwoWayDictionary<Type,byte>` 索引自定义
  Minigame 类型（Awake 时生成快照），未列入快照即抛异常。两个文件的兜底注释已改正；
  根治方向是改走 CUCoreLib `CUCoreMinigames.TryStartDefinition` 或注册自定义类型。
- **Harmony 目标核对**：50+ 个补丁目标与签名**全部匹配 v1.0.2**；
  `patch-targets-check.txt` 的 `canTakeNap missingMethod` 是把 `PROP` 当 `METHOD` 的过期误报。
- `OrganBurdenRules` / `ProstheticGuard` 两处空 catch 补 `LogDebug`，全库不再有空 catch。
- 抽出两个不依赖引擎的纯逻辑类供测试直接编译：
  `Core/MedicalIconSizing.cs`（PNG IHDR → PPU，新增 IHDR 标记校验）与
  `Core/MedicalLootMath.cs`（小数频率，新增 NaN/Infinity → 0 防护，避免被
  `ValidateSpawnFrequency` 拒绝）。

### 未修项（详见审计报告第三节）

`SyncEnvelope.session/revision` 未消费（无网络幂等）、客户端恢复的控制器反过来改世界状态、
`Submit` 失败回落本地 handler、主机读档后不重建控制器、存档 provider 未注册、
一整套旧框架死代码（约 1500 行）、30+ ItemSystem 的图标/Moodle 双轨、
`StimBuffIndicator.ContextBody` 恒 null、UI 层跨体显示等。
这些涉及联机时序 / 双端触发 / 大段删除，静态无法验证，**需下一轮实机日志再动**，
本轮只登记不猜改。

### 本地测试用例库

新增 [tests/README.md](tests/README.md) 与
`tests/CUTarkovMedicalMod.Tests/`（net8.0 控制台 runner，零 NuGet 包）：

- 9 条纯逻辑测试通过 csproj `<Compile Link>` **直接编译主项目源码**；
- 22 条源码静态规则覆盖协议、图标、频率、跨体 body 与权威判定；
- 先以 **10 FAIL 红灯**记录待修项，修完转 **31 PASS 全绿**，每条规则对应一次真实故障。

```powershell
dotnet run --project tests/CUTarkovMedicalMod.Tests/CUTarkovMedicalMod.Tests.csproj -c Release
```

**验证**：`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`；
测试 `31 passed, 0 failed`。

---

## 修订记录 D：联机 buff 显示串端（实机反馈）

**现象**：客机打针，主机右下角显示客机的 buff。

**根因**：[docs/AUDIT_2026-11-28.md](docs/AUDIT_2026-11-28.md) 第三节 B 里
`StimBuffIndicator` 依赖 `[ThreadStatic] MedicalAuthorityService.ContextBody` 按 body 分桶，
但 v0.5 重构删掉了旧版注入上下文的 `TargetMethods()` patch、保留了变量 → **恒 null**
→ 所有 body 的 `ShowBuff` / `ShowOneTimeEffect` / `HideBuff` 都写进同一个静态 `LocalBuffs`。
host-authoritative 下主机会为客机 body 运行效果控制器，`AddBuffs()` 又无条件遍历
`LocalBuffs` 交给 `MoodleRegistry.AddMoodle`（反编译确认 queued moodle 不按 body 过滤）
→ 客机的 buff 出现在主机 UI。

**修复**（集中在显示/上下文层，未改动 191 处 `ShowBuff` 等调用点）：

- 新增 `Framework/MedicalEffectContextPatch.cs`：两个 `TargetMethods()` Harmony patch ——
  控制器消息方法（`Awake/OnEnable/Update/LateUpdate/FixedUpdate/OnDisable/OnDestroy/
  ActivateOrRefresh`）从 `GetComponentInParent<Body>()` 取 body；`[MedicalUse]` 静态入口
  从 `Body`/`Limb` 参数取 body；Prefix 保存、Finalizer 恢复，支持嵌套调用。
- `Framework/StimBuffIndicator.cs`：`AddBuffs()` 改用
  `EntriesFor(PlayerCamera.main?.body)` —— 只合并 `LocalBuffs` 与 `BodyBuffs[localBody]`，
  远程 body 的桶**永远不进 UI**；同名 key 去重，避免重复 `AddMoodle`。

**待实机确认**：修复依赖 Harmony `TargetMethods()` patch 在运行时生效（看启动补丁报告）；
若仍串，下一步改为完全状态驱动 —— 只从本地 Body 的
`MedicalEffectStatus.Controllers`（CUCoreLib 已同步）生成 moodle，彻底丢弃静态字典。

**验证**：`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`；
测试新增 3 条 buff 规则，共 `34 passed, 0 failed`。

---

## 修订记录 E：双端日志驱动的第二轮联机修复

**日志**：`LogOutput.log` 5671 行 = **客机**（yxmaos2349），`LogOutput2.log` 8365 行 = **主机**（Lan）。
两个只读子代理分块定向检索 + 主代理关键行交叉验证，并对照 Together 5.5.5 反编译源码。
两端启动报告均为 `93 installed, 0 failed` / `42 specs, 38 registered` / `consistency issues: 0`。

### 四个问题的定位

| # | 现象 | 结论 |
|---|------|------|
| 1 | 肝/肾手术小游戏无法触发 | 客机 34 次打开的是 `SurgeryMenuMinigame`，**从未启动 `OrganRepairMinigame`**（0 条 `[SurgeryCost] inject`、0 条 Organ 模式序列）。两层原因：① 客机的 `OrganFunctionState` 是本地 MonoBehaviour，器官负担只在权威端结算，客户端恒 100/100 → `PickOrgan` 命中 `not_failing` 直接返回；② `LaunchNextFrame` 只等 1 帧、`currentMinigame != null` 就静默 `yield break`。另外 33 条拖放目标里 32 条 `abdomen=False`，器官按钮本就只对腹部开放 |
| 2 | 客机无法对主机使用 AED 等 | AED **不是本 mod 物品**（全库 0 命中），主体在 Together `AEDMinigame_Update_MultiplayerPatch`；主机日志 0 条 AED 的 `serverdeny`，客机拖放时 `view=False`（伤口视图没打开）。本 mod 侧关联点是 radial NPE（L5107）与 11 个 `ConfigureSpawnedItem` 把 `Stats.usable=false` |
| 3 | 物品捡起/丢出、主客机不同步 | `SERVER DENY: RequestUseItem ... res: renal_surgery` ×2（主机 L7340/L7345）。反编译 `Body_UseItem_MultiplayerPatch.cs:92` 校验 `(Stats.usable || Stats.wearable)`，手术药注册成 `usable=false` → 被服务器拒绝。另有 `[DragStart] parent=SyncInfo(item, ..., res: trashbag)` ×7、`[DragStart] none` ×35、`release null` ×40，属 Together 网络对象层 |
| 4 | 对自己用器官衰竭治疗到注射环节直接退出 | 客机 `[OrganRepair]` 12 行**全部是 Bleed / Fracture 模式**（`handRect` 10 + `bone layout` 2），0 条 `[SurgeryCost] inject` / `SyringeMinigame` / `EndMinigame` → 这次日志**根本没有进入 Organ 模式的注射阶段**，与问题 1 同源：器官按钮没放行。源码仍有 6 个静默 `yield break`（槽位占用、缺药、未注射、未打满、无法回到缝合），一并加固 |

### 已修复（6 项）

1. `Framework/OrganSupportItems.cs`：手术药 `usable=true` + 空 `useAction`，消除 Together `RequestUseItem` 的 DENY。
2. `Framework/SurgeryMenuMinigame.cs`：客户端（`!MedicalExecution.IsAuthority`）跳过不可信的本地器官衰竭判定，直接给肝/肾选择；衰竭与否由 `OrganRepairSync` 的服务器 handler 裁决。`LaunchNextFrame` 改为最多等 30 帧并给退出点加日志。
3. `Framework/OrganRepairMinigame.cs`：`RunVanillaInjection` 同样加等待窗口，静默退出点全部补日志。
4. `Framework/GroundMedicalUsePatch.cs`：radial 异常日志从 `ex.Message` 改为完整 `ex`（含堆栈），定位 L5107 的 NPE。
5. `Core/MedicalDiagnostics.cs`：启动报告新增 `context patches: N (...)`，可直接判断某个补丁类是否随 DLL 部署。
6. 测试库新增 5 条静态规则（共 39 条）。

### 重要：部署版本存疑

当前分支源码有 **95** 个 `[HarmonyPatch]` 类（修订记录 D 新增 2 个），而两端日志都是 **93 installed, 0 failed**，与 1bc88f8 之前的基线一致 → **本次日志对应的 DLL 很可能不是 1bc88f8**，D 的 buff 上下文修复尚未实机验证。新增的 `context patches:` 日志就是为了下一轮直接确认。

### 未修 / 需实机确认

- 11 个 `*ItemSystem.ConfigureSpawnedItem` 仍写 `Stats.usable = false`（AI-2/AFAK/CMS/Grizzly/金星/夹板/H2O2/IFAK/MultiTool/Tigzresq/凡士林）。这是「仅肢体可用」的刻意设计，走 Together `ApplyWoundItem` 路径（本次日志未见相应 DENY），但与 `RequestUseItem` 的 `Stats.usable` 校验口径不一致；是否统一放开需实机验证物品栏误用风险，本轮不动。
- 客机对主机使用时 `view=False`（伤口视图没打开）属 Together UI 前提，需确认是否先打开了队友健康面板。
- `SyncInfo(..., res: trashbag)` 资源标识错配、`[DragStart] none` / `release null`、AED 的 `serverdeny` 均在 Together 网络对象层，本 mod 无法直接修。
- 器官状态的**根本解法**是把 `OrganFunctionState` 迁到 `BodyStatus`（CUCoreLib StatusRegistry 自动同步），本轮只做了客户端跳过校验的兜底。

**验证**：`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`；测试 `39 passed, 0 failed`。

---

## 设计复盘（2026-11-29，非代码变更）

用户指出前五轮都是「日志报一个、补一个」的 hotfix，要求先判断是代码 bug 还是设计问题，
再制定系统性方案并评估同类问题。三个只读子代理分头评估（状态层 / 上下文交互层 / 官方机制对照），
主代理做全库模式扫描与交叉验证。

**结论**：绝大多数不是孤立代码 bug。v0.5 只把「物品注册」和「效果控制器状态」迁到了
CUCoreLib 官方 API，**状态、显示、minigame、图标、存档、掉落六层仍在自建轨道上**，
新旧两套并存，每次跨体 / 联机场景都在边界上出错。全库 113 个 `.cs`、
96 个 `[HarmonyPatch]`；`MoodleRegistry.RegisterBody<` 与 `CUCoreMinigames` **均 0 命中**。

四个根本缺口：

1. per-body 状态只有 1 个 `BodyStatus`，其余 5 套自建容器既不同步也不存档，
   `OrganFunctionState.Get()` 还会用 `AddComponent` 凭空造默认 100/100；
2. 没有 `MedicalContext`，目标 Body 被约 70 处 / 30 文件独立解析，4 份 `GetPidForBody` 逐字重复；
3. 显示不绑定 Body（静态 buff 字典 + `[ThreadStatic]` 补丁注入）、minigame 自建生命周期
   （21 处 `EndMinigame` + 协程轮询）撞 Together 的静态类型快照；
4. 物品定义「一源三轨」：11 处运行时改写 `Stats.usable`、43 文件自建图标。

**方案**：四层收敛 —— L1 `MedicalBodyState : BodyStatus`、L2 `MedicalContext` +
`Submit(ctx,data)`、L3 `MoodleRegistry.RegisterBody<T>` + `CUCoreMinigames.TryStartDefinition`、
L4 单一 `MedicalItemSpec` → 官方 `ItemRegistry`。分期 P0 冻结清障 → P1 状态收敛 →
P2 上下文统一 → P3 minigame/图标官方化 → P4 定义层统一，每期用**结构性断言**验收
而不是再补一条 bug 断言。预计删除 3000+ 行、文件 113 → ~60、patch 96 → ~15。

**关键前提**：CUCoreLib 的 `MultiplayerPlayerStatusSync` 只同步「每个客机自己的 Body」，
跨体查看队友健康面板必须补一条只读 `state.query` 通道，否则 P1 之后问题 1 仍在。

另有「代码 bug / 设计问题 / 第三方」三类清单与全库同类问题分布，
详见 [docs/DESIGN_REVIEW_2026-11-29.md](docs/DESIGN_REVIEW_2026-11-29.md)。

**本轮未修改任何生产代码**；构建 `0 Error / 0 Warning`、测试 `39 passed, 0 failed`。

---

## 修订记录 F：P0 冻结与清障（零风险，行为不变）

依据 [docs/DESIGN_REVIEW_2026-11-29.md](docs/DESIGN_REVIEW_2026-11-29.md) 的 P0，
**只做删除与等价替换，不改任何玩法逻辑**。

### 改动

1. **删除 7 个文件（约 1617 行，全库核实 0 外部调用）**：
   `Framework/MedicalFramework.cs`(640) / `MedicalContentStore.cs`(247) /
   `MedicalDebugHotkeys.cs`(47) / `MedicalInjectionBridge.cs`(663) /
   `MedicalCompat.cs`(22) / `HoverDescriptionHelper.cs`(18) /
   `Integration/OrganFunctionSaveProvider.cs`(20)。
   - `MedicalInjectionBridge.cs` 里唯一看起来像活代码的 `MedicalSpawnHooks`，
     经核实其字段与 `WorldGeneration.Start` patch **全库无读取方**（只设置一个没人读的 bool），
     故整文件可删，不需要按评估报告的保守建议先迁移。
   - **`MedicalGrantRequest` 是活类型**（约 88 处引用），定义在已删的 `MedicalFramework.cs` 里，
     按 P0 原则迁到独立的 `Framework/MedicalGrantRequest.cs`，避免误删活代码。
2. **删 32 处空调用**：`HoverDescriptionHelper.StripEffectsWhenNotExpanded` 方法体为空，
   各 Hover Postfix 里删一行，保留 `__result.Item1 = ...` 的真实逻辑。
3. **删空门面 / 空壳**：`ItemI18nRegistry` 两个空 `Register` + 无调用的 `CaptureItemInfo`、
   `MedAudioCache.CachedCount` / `BeginPreload`（`Get` 保留，转发官方 AssetLoader）、
   `KrokMpHelper.ForceAuthoritativeUse`（可绕过权威守卫且全库无赋值）、
   `EffectSyncNetwork` 8 个 no-op（保留 `FindBodyByPid` / `GetLocalPlayerPidPublic`）、
   `MedicalAuthorityService` 的 `TunnelViews` / `SetTunnel` / `ClearTunnel` / `Ready` /
   每帧 `Tick`（原来每帧 `new List<Body>` 清理死字典）。
4. **等价替换**：`ObdolbosItemSystem` 的 `CoroutineRunner.Run` → `CUCoreUtils.StartCoroutine`、
   `HasLocalBrainAuthority` → `MedicalExecution.IsAuthority`、删两个空调用；
   `KrokMpHelper.ShouldApplyUseEffect` 直调 `MedicalExecution`。
5. **部署可观测性**：`MedicalDiagnostics.ReportStartup` 新增 DLL 的 SHA256 前 4 字节指纹与
   UTC 编译时间（`assembly : CUTarkovMedicalMod.dll sha256:xxxxxxxx built=...`）。
   两端日志直接比对这一行即可确认是否同一份 DLL，不再靠「93 vs 95 installed」间接推断。
6. **测试库升级为结构性断言**：新增 5 条 P0 规则（死文件不存在、活类型保留、
   空符号全库为 0、每帧 tick 移除、DLL 指纹存在），共 **44 条**。
   这是从「防某个 bug 回归」转向「防设计退化」的第一步。

### 验收

`dotnet build -c Release -t:Rebuild` → `0 Error(s) / 0 Warning(s)`；
`dotnet run --project tests/...` → `44 passed, 0 failed`；
diff 审查：`49 files changed, +88 / -1766`，32 个 ItemSystem 各只删 1 行，无编码/换行异常。
`PatchAllIsolated`、`ClientAuthoritative=false`、`ver=3` 与旧档策略均未改动。

### 仍需实机确认

P0 是纯删除，理论上行为不变，但请在新 DLL 部署后确认：
物品发放/世界掉落正常（`MedicalGrantRequest` 迁移）、针剂音效正常（`MedAudioCache.Get`）、
Obdolbos 脑损伤后续日志正常、启动报告出现 `assembly : ... sha256:...`。
**P1（状态收敛）未开始**，需要这份新 DLL 的双端日志作为基线。
