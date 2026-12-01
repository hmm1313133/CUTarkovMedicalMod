# 架构重新评估与 v0.6 重构方案

**日期**：2026-12-01  
**前提**：P0 已完成（`ae15a30`），生产代码 107 个 `.cs`、26,604 行。  
**依据**：Together 5.5.5、CUCoreLib 1.1 的反编译源码，两轮双端实机日志，以及对本 mod 源码的统计。

> 本文件替代 [DESIGN_REVIEW_2026-11-29.md](DESIGN_REVIEW_2026-11-29.md) 中 P1–P4 的方案部分。
> 上一版的问题诊断大体成立，但有几条关键前提经核实是错的（见第一节），按它推进会白做。

---

## 一、上一版方案里被证伪的前提

| 上一版的说法 | 核实结果 | 证据 |
|---|---|---|
| 改用 `CUCoreMinigames.TryStartDefinition` 就能根治 `KeyNotFoundException`，因为 `CUCoreDefinitionMinigame` 会进 Together 的类型表 | **错**。Together 在自己的 `Awake` 里扫描“当时已加载的程序集”生成类型表。BepInEx 的加载顺序是 Together → CUCoreLib → 本 mod（日志 L17 / L49 / L56），CUCoreLib 和本 mod 的程序集当时都还没加载，`CUCoreDefinitionMinigame` 一样不在表里。CUCoreLib 里也没有任何处理 `minigame_ids` 的代码 | `Together/Plugin.cs:716-719`、`MinigameMPManager.cs:892-894,967-998`；CUCoreLib 中 grep `MinigameMPManager` 为 0 |
| 把状态放进 `BodyStatus` 就能自动存档 | **只在单机成立**。联机时客机 scope 直接跳过；主机 scope 为 `Shared`，存 global/world 但**不恢复 body** | `CUCoreLib.Saving/SaveCoordinator.cs:114,125,619-629` |
| `BodyStatus` 同步加一个队友查询通道即可 | 方向对，但还要补一点：CUCoreLib 的同步是客机每秒拉一次**自己的** Body，`ClientAuthoritative=false` 时主机值覆盖客机值。没有推送，没有“所有 Body”，公开 API 里也没有 Body↔clientId 映射 | `MultiplayerPlayerStatusSync.cs:68-114`、`StatusRegistry.cs:355-366`、`MultiplayerApi.cs:1217-1314`（internal） |
| 客机 buff 显示到主机，根因是 buff 表没有按 Body 分桶 | **不完整**。真正的根因是效果控制器在主机上运行（这是对的），但控制器里直接调用 UI（`ShowBuff`、管视、提示、音效），于是画到主机的屏幕上。分桶只是事后过滤 | 见第二节第 2 条 |

上一版对“主机权威”的判断是对的，这次用 Together 源码确认了：所有机器都对所有 Body 运行 `Body.Update`，但只有主机通过 `CLIENT_HealthSync` 约每 0.91 秒下发结果，客机连自己的 Body 也会被无条件覆盖，客机没有上传生命值的通道（`Together/MedicalSync.cs:432-446,545-557`、`CharacterHealthStateSyncPacket.cs:448-531,587`、`ClientToServer_NetBodySyncPacket.cs:9-27`）。

---

## 二、现有架构的根本问题

### 1. 同一个物品回调会在多台机器上执行，代码却不区分“这次是哪种执行”

在 Together 下，一次“A 对 B 使用物品”会触发多次回调：

| 路径 | 施救者 A 的客户端 | 主机 | 其他客户端 |
|---|---|---|---|
| 肢体用（`useLimbAction`） | 先在本地跑一遍（预测） | `ForceApplyWoundItem` 再跑一遍（权威） | 不执行 |
| 整体用（`useAction`） | 先在本地跑一遍（预测） | `BetterUseItem` 再跑一遍（权威） | 收到 Relay 后再跑一遍（重放） |

出处：`Together/PlayerCamera_ApplyWoundItem_MultiplayerPatch.cs:72-101,121-169`、`Body_UseItem_MultiplayerPatch.cs:88-118,170-202`。

本 mod 只有一个判断 `IsAuthority`，于是：

- **数值效果**：只在主机执行，这部分是对的。
- **需要交互的界面**（手术菜单、器官修复小游戏）：主机也会尝试打开。主机日志 L5402、L5794、L5863、L5905 显示，客机对伤口使用多功能工具时，主机执行了 `[MultiTool] LimbAction ... authority=True`，紧接着 `StartMinigame -> currentMinigame=none`，即主机试图在**自己的屏幕**上打开本该属于客机的手术菜单，被 Together 拦截。
- **表现**（buff、管视、音效、提示）：跟着数值效果一起在主机执行，于是出现在主机的屏幕上。

Together 自己用 `last_wounditem_user` + `Util.IsBodyLocal(healer)` 区分“施救者是不是本机”（`MinigameBase_StartMinigame_MultiplayerPatch.cs:75-82`）。本 mod 在 `d8c2057` 删掉了类似的守卫，换成只看 `IsAuthority`，这就是问题 1 至 4 反复出现的结构性原因。

### 2. 模拟和表现写在同一个类里

38 个 `*ItemSystem.cs` 共 14,155 行，占全部代码的 53%。以 [SJ6ItemSystem.cs](../CUTarkovMedicalMod/Framework/SJ6ItemSystem.cs) 为例，同一个 `MonoBehaviour` 既：

- 改数值：`stamina`、`jumpSpeed`、`stimulantMultiplier`、`sicknessAmount`、技能经验；
- 又画界面：`StimBuffIndicator.ShowBuff`、`SetTunnelVision`、`AddStimulantTremor`。

全库共 173 处 UI 调用分布在 31 个文件里。只要模拟在主机上跑，这些调用就画在主机上。客机这边则靠 `MedicalEffectBridge` 从 status 里重建同一个控制器、让它在客机也跑 `Update`，结果是两份模拟并存：客机那份改的数值会被 HealthSync 冲掉，buff 倒是画对了地方。

`MedicalEffectContextPatch`、`ContextBody`、`StimBuffIndicator` 的按 Body 分桶，都是在为这个混合结构打补丁。

### 3. 同步依赖哪些字段，没有被显式建模

本 mod 修改的字段里，有的在 Together 的 HealthSync 包里，有的不在：

| 字段 | 在 HealthSync 里 | 后果 |
|---|---|---|
| `stamina` `jumpSpeed` `stimulantMultiplier` `sicknessAmount` `immunity` `maxSpeed` `brainHealth` 技能 | 是 | 主机改了会自动下发；客机改了约 1 秒后被冲掉 |
| `miscShakeIntensity`（颤抖） | 否 | 主机改了客机看不到 |
| 负重加成、器官状态、管视、buff | 否（mod 自定义） | 必须自己同步 |

现在代码里看不出哪些写入是“自动同步的”，哪些需要另外处理。

### 4. 自定义小游戏在联机下注定抛异常

`SurgeryMenuMinigame`、`OrganRepairMinigame`、`ProsthesisInstallMinigame` 都不在 Together 的类型表里（原因见第一节）。每次打开都会在 Together 的 Postfix 里抛 `KeyNotFoundException`，Postfix 后半段（记录当前小游戏、远端手部同步）被跳过。CMS、MultiTool 里的 `catch (KeyNotFoundException)` 只是吞掉异常。

### 5. 物品代码大量复制

38 个物品文件**全部**各自带一份 `ConfigureSpawnedItem`、`TryLoadIcon`、`File.ReadAllBytes` + `Sprite.Create`；35 个各带一个悬停补丁，12 个各自反射注入 moodle 图标。真正的差异只是“几个阶段、每个阶段改哪些数值、持续多久、显示什么”。改一个通用行为（比如图标尺寸）要动 38 个文件，这也是“物品变大”修了还有残留的原因。

---

## 三、结论：建议重做框架，物品逐批迁移

继续按上一版 P1–P4 改，是在错误的分层上收敛：

- P1 把状态搬进 `BodyStatus`，但模拟和表现仍在同一个类里，主机屏幕的问题不会消失；
- P3 换 `TryStartDefinition` 解决不了 `KeyNotFoundException`；
- 每一步都要改 38 个复制出来的物品文件。

建议在新分支上重写框架，按下面的分层组织，然后**逐批**把物品迁过去，不做一次性大爆炸替换。游戏数值（持续时间、加成、副作用）保持不变，只换承载方式。

### 分层

```
 输入（施救者本机）            模拟（只在主机）                表现（每台机器，只看本机）
┌──────────────────┐  请求   ┌──────────────────────────┐  复制  ┌───────────────────────────┐
│ Interaction      │ ──────▶ │ Simulation               │ ─────▶ │ Presentation              │
│ 拖放 / 手术菜单 /│ MedSync │ MedicalBodyState（纯数据）│ 1 Hz  │ 读本机 Body 的状态：      │
│ 小游戏           │         │ EffectRunner 按秒推进     │ 快照  │ buff / moodle / 管视 /    │
│ 只在施救者本机开 │         │ 写原版字段 + CCLBody 贡献 │       │ 颤抖；读 WoundView.body   │
└──────────────────┘         └──────────────────────────┘        │ 的状态画队友面板          │
          ▲                              ▲                       └───────────────────────────┘
          │                              │
   Invocation（一处判定本次回调的角色：单机 / 施救者预测 / 主机权威 / 旁观重放）
   Definition（MedicalItemSpec：物品、图标、阶段、加成、副作用、显示，全部是数据）
   TogetherCompat（唯一接触 Together 内部的地方：小游戏类型注册、施救者识别、pid 映射）
```

### 各层职责

**Definition（数据）**  
扩展 [MedicalItemSpec.cs](../CUTarkovMedicalMod/Core/MedicalItemSpec.cs)，把效果写成数据：阶段序列（延迟、持续、结束）、每阶段的数值加成（走 `CCLBody` 或原版字段）、即时变化（如患病 +25）、结束时的永久变化（如经验 -90）、显示信息（图标、颜色、文案 key）。大多数针剂都能完全用数据表达；少数特殊逻辑（Obdolbos 的随机效果、器官负担）以命名钩子的形式写成小段代码。图标、悬停文本、生成配置从数据统一派生，删除 38 份复制代码。

**Invocation（回调角色）**  
在一个地方判定当前回调属于哪种执行：

| 角色 | 判定 | 允许做的事 |
|---|---|---|
| 单机 | 未联机 | 全部 |
| 施救者预测 | 联机、非主机、施救者是本机 | 打开界面、播音效；**不改数值** |
| 主机权威 | 主机 | 改数值；施救者是主机本人时也可开界面 |
| 旁观重放 | 联机、非主机、施救者不是本机 | 什么都不做 |

施救者识别用 Together 的公开静态字段 `last_wounditem_user`（肢体用）和 UseItem 的调用上下文（整体用），统一放在 TogetherCompat。所有 `useAction` / `useLimbAction` 都先过这一层，再分派到 Interaction 或 Simulation。

**Simulation（只在主机）**  
- `MedicalBodyState`：纯数据（活动效果实例及剩余秒数、器官负担与完整度、颤抖、管视、负重加成）。所有计时用“剩余秒数”，不用 `Time.time`，存档后仍然有效。
- `EffectRunner`：每个 Body 一个，只在主机推进，按秒更新状态并写入原版字段 / `CCLBody` 贡献。
- 修改 HealthSync 覆盖的字段后调用 Together 的 `ForceHealth` 立即下发；不覆盖的字段由下面的复制层负责。
- 不调用任何 UI。

**Replication（主机 → 所有客户端）**  
主机每秒广播一次所有玩家 Body 的精简状态快照（只发变化的 Body），客户端缓存到“pid → 状态”。这样：

- 每个客户端都拿得到自己和队友的状态，一套机制同时解决 buff 显示和队友面板；
- 不依赖 CUCoreLib 只拉自己 Body 的同步，也不需要额外的查询通道；
- `MedicalBodyState` 标为 `ClientAuthoritative=true`，避免和 CUCoreLib 的拉取重复，仍保留单机存档。

**Presentation（每台机器，只读）**  
- buff / moodle：读 `PlayerCamera.main.body` 的状态，用 `MoodleRegistry.RegisterBody`（它本来就只作用于本机 Body）。
- 管视、颤抖：本机屏幕效果，从本机 Body 的状态推导。
- 队友面板：读 `WoundView.body` 对应的状态。

删除 `StimBuffIndicator` 静态表、`ContextBody`、`MedicalEffectContextPatch`、`MedicalEffectBridge` 的客户端重建、反射注入 moodle 图标。

**Interaction（施救者本机）**  
手术菜单、器官修复、假肢安装只在“施救者预测”或“单机 / 主机本人施救”时打开。小游戏结束后把结果作为请求发给主机（`MedicalSync`），主机校验后写入 Simulation。主机看到的永远是请求，不会再试图在自己屏幕上开界面。

**TogetherCompat（唯一接触 Together 内部的地方）**  
- 小游戏类型注册：本 mod 加载后，把自己的 `Minigame` 子类按完整类名排序，追加到 Together 的 `minigame_ids` 末尾。两端 mod 版本相同则编号一致；启动时打印注册结果，删除所有 `catch (KeyNotFoundException)`。
- 施救者识别：读取 `last_wounditem_user`。
- pid ↔ Body 映射：CUCoreLib 没有公开替代，保留对 `BodyToPlayerDict` / `GetPersistentId` 的反射，但只存在于这一个文件。
- 启动时检查 Together 版本，不匹配就记录警告并降级为“仅主机执行、不开跨体界面”。

---

## 四、迁移步骤

每一步结束都要满足：构建 0 错误 0 警告、测试全绿、单机可玩；联机相关步骤还需要一份双端日志。

| 步骤 | 内容 | 完成标准 |
|---|---|---|
| **R0 骨架** | 新分支。写 Invocation、TogetherCompat、`MedicalBodyState`、EffectRunner、复制层、表现层的最小实现；先把结构性断言写成测试（红灯） | 断言就位：模拟层不得调用 UI；只有 TogetherCompat 可以引用 Together 类型名；物品文件不得自带图标加载 |
| **R1 试点** | 用 SJ6 跑通全链路：数据定义 → 主机推进 → 复制 → 本机 buff / 管视 | 单机与联机都正确；客机打针，buff 只出现在客机；主机日志没有 UI 调用 |
| **R2 针剂批量迁移** | 约 25 个“阶段 + 加成”型针剂改为纯数据 | 每迁一个，删除对应的 `*ItemSystem.cs`；数值与原文件常量逐项比对（可写成测试） |
| **R3 套件与手术** | CMS、MultiTool、器官修复、假肢接入 Interaction 层；小游戏类型注册 | 联机日志中 `KeyNotFound` 为 0；客机能对主机做器官手术；主机不再尝试开界面 |
| **R4 收尾** | 特殊物品（Obdolbos、Ibuprofen 等）改为钩子；删除旧框架文件 | 旧的 `StimBuffIndicator`、`MedicalEffectBridge`、`MedicalEffectContextPatch`、38 份图标代码全部删除 |

粗略估计重构后约 9,000–11,000 行（现在 26,604 行），主要来自删除复制代码。这是估算，以 R2 完成后的实际数字为准。

---

## 五、需要确认的事项

> **2026-12-01 已确认**：直接重写框架；数值不变；存档先调研 QoL Unknown；接受绑定 Together 私有字段。
> 执行方案见 [REWRITE_PLAN_V0.6.md](REWRITE_PLAN_V0.6.md)。

1. **重构方式**：在新分支重写框架并逐批迁移（推荐），还是继续在现有结构上按上一版 P1–P4 改。
2. **数值保持不变**：迁移只换承载方式，不调平衡。如果有想顺便调整的物品，需要单独列出。
3. **联机存档**：CUCoreLib 在联机时不恢复玩家 Body 的状态，所以联机存档后，进行中的针剂效果和器官负担会丢失。可以接受（与之前“效果可丢”一致），或者需要我额外做主机侧存档。
4. **Together 版本绑定**：小游戏类型注册要写 Together 的私有字段，Together 升级后可能失效。方案里会在版本不匹配时降级，但需要你知情。

---

## 六、本轮状态

只新增本文档，未修改生产代码。分支 `refactor/v0.5.0-cucorelib1.1` 当前为 `ae15a30`，构建 0 错误 0 警告，测试 44 条全绿。
