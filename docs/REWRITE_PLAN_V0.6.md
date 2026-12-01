# v0.6 框架重写执行方案

**日期**：2026-12-01
**状态**：R0–R4 代码完成，待双端日志
**依据**：[ARCHITECTURE_V2.md](ARCHITECTURE_V2.md)（问题诊断与分层设计）
**起点**：`refactor/v0.5.0-cucorelib1.1` @ `e18b503`，107 个 `.cs`、26,604 行，构建 0 错误 0 警告，测试 44 条全绿

本文件记录已确认的决定、目标结构、每一步的交付物和完成标准。实施过程中如果发现与本文件不符的事实，先改本文件再改代码。

---

## 一、已确认的决定

| # | 问题 | 决定 |
|---|---|---|
| 1 | 重构方式 | 直接重写框架，在新分支上进行，物品逐批迁移 |
| 2 | 游戏数值 | 保持不变。持续时间、加成、副作用、概率全部照搬现有常量 |
| 3 | 联机存档 | 先调研 QoL Unknown 的存档机制再定方案（见第五节） |
| 4 | 绑定 Together 私有字段 | 可以接受。版本不匹配时降级运行，不崩溃 |

沿用之前的约束：旧档只要求不崩溃，效果可以丢失；保留 `PatchAllIsolated`；`Plugin.ModGuid` 不变。

---

## 二、分层

```
Definition    物品与效果的数据定义（所有端）
Invocation    判定本次回调的角色（所有端）
Interaction   手术菜单、小游戏（只在施救者本机）
Simulation    推进效果、修改数值（只在主机）
Replication   主机把所有玩家的医疗状态广播给客户端
Presentation  buff、moodle、管视、颤抖、队友面板（每台机器只读）
TogetherCompat  唯一接触 Together 内部的地方
```

### 回调角色

| 角色 | 判定条件 | 允许 |
|---|---|---|
| `Solo` | 未联机 | 全部 |
| `HealerPredict` | 联机、本机不是主机、施救者是本机 | 打开界面、播音效；不改数值 |
| `Authority` | 本机是主机 | 改数值；施救者是主机本人时也可以开界面 |
| `Replay` | 联机、本机不是主机、施救者不是本机 | 什么都不做 |

例外（R4 复核后补充）：Together 需要主机侧回调的小游戏（目前只有绷带急救包），主机为客户端执行时也调用 `StartMinigame`，
让 Together 记下回调；主机屏幕不会打开。判定在 `InvocationRules.StartsMinigame`。

施救者识别：肢体用读 Together 的 `PlayerCamera_ApplyWoundItem_MultiplayerPatch.last_wounditem_user`；整体用在 `Body.UseItem` / `UseItemInHand` 的调用上下文里记录。两种都只在 TogetherCompat 里实现。

### 同步字段分类

修改原版字段前要知道它会不会被 Together 自动下发（依据 `Together/CharacterHealthStateSyncPacket.cs:448-531`）：

| 类别 | 字段 | 处理 |
|---|---|---|
| HealthSync 已覆盖 | `stamina` `jumpSpeed` `stimulantMultiplier` `sicknessAmount` `immunity` `maxSpeed` `moveForce` `brainHealth` 技能、肢体生命值 | 主机写入后调用 Together 的 `ForceHealth` 立即下发 |
| 未覆盖的原版字段 | `miscShakeIntensity` 等 | 写入 `MedicalBodyState`，由 Replication 下发，客户端在 Presentation 层应用 |
| mod 自定义 | 效果实例、器官、管视、负重加成 | 只存在 `MedicalBodyState`，由 Replication 下发 |

R0 时把这张表写成代码里的常量清单，并用测试检查所有原版字段写入都属于其中一类。

---

## 三、目标目录结构

新代码放在新目录下。旧代码在迁移完成前保留在原位置，R4 统一删除。

```
CUTarkovMedicalMod/
  Plugin.cs
  Core/                         保留：Config、Localization、Assets、Diagnostics、Registrar、ItemSpec
  Runtime/
    Invocation/   MedicalInvocation.cs      回调角色判定与分派
    Simulation/   MedicalBodyState.cs       纯数据状态（BodyStatus）
                  EffectRunner.cs           主机按秒推进
                  EffectDefinition.cs       阶段、加成、即时/结束变化
                  FieldWrites.cs            原版字段写入 + ForceHealth
    Replication/  StateReplicator.cs        主机广播 / 客户端缓存（pid → 状态）
    Presentation/ BuffPresenter.cs          RegisterBody moodle
                  ScreenEffects.cs          管视、颤抖
                  TeammatePanel.cs          WoundView.body 的器官/效果显示
    Interaction/  SurgeryFlow.cs            菜单与小游戏的打开、结果提交
    Compat/       TogetherCompat.cs         类型注册、施救者识别、pid 映射、版本检查
  Content/
    Effects/      *.cs                      每个物品一份数据定义；特殊逻辑以命名钩子实现
  Framework/      旧代码，逐步删除
```

---

## 四、步骤

每一步结束都要满足：Release 构建 0 错误 0 警告、测试全绿、提交并推送。标注"需双端日志"的步骤，完成后列出实机验证清单。

### R0 骨架与结构性断言

交付：
- 新分支 `rewrite/v0.6`。
- `Runtime/` 下各层的最小实现：`MedicalInvocation`、`TogetherCompat`、`MedicalBodyState`、`EffectRunner`、`StateReplicator`、`BuffPresenter`、`ScreenEffects`。
- 可测试的纯逻辑抽到 `Core/` 下独立文件（角色判定表、阶段推进、字段分类），测试工程链接编译。
- 结构性断言（先红灯，随迁移转绿的单独标记为"迁移进度"）：
  - `Runtime/Simulation/` 不得引用 `StimBuffIndicator`、`MoodleRegistry`、`TunnelVisionOverlay`、`DoAlert`、音效。
  - 只有 `Runtime/Compat/` 可以出现 `Together.` 类型名和 `ResolveKrokMpType`。
  - `Content/Effects/` 不得出现 `File.ReadAllBytes`、`Sprite.Create`、`[HarmonyPatch]`。
  - 原版字段写入只能出现在 `FieldWrites.cs`。

完成标准：构建通过；新断言就位；旧功能不受影响（新框架尚未接管任何物品）。

### R1 SJ6 试点（需双端日志）

交付：
- `Content/Effects/SJ6.cs`：数据定义，数值逐项照搬 `SJ6EffectController` 的常量。
- SJ6 的 `useAction` 改走 `MedicalInvocation`；删除 `SJ6ItemSystem.cs`。
- 数值比对测试：新定义的每个常量与旧文件一致（旧值在测试里写死）。

完成标准：单机效果与旧版一致；联机客机打针，buff 和管视只出现在客机，主机日志里没有 SJ6 的界面调用；客机看到的耐力、跳跃由 HealthSync 正确下发。

### R2 针剂批量迁移（需双端日志）

交付：约 25 个"阶段 + 加成"型针剂改为数据定义，每迁一个删除对应的 `*ItemSystem.cs`，并补数值比对测试。具体名单在 R0 盘点后写入本文件附录。

完成标准：迁移过的物品数值比对测试全部通过；`Framework/` 下对应文件不存在。

### R3 套件、手术与小游戏（需双端日志）

交付：
- `TogetherCompat` 在启动时把本 mod 的 `Minigame` 子类按完整类名排序，追加到 Together 的 `minigame_ids`；打印注册结果；版本不匹配时跳过并降级。
- CMS、MultiTool、器官修复、假肢安装接入 `SurgeryFlow`：只在 `Solo` / `HealerPredict` / 主机本人施救时打开界面，结果通过 `MedicalSync` 提交给主机。
- 器官状态迁入 `MedicalBodyState`，队友面板读 Replication 缓存。
- 删除所有 `catch (KeyNotFoundException)`。

完成标准：联机日志中 `KeyNotFound` 为 0；客机能对主机做器官手术，主机能对客机做；主机不再尝试为他人开界面。

### R4 收尾

交付：Obdolbos、Ibuprofen 等特殊物品改为钩子；删除 `StimBuffIndicator`、`MedicalEffectBridge`、`MedicalEffectContextPatch`、`MedicalAuthorityService`、38 份图标与悬停代码、`Framework/` 目录；更新 README 与 CHANGELOG；版本号改为 0.6.0。

完成标准：所有结构性断言全绿；单机与联机回归清单全部通过。

---

## 五、联机存档：调研结论（2026-12-01）

依据 QoL Unknown 1.1.4、Together 5.5.5、CUCoreLib 1.1 和游戏本体的反编译源码。

**结论：医疗状态放在 CUCoreLib 的 BodyStatus 里，由它内置的存档 provider 持久化，本 mod 不自己写文件。**
下面几条存档路径最后都会调用 CUCoreLib 的 SaveCoordinator：

| 场景 | 路径 | 是否保存医疗状态 |
|---|---|---|
| 单机 | 原版 `SaveSystem.SaveGame` → `save.sv` 的 `"CUCoreLib"` 键 | 是 |
| QoL 存档槽、定时自动存档、退出存档、下层存档 | QoL 在 SaveGame 前后复制槽位文件，内容沿用 CUCoreLib 写入的键 | 是 |
| 联机主机 | Together 对每个玩家把路径钉到 `mp_save/<pid>`、临时替换 `PlayerCamera.main.body`，再嵌套调用 SaveGame；此时 CUCoreLib 的 scope 是 Player，会存并恢复该玩家的 Body | 是，每个玩家一份 |
| QoL 联机槽位 | 主机把整个 `mp_save` 复制成 `<slot>.mp/` 包；客机快照经 `SaveCoordinator.CaptureBodyState` / `RestoreBodyState` | 是 |
| 联机客机 | 客机不存档，CUCoreLib 在客机 scope 下也跳过 | 不需要（以主机为准） |
| 同一局里客机断线后重连 | Together 用内存里的 `PlayerSavedState.Apply` 恢复，不经过 CUCoreLib | **否，会丢** |

需要注意的实现约束：

1. 状态只能挂在被保存的那个 Body 上，不能读 `PlayerCamera.main.body`。Together 和 QoL 存档时会临时替换它。
2. `MedicalBodyState` 标为 `ClientAuthoritative = true`。这只影响 CUCoreLib 的网络拉取（跳过本状态，改由 `StateReplicator` 广播），不影响存档：存档读写路径不检查这个选项（`StatusRegistry.RestoreStatusToken`）。
3. 计时用「已经过秒数」，不用 `Time.time`，读档后仍然有效。
4. 不使用 `[Saveable]` 组件。原版读档会 `AddComponent(Type.GetType(...))`，组件改名或删除时会中断整块组件恢复。
5. 旧档里不认识的状态 key 只会被 CUCoreLib 记一条警告并跳过。新状态用新 key `cutarkovmedical.body.v6`，旧的 `cutarkovmedical.effects` 在迁移期间保留。

**同局断线重连（R4 已补上）**：Together 在主机的 `ScavPlayer.OnDestroy` 里把断线玩家的生命值存进内存
`ServerMain.Server_LastPlayerStates[pid]`（同时用 `PlayerCheckpoint.WriteOne` 写一份每玩家存档），
重连后在 `Body_Start_MultiplayerPatch` 的 Postfix 里 `PlayerSavedState.Apply`。这条路径不经过 CUCoreLib，医疗状态原本会丢。

`Runtime/Replication/ReconnectCache` 在主机上做同样的事：
- `ScavPlayer.OnDestroy` 的 Prefix：与 Together 的判断一致（世界中、body 非空、`DisconnectShouldSaveAnything`、不是 `PreserveSave`），
  把该玩家的 `MedicalBodyState` 按 pid 复制一份。
- `Body.Start`：Prefix（最高优先级）判断 Together 这次会不会恢复这个 pid（`SavePlayerState` 且 `Server_LastPlayerStates` 有它），
  Postfix（最低优先级，在 Together 之后）写回并补挂 `EffectRunner`。
- 跨层重连时 Together 走 `PlayerCheckpoint.TryLoadBodyOnly`（嵌套 SaveGame 读档），那条路径由 CUCoreLib 存档恢复医疗状态，
  我们写回的状态随后被存档覆盖，结果以存档为准。
- 所有反射都在 `TogetherCompat`；任何一项解析失败时补丁整类跳过，启动报告里 `reconnect=False`。

**联机存档方案（最终）**：医疗状态只存在 `MedicalBodyState`（CUCoreLib BodyStatus，key `cutarkovmedical.body.v6`）。
单机、QoL 存档槽 / 自动存档、Together 主机按玩家嵌套存档、QoL 联机槽位都由 CUCoreLib 内置 provider 持久化；
同局断线重连由 `ReconnectCache` 在主机内存里保留。本 mod 不自己写任何存档文件。

---

## 七、进度

### R0 骨架与结构性断言：已完成

- 分支 `rewrite/v0.6`。
- 纯逻辑层 `Core/Effects/`（测试工程直接编译同一份源码）：
  `EffectSpec`（数据定义）、`EffectTimeline`（阶段推进、生效操作、倒计时）、`InvocationRules`（回调角色）、
  `FieldSync`（原版字段同步分类）、`EffectState`（可序列化运行时状态）、`EffectCatalog`（已迁移效果目录）。
- 运行时层 `Runtime/`：
  - `Compat/TogetherCompat`：唯一的 Together 反射入口；启动时解析一次，失败只降级并写进启动报告。
  - `Invocation/MedicalInvocation`：角色判定；两个 Harmony 补丁标记 Together 的 `Server_RequestUseItem`（施救者是客户端）与 `Client_RequestUseItemRelay`（旁观重放）。
  - `Invocation/EffectItemUse`：所有已迁移注射类物品共用的 useAction。
  - `Simulation/MedicalBodyState`、`EffectRunner`（只在主机推进，不碰界面）、`FieldWrites`（唯一写原版字段的地方）。
  - `Replication/StateReplicator`：主机每秒广播所有玩家的状态，客户端按 pid 缓存并写入本机 Body。
  - `Presentation/EffectPresenter`：本机 buff（`MoodleRegistry.RegisterBody`）、管视、颤抖、兴奋状态栏。
- 12 条结构性断言（`tests/.../RewriteRules.cs`）：模拟层不调用界面；只有 Compat 能引用 Together；
  定义层是纯数据；原版字段只在 FieldWrites 写且必须已分类；已迁移物品不残留旧代码等。

### R1 SJ6 试点：代码完成，待双端日志

- `Core/Effects/Sj6Effect.cs`，数值逐项照搬 v0.5（数值核对测试写死旧常量）。
- 删除 `Framework/SJ6ItemSystem.cs`（471 行）及 5 处引用。
- 迁移中发现并保留的两处 v0.5 实际行为：副作用期同时显示正面与负面描述；
  结束时的「经验 -90」提示紧接着被隐藏，玩家看不到，因此不再生成。
- 构建 0 错误 0 警告；测试 69 条全绿。

**实机验证清单（R1）**：

1. 启动报告出现 `together : version=5.5.5 ... match=True`、`together api: players=True healer=True healthPush=True useItemHook=True relayHook=True`、`v0.6 effects: 1 migrated (sj6)`。
2. 单机：注射 SJ6，右下角 buff 显示 `SJ6 (15:00)` 并倒计时；移速、跳跃提升；耐力上限 +20%；患病 +25；600 秒后出现管视与颤抖，名称变为 `SJ6(副作用)`；900 秒后效果结束、力量 / 韧性经验各 -90；兴奋状态栏在效果期间显示。
3. 单机存档读档：效果剩余时间延续，不重置、不消失。
4. 联机客机给自己注射：buff 只出现在客机右下角，主机右下角没有；客机移速和跳跃提升（由主机下发）。
5. 联机主机给自己注射：buff 只出现在主机。
6. 联机客机对主机（或主机对客机）注射：效果出现在被注射者身上；只有施救者听到注射音效。
7. 日志里没有 `[StateReplicator] cannot resolve the local player's persistent id`。

### R2 针剂批量迁移：第一批完成（13 个），待双端日志

做法：6 个只读子代理逐行提取 v0.5 代码的真实行为（以代码为准，不信注释），再写数据定义。

- 新框架扩充：
  - 持续操作新增 `FieldRate`、`FieldTick`、`LimbFieldTick`、`FieldCap`、`FieldSet`、`FieldEqualsPhaseRemaining`、
    `TemperatureDrift`、`CarryWeightBonus`、`BlockBleeding`、`MuscleDamageReduction`、`StaminaRecoveryBonus`、
    `StaminaRecoveryPenalty`、`StaminaCapFixed`。
  - 瞬时动作新增 `AddField`、`ScaleField`、`SetFlag`、`AddOpiate`、`CallEat`、`CallDrink`、`StopAllBleeding`、
    `AddFirstLimbField`、`InjectLiquid`、`RecordTemperatureBaseline`、`Chance`。
  - 阶段进入动作 `OnEnter`、时间窗打开动作 `OnOpen`、首次注射动作 `OnFirstApply`。
  - 显示改为「窗口 > 阶段 > 默认」的 `DisplayVariant`，描述可带格式化参数；倒计时按 `CountdownGroup` 合并相邻阶段。
  - 周期操作的累加器、温度基准、肌肉上一帧值都存进 `EffectInstance`，读档后继续。
- 已迁移（数据在 `Core/Effects/StimEffects.cs`）：mildronate、trimadol、2a2btg、sj12、sj1、pnb、propital、p22、
  etg_c、zagustin、cu_morphine、mule、r1e。删除对应 13 个 `*ItemSystem.cs`（共 5,174 行）。
- 负重汇总 `MuleEncumberancePatch` 移到独立文件，新框架的负重加成由 `EffectBonuses` 汇总；`EffectRunner` 每帧调用
  `MedicalFormula.Apply`，主机上的负重和免疫加成不再依赖旧的 `MedicalEffectBridge`。
- 测试 86 条全绿：13 条数值核对（期望值是 v0.5 常量）、所有效果引用的文案 key 在中英文语言文件里都存在、
  所有 `BodyField` 字段都已登记同步分类。

**迁移时保留的 v0.5 实际行为（与注释不符）**：

| 物品 | 注释 | 代码（已保留） |
|---|---|---|
| trimadol | 耐力恢复 +80%、每秒 +2 | 没有恢复加成，每秒 +1 |
| 2a2btg | 负重 +7 | +4 |
| sj12 | 副作用期每秒升温 +0.05 | +0.15 |
| pnb | 耐力恢复 +30%、永久力量 -1 | 都没有；力量经验 -200 |
| propital | 每秒 +0.1、韧性 / 力量 -2 | 每秒 +0.2；经验各 -90 |
| p22 | 耐力上限 -10% | 管理器拒绝负值，从未生效，只保留提示 |
| etg_c | 每秒 +2、胸口 +15 | 每秒 +1、胸口 +40 |
| zagustin | 持续 180 秒 | 600 秒；水分实际扣 119 次 |
| cu_morphine | 阿片 35、300 秒压制颤抖 | 阿片 100，没有压制逻辑 |
| mule | 每秒肌肉 -0.2、25 分钟后恢复意识上限 | -0.1，整段 40 分钟都限制 |
| r1e | 30% 概率纤颤 +81 | 20% 概率 +10 |

**行为变化（有意为之，需要知情）**：

1. 读档后耐力上限 / 耐力恢复加成会重新登记剩余时长。v0.5 的多来源管理器是静态表，读档后为空，
   米屈肼、SJ1 剩余时间内的加成会失效；新框架修复了这一点。
2. 阶段切换时多出的一帧时间会带入下一阶段（v0.5 丢弃）。每次切换最多差一帧。
3. PNB 延迟期第 1 秒的倒计时显示少 60 秒（v0.5 把副作用期也算进去）。
4. 迁移后的物品不再挂 `*ItemMarker` 组件，世界物品的贴图由 CUCoreLib 注册时的图标决定，
   不再在生成时按原预制体尺寸重新缩放。这和 SJ6 一样，需要实机确认尺寸正常。

**实机验证清单（R2 第一批）**：

1. 启动报告 `v0.6 effects: 14 migrated (...)`，`consistency issues: 0`。
2. 每个物品注射后，右下角 buff 名称、倒计时、正负描述与 v0.5 一致；副作用期名称切换（sj12、pnb、etg_c 等）。
3. 负重：mule、2a2btg 生效期间背包负重上限增加，结束后恢复；两者同时使用时相加。
4. 耐力：米屈肼、SJ1 生效期间耐力恢复更快；曲马多每秒回 1 点。
5. 止血：zagustin 注射后所有出血停止，600 秒内不再出血。
6. 体温：sj12 增益期缓慢降温，副作用期回升。
7. 联机：客机给自己或队友注射以上任意针剂，buff 只出现在被注射者屏幕上，数值由主机下发。
8. 世界里生成的这 13 种针剂贴图尺寸正常。

### R2 针剂批量迁移：全部完成（21 个），待双端日志

第二批（SJ9、3-(b-TG)、xTG-12、蓝血、Obdolbos 2、肾上腺素）与第三批（Obdolbos）也已迁移，
`Framework/` 下的针剂 `*ItemSystem.cs` 全部删除（共 20 个文件、约 9,000 行），`StimStatusPatch.cs` 也已删除（兴奋状态栏统一由新框架处理）。
剩下的 17 个 `*ItemSystem.cs` 是急救包、手术工具、夹板、外用药、液体和容器，属于 R3 及之后。

新框架又补了：
- 持续操作：`LimbFieldRate`、`LimbFieldFloorTick`、`ImmunityBonus`、`ImmunityReduction`、`TremorOverride`、`HearingBoost`、
  `LimbFieldLinearClear`、`FieldScaleFromSnapshot`、`LimbFieldScaleFromSnapshot`、`FieldTowards`、`FieldLerpFromSnapshot`、
  `Pacemaker`、`ClearForcedFibrillation`、`StackingSpeedBoost`；操作可标记「死亡时停止」。
- 瞬时动作：`AddLimbsField`、`AddExp`、`Vomit`、`SetField`、`DrinkLiquid`、`AddImmunityBonus`、`IfAlive`。
- 注射次数：`OnRepeatApply`、「只在第一针生效」的操作、第二针起的显示（Obdolbos 2）。
- 随机结果：`Outcomes` 按权重抽取，序号写进实例状态，存档和复制都保留，读档不重抽（Obdolbos 总权重 121）。
- 叠加型效果：`Stacking` 每次注射新建实例 `id#序号`，序号存在 `MedicalBodyState.NextInstanceId`；
  界面为叠加型效果注册 8 个 moodle 槽位；全局使用冷却 `UseCooldown`。
- 听觉增强改挂在原版 `PlayerCamera.HandleAmbientSound` 之后：原版每帧把混音器 Volume 重设为基准值，
  这里每帧在基准值上加 3dB，效果结束后下一帧自动恢复（v0.5 挂在 LateUpdate 上读当前值再加，可能逐帧累加）。

测试 97 条全绿（第二、三批新增 11 条数值核对与 Obdolbos 抽取、展开测试）。

**第二、三批保留的 v0.5 实际行为（与注释不符）**：

| 物品 | 注释 | 代码（已保留） |
|---|---|---|
| sj9 | 胸口持续疼痛 15 | 每秒把胸口疼痛下限抬到 15 |
| 3btg | hearingLoss -3、饱食每秒 -0.05 | 不改听力损失；每 2 秒 -0.1 |
| xtg12 | 败血症 -20%、抵抗力 +70% | 累计 -70 点；+70 点，与其他来源取最大值 |
| blueblood | 辐射 -10Gy、免疫 -40% | -33 点、-40 点 |
| obdolbos2 | 属性 +8、耐力恢复 -30% | 经验 +350×3、-20% |
| obdolbos | 总权重 115、各结果 10/15 | 121，7/16/13/16/15/19/15/20；代谢紊乱 30 秒最多升温 1.5℃ |

**第二、三批的行为变化**：

1. 3-(b-TG) 颤抖：v0.5 剩余时间以两倍速消耗，约在第 690 秒中断一帧并再次提示；改为按设计连续 180 秒、只提示一次。
2. 3-(b-TG) 听觉：见上，不再可能逐帧累加，也不再留下残余音量。
3. Obdolbos 的免疫加成、Obdolbos 2 的负重加成在读档后仍然生效（v0.5 读档后丢失）。
4. Obdolbos 叠加时每个实例的免疫加成来源独立（v0.5 读档后实例 id 可能重名冲突）。

**实机验证清单（R2 第二、三批）**：

1. 启动报告 `v0.6 effects: 21 migrated (...)`。
2. 3-(b-TG) 生效时声音略大，效果结束后音量恢复正常，不会越来越大。
3. xTG-12 前 5 分钟免疫力提高、感染逐渐清除，第 3 分钟有概率呕吐，之后颤抖 1 分钟。
4. 蓝血注射后止血，3 分钟后免疫力下降并可能呕吐。
5. Obdolbos 2 第一针负重 +10、经验增加，第二针只有提示、负重加成消失。
6. Obdolbos 连续打两针（间隔超过 1 秒），右下角出现两个独立 buff，各自倒计时；存档读档后结果不变。
7. 联机：以上效果出现在被注射者身上，听觉增强只影响被注射者本人。

### R3 套件、手术与小游戏：第一部分完成，待双端日志

**小游戏类型注册**（`Runtime/Compat/TogetherCompat.RegisterMinigameTypes`）：
Together 在自己的 Awake 里按「当时已加载的程序集」生成小游戏类型表 `minigame_ids`。加载顺序是 Together → CUCoreLib → 本 mod，
本 mod 的 `SurgeryMenuMinigame` / `OrganRepairMinigame` / `ProsthesisInstallMinigame` 都不在表里，
每次打开都在 Together 的 StartMinigame Postfix 里抛 `KeyNotFoundException`（双端日志 34 次）。
现在启动时把本程序集的小游戏按完整类名排序，从「现有最大编号 + 1」开始追加；两端 mod 相同则编号一致，
编号用到 254 为止（255 是 Together 的「无小游戏」值），Together 版本不是 5.5.5 时跳过。
CMS / 多功能工具里的两处 `catch (KeyNotFoundException)` 已删除。

**手术菜单只在施救者本机打开**（`Runtime/Interaction/SurgeryFlow`）：
Together 下「A 对 B 用 CMS」会在 A 的客户端和主机各触发一次回调。v0.5 两端都尝试开菜单，
主机那次因为 Together 拦截而失败（主机日志 L5402 等处 `currentMinigame=none`）。
现在按回调角色判断：只有施救者是本机时才开菜单；主机为客户端执行的那次直接返回。
CMS 与多功能工具的入口合并为 `SurgeryFlow.OpenMenu` / `OpenMenuFromBodyUse`。

**器官状态迁入复制状态**：
肝肾的负担、完整度、支持剂计时、重复用药窗口从 `OrganFunctionState` 的组件字段移到 `MedicalBodyState.Organs`，
随存档保存，并由 `StateReplicator` 每秒复制给所有客户端（包括队友的）。计算公式抽到 `Core/Effects/OrganMath.cs`，
测试直接核对 v0.5 的常量与公式。`OrganFunctionState` 只在主机每秒推进，并把副作用写回原版字段。
- 健康面板、器官状态栏、手术菜单都改用只读视图 `OrganFunctionState.Read(body)`：
  打开队友的健康面板显示队友的肝肾，客机对主机做器官手术时能看到真实的衰竭状态。
- 删除 d600583 的临时绕过：客户端不再「看不到状态就让玩家自选」，只有复制尚未到达时才这样做。
- `Integration/OrganFunctionSaveProvider` 早已删除（从未注册）；现在器官状态走 CUCoreLib 内置存档，单机与联机主机都能保存。

**行为变化**：
1. 肌肉损耗只在主机结算。v0.5 认为客户端的肢体健康是客户端权威，让客户端自己算本机玩家的肌肉损耗、
   主机跳过远程玩家；Together 5.5.5 的 `muscleHealth` 实际在 HealthSync 里由主机下发（`CharacterLimbHealthState.Apply`），
   客户端改了会被覆盖。现在由主机对所有 Body 结算、随 HealthSync 下发。
2. 器官状态第一次随存档保存（v0.5 的存档 provider 从未注册，读档后器官状态恢复为默认）。

测试 109 条全绿（新增器官数值核对 9 条、R3 结构性断言 3 条）。

**实机验证清单（R3 第一部分）**：
1. 启动报告出现 `together minigames: registered=3 ok`（或 `registered=N ok`）。
2. 联机时打开手术菜单、器官修复、假肢安装，两端日志都没有 `KeyNotFoundException`。
3. 客机对主机使用 CMS：菜单只在客机屏幕上打开；主机日志里是 `role=Authority healerLocal=False`，没有 StartMinigame。
4. 主机对自己使用 CMS：菜单正常打开。
5. 让一方肝或肾衰竭（例如大量用药），另一方打开其健康面板：L / K 数值与对方本人看到的一致。
6. 客机对衰竭的主机做器官手术：菜单直接进入对应器官的修复，修复后双方看到完整度回到 65。
7. 单机存档读档：器官负担与完整度保持不变。

### R3 套件、手术与小游戏：第二部分完成，待双端日志

急救包（Grizzly、IFAK、AFAK、Salewa）、夹板（铝夹板、Tigzresq）、手术工具（CMS、多功能工具）迁到数据定义
`Core/Effects/ItemUseDefs.cs`，使用回调由 `Runtime/Invocation/ItemUseTable` 统一提供，删除 8 个 `*ItemSystem.cs`。
注册器不再为这些物品扫描 `[MedicalUse]`。

- 急救包（`Runtime/Interaction/KitFlows.Bandage`）：除旁观重放外的每个角色都调用 `StartMinigame`。
  这一点与「只在施救者本机开界面」不同，原因是 Together 的 StartMinigame Prefix 在拦截之前先把 `OnUse` 回调
  按物品同步 id 记下来，主机收到客户端的 DoBandageAction 时调用的就是这份回调；主机不调用的话，
  客户端对队友包扎会被拒绝（`BandageMinigame_DoBandageAction_MultiplayerPatch.cs:42`）。主机屏幕不会因此打开小游戏。
  每次回调的数值改动集中在 `FieldWrites.BandageStep`，逐项照搬 v0.5。
- 夹板（`KitFlows.Splint`）：夹板组件与耐久只在主机 / 单机处理，客户端由 HealthSync 的 `has_splint` 看到夹板；
  音效只在施救者本机播放（v0.5 两端都放）。不归还标记与额外骨折恢复两个补丁移到 `Runtime/Simulation/NoReturnSplintPatches.cs`。
- 世界物品的贴图与碰撞箱由 CUCoreLib 在 `Item.Start` 统一设置（`ApplyCustomItemVisuals` → `ApplySpriteCollision`，
  按透明像素裁剪），不再各自缩放贴图、重设碰撞箱、注入 moodle 图标、挂悬停补丁。

**行为变化**：
1. 夹板音效只有施救者听到；v0.5 主机为客户端执行时也会在主机播放一次。
2. 物品名直接来自 CUCoreLib 的本地化注册，不再由悬停补丁覆盖（两者文案相同）。
3. 世界物品贴图尺寸由 CUCoreLib 决定，不再按原预制体尺寸重新缩放。需要实机确认尺寸正常。

**实机验证清单（R3 第二部分）**：
1. 单机：4 种急救包对伤口包扎，止血、骨折、脱臼、消毒、阿片的变化与 v0.5 一致；Salewa 在胸部且体温低于 30℃ 时为卡其色并回升体温。
2. 单机：两种夹板只能用于四肢；取下时不生成物品；耐久按 4 次 / 6 次用完。
3. 联机：客机给主机（或另一个客机）包扎，主机日志没有 `Wtf is this bandage`，数值由主机下发；主机屏幕不出现小游戏。
4. 联机：客机给队友上夹板，双方都能看到夹板贴图；只有施救者听到夹板音效。
5. 联机：CMS、多功能工具的手术菜单仍只在施救者本机打开（同 R3 第一部分第 3、4 条）。
6. 世界里生成的 8 种物品贴图尺寸正常、可以拾取。

### R4 收尾：完成，待双端日志

**最后 9 个物品**：
- 布洛芬、利巴汀、金星药膏、复合维生素改为数据定义（`Core/Effects/SupportEffects.cs`），都是 `Hidden`（v0.5 没有 buff 界面）。
  布洛芬的过量 / 三重过量分支在 v0.5 里 `overdose = false` 写死，从未执行，没有迁移。
  金星药膏是 `PerLimb` 效果：每个被涂抹的肢体一个实例（key `goldenstar@肢体下标`），`LimbFilter.Target` 指向该肢体。
- AI-2、凡士林、双氧水是命名钩子（`FieldWrites.Ai2Injected` / `VaselineApplied` / `H2O2Applied`），数值在 `Core/Effects/TopicalDefs.cs`。
- 液体由 `TopicalDefs.Liquids` 派生注册（`LiquidHooks.Build`），回调只在修改数值的一端生效。
- 收纳盒（配方、只收 21 种针剂、不显示双臂贴图）在 `Framework/InjectorBox.cs`；净水片配方保留在 `RecipePatch.cs`。
- 生成后的配置统一在 `Framework/ConfigureSpawned.cs`：设置 id、耐久，液体药品装满本药液体（与 v0.5 一致）。

**删除的旧框架**：`StimBuffIndicator`、`MedicalEffectContextPatch`、`MedicalAuthorityService`、`MedAudioCache`、
`MedicalMoodles`、`MedicalEffects`、`MedicalEffectBridge`、`MedicalEffectStatus`、`MedicalStateSerializer`、`MedicalBootstrap`、
`MedicalUseAttribute`（含 `[MedicalUse]` / `[MedicalLiquid]` / `[MedicalEffect]`）。注册器不再扫描特性。
噩梦状态栏改为每帧 `MoodleRegistry.AddMoodle`（只在本机玩家）；管视后处理的场景刷新移到 `EffectTunnelRefreshPatch`。

**与计划不一致的两处，处理方式**：

1. **小游戏在主机上也打开（第二节「施救者预测」）**：原来急救包和 AI-2 都在除重放外的所有角色调用 `StartMinigame`。
   复核 Together 源码后，两者需要分开：
   - 急救包必须例外：Together 在 StartMinigame Prefix 里、拦截之前把 `OnUse` 按物品同步 id 记下来，主机收到客户端的包扎消息时调用的就是这份回调
     （`MinigameBase_StartMinigame_MultiplayerPatch.cs:46`、`BandageMinigame_DoBandageAction_MultiplayerPatch.cs:42`）。
   - AI-2 不需要：主机收到客户端的注射量后直接 `Inject`，不依赖主机开过小游戏（`SyringeMinigame_Update_MultiplayerPatch.cs:95-98`）。
     已改为只在施救者本机打开。
   规则收进纯函数 `InvocationRules.StartsMinigame(role, healerLocal, needsHostCallback)`，第二节的角色表补一条：
   「需要主机回调的小游戏，主机为客户端执行时也调用 StartMinigame（主机屏幕不会打开）」。测试保证全库只有急救包声明 `needsHostCallback: true`。

2. **`Framework/` 没有清空（第三节目录结构）**：器官、手术小游戏、Dune 物种缩放、噩梦、掉落、控制台生成仍在 `Framework/`，
   其中 11 个文件共 87 处直接写原版字段（手术小游戏 32、Dune 缩放 15、器官 11 等）。原样搬进 `Runtime/` 会违反「原版字段只在 FieldWrites 写」，
   拆分又会改动手术与器官的手感数值，超出 R4「删除旧框架」的范围。处理：
   - 现在：用测试冻结每个文件的直接写入次数，只能减少不能增加（`layer: Framework/ 里直接写原版字段的位置被冻结`），新代码必须走 `FieldWrites`。
   - 之后单独做 **R5**：把这些写入逐个移到 `FieldWrites` 的命名方法里（数值不变，按文件迁移、每个文件一个提交），
     完成后把文件移入 `Runtime/` 对应层并删除 `Framework/` 目录。建议顺序：LimbSurgery / OrganRepairSync（小、只在主机）→
     OrganFunctionState → DuneDrugEffectPatch → OrganRepairMinigame / ProsthesisInstallMinigame（交互与数值混在一起，最后拆）。
   `Framework/` 下已没有物品系统文件（测试检查）。

**版本**：0.6.0。生产代码 92 个文件、16,868 行（起点 107 个、26,604 行）。测试 130 条全绿。

**行为变化**：
1. 布洛芬、利巴汀、金星药膏、凡士林、双氧水、AI-2 只在主机（或单机）改数值、扣液体。v0.5 里涂抹类和 AI-2 两端都改，客户端的值随后被 HealthSync 覆盖。
2. 布洛芬 / 利巴汀 / 复合维生素的免疫与耐力恢复加成在读档后按剩余时间重新生效（v0.5 读档后失效）。
3. 布洛芬 / 利巴汀第 600 秒的呕吐判定改由时间窗打开触发，触发时刻相同。
4. 物品悬停名称直接来自 CUCoreLib 本地化注册；未识别物品显示原版的「未知物品」。v0.5 的部分悬停补丁不检查识别度，总显示真名。
5. 旧档里进行中的 v0.5 效果（`cutarkovmedical.effects`）不再读取。

**实机验证清单（R4）**：
1. 启动报告：`v0.6 effects: 25 migrated (...)`、`consistency issues: 0`、`together api: ... reconnect=True`、
   `Harmony patches: N installed, 0 failed`；日志里没有 `no use callback for`。
2. 单机：布洛芬喝 5 口用完，每口心情 −3，感染 / 疼痛 / 败血症按时下降，右下角没有 buff；利巴汀 1 口用完。
3. 单机：金星药膏涂在某个肢体上，只有该肢体疼痛下降、表皮 −5；凡士林涂手臂时爪子恢复，涂腿时不恢复。
4. 单机：双氧水 5 次用完，第 5 次后物品消失；复合维生素 6 次用完，每次饱食 +2。
5. 单机：AI-2 注射小游戏可用，液体倒不出去；注射后辐射、内出血下降，饱食 / 水分略降。
6. 单机：收纳盒只能放本 mod 针剂，穿上后不在双臂显示贴图；净水片配方可用 10 次。
7. 单机：噩梦触发后右下角显示「噩梦 (m:ss)」并倒计时。
8. 联机：客机对主机使用布洛芬 / 金星药膏 / AI-2，数值只在主机变化并下发；主机屏幕不出现 buff 或小游戏；只有施救者听到音效。
9. 联机：客机打一针 SJ6 后断线、在同一层重连，buff 剩余时间延续；主机日志有 `[ReconnectCache] saved` 与 `restored`。
10. 联机：主机存档、退出、读档，客机重新加入后医疗状态保留（走 CUCoreLib 每玩家存档）。

### 实机反馈修复（2026-12-01，双端日志 `Desktop/0.6log`）

日志确认的正常项：两端启动报告一致（DLL 指纹 `8be1744b`、`25 migrated`、`consistency issues: 0`、`registered=3 ok`、`reconnect=True`），
两端都没有 `KeyNotFoundException`；客机断线重连时主机日志有 `[ReconnectCache] saved ... (2 effects)` 与 `restored`；
主机为客户端执行 CMS / 多功能工具时 `role=Authority healerLocal=False`，没有在主机上开菜单。

| # | 现象 | 原因 | 修复 |
|---|---|---|---|
| 1 | buff 图标一直闪烁 | CUCoreLib 对带 `IconSprite` 的状态 moodle 用「sprite 名 \| moodle 名称」做图标 key，名称里带 (m:ss) 倒计时，每秒都变；原版 MoodleManager 按图标 key 判断是不是新 moodle，新的就播放放大落下的出现动画（`MoodleManager.cs:126-131`） | `MoodleIcons`：每个效果一个固定 key `cutarkovmedical.buff.<id>`，在 `UpdateMoodles` 前注册进 `icons`；moodle 定义只给 `Icon` |
| 2 | 器官衰竭手术到注射环节直接退出（主机自己做、客机做都一样） | Together 的 StartMinigame Prefix 对带目标肢体的小游戏要求本次来自伤口用物品（`applying_on_limb` 非空），否则拦截（`MinigameBase_StartMinigame_MultiplayerPatch.cs:72-82`）。从手术菜单接着打开的注射不经过 ApplyWoundItem，被拦截，日志 `injection exited before any dose` | `TogetherCompat.StartLimbMinigame`：StartMinigame 前后临时写入并还原 `applying_on_limb` / `applying_item`。手术菜单里的复位脱臼、取破片也是带肢体的原版小游戏，一并改走这里 |
| 3 | buff 描述不受智力和太阳耀斑 / 无芯片影响 | v0.4 的 `StimBuffIndicator` 有两条判定（智力不足显示「某种药剂」、太阳耀斑 / 无芯片层只显示名称），v0.5 重写时丢失，v0.6 沿用了 v0.5 | `BuffDisplayRules.Choose`（纯函数，智力优先）+ `BuffVisibility`（`Recognition.recognizable`、`IonizedModifier` / `UnchippedModifier`） |
| 4 | 物品和液体不显示肝肾负担 | `OrganBurdenRules.DescribeAll` 原来在 `EtgStimRegistryPatch`（SetupItems Postfix）里调用，v0.5.0 删除该补丁时漏掉了这次调用 | `OrganBurdenDescriptionPatch`：SetupItems Postfix，最低优先级（排在原版按 Locale 重写描述、CUCoreLib 注入之后）；语言刷新后重写一次 |
| 5 | 针剂在世界里偏大 | v0.6 把所有图标统一成 2 个世界单位；v0.5 针剂按原版注射器底图尺寸缩放 | 针剂（`MedicalPrefab.Syringe`）恢复 v0.5 公式 `MedicalIconSizing.MatchBasePpu`；其他物品不变 |

日志里的另外两条错误与本 mod 无关：客机点「连接」时 CUCoreLib 桥接在 Together 网络未就绪时发送失败（`Net.Client_Send` 空引用，每次连接一条）；
主机 `SERVER_PlayerTalkerSay` 空引用来自 Together 自身（`ScavPlayer.get_netBody`）。

**实机验证清单（反馈修复）**：
1. 注射任意针剂，右下角 buff 不再闪烁，倒计时正常走。
2. 智力低于针剂识别要求时，buff 显示「某种药剂」与「药效正在发作」；在太阳耀斑或无芯片层，buff 只显示名称与倒计时。
3. 单机与联机（主机自己、客机对主机、主机对客机）各做一次器官衰竭手术：进入注射环节后注射小游戏正常打开，打满后回到缝合，修复后完整度回到 65。
4. 手术菜单里的复位脱臼、取破片在联机下也能打开（日志 `[SurgeryMenu] vanilla minigame -> DislocationMinigame` / `ShrapnelMinigame`）。
5. 悬停查看原版药物、本 mod 针剂、布洛芬等液体药品：描述末尾有黄色的「器官负担」段；切换语言后仍在且不重复。
6. 世界里的针剂与原版注射器大小相近；其他物品大小不变。

### R5a：手术链路以外的直接写字段（完成）

R5 拆成两半：与手术修复无关的 R5a 先做，R5b（手术与器官链路）等手术修复的实机日志确认后再做，免得两批改动混在一起难以排查。

- **Dune 物种针剂缩放**（15 处）：写入移到 `FieldWrites.ApplyDuneScaling`，快照类型移到 `Runtime/Simulation/DuneSnapshot`；
  缩放公式（正面 ×0.8、负面 ×1.1）与字段清单不变，测试逐个字段核对。
- **噩梦**（5 处）：移到 `FieldWrites.AddHappiness` / `NightmareWake` / `SetCrying`。心情仍在 `WakeUp` 之前扣：
  `WakeUp` 的 Postfix（`NightmareWakeUpPatch`）会读 `totalHappiness`，顺序变了会影响二次触发判定。
  `specialCrying`、`eyePanicTime` 不在 HealthSync 里，登记为不同步字段（噩梦只作用于本机玩家）。
- **颤抖辅助方法**（2 处）：`SkillEffectHelper.AddStimulantTremor` / `MaintainStimulantTremor` 没有调用方，删除；颤抖只由表现层通过 `FieldWrites` 写。
- **界面状态**（6 处）：`WoundDropFallback`、`GroundMedicalUsePatch` 写的是 `PlayerCamera` 的拖拽状态，`InjectorBox` 写的是 `Wearable` 的副贴图，
  不是原版身体字段。冻结断言改为只统计补丁目标是 Body / Limb 的 `__instance`。
- `adrenaline` 补登记为 HealthSync 字段（`CharacterHealthStateSyncPacket.cs:499`）。

冻结清单剩 5 个文件、59 处，全部在手术链路（R5b）。行为不变，不需要额外的实机验证；下一轮日志里 Dune 角色用针剂、做噩梦各试一次即可。

## 六、风险

| 风险 | 应对 |
|---|---|
| Together 升级后 `minigame_ids` 或 `last_wounditem_user` 变化 | `TogetherCompat` 启动时按版本号和字段存在性检查，不匹配则降级为"只在主机执行、不开跨体界面"，并在启动报告里写明 |
| 两端 mod 版本不同导致小游戏编号错位 | 启动报告打印 DLL 指纹和注册的类型列表，便于比对 |
| 迁移期间新旧两套框架并存 | 每个物品只能由一套框架处理：迁移时同一提交里删除旧文件，测试检查同一物品 id 不会出现在两边 |
| 数值迁移出错 | 每个迁移的物品都有数值比对测试，旧值写死在测试里 |
| 静态测试覆盖不到运行时行为 | R1、R2、R3 各需要一份双端日志；在拿到日志前不进入下一步的联机相关部分 |

---

## 附录 A：待迁移物品（38 个文件）

R0 盘点时按"纯数据可表达 / 需要钩子 / 套件与手术"分类后补全。

Adrenalin、Afak、AI2、AluSplint、Aquapeps、Blueblood、CMS、EtgC、GoldenStar、Grizzly、H2O2、Ibuprofen、Ifak、InjectorBox、Libatine、Mildronate、Morphine、Mule、MultiTool、Multivitamin、Obdolbos、Obdolbos2、P22、Pnb、Propital、R1E、Salewa、SJ12、Sj1、SJ6、Sj9、ThreeBTG、Tigzresq、Trimadol、TwoATwoBTG、Vaseline、Xtg12、Zagustin
