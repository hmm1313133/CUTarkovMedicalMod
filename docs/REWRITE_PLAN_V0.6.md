# v0.6 框架重写执行方案

**日期**：2026-12-01
**状态**：已确认，待实施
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

## 五、联机存档：待调研

已知事实：
- CUCoreLib 1.1 在联机时，客机 scope 跳过存档；主机 scope 为 `Shared`，存 global/world 但不恢复玩家 Body 的状态（`CUCoreLib.Saving/SaveCoordinator.cs:114,125,619-629`）。
- 用户环境装有 QoL Unknown 1.1.4（`BepInEx/plugins/QoL Unknown.dll`，约 4 MB，日志显示 70 个补丁）。

R0 期间要回答：
1. QoL Unknown 是否修改存档流程（存档时机、存档内容、联机下的存档）？
2. 它是否会和 CUCoreLib 的 `SaveCoordinator`、Together 的 `SavesystemPatch` 冲突？
3. 本 mod 的 `MedicalBodyState` 应该挂在哪条存档路径上，联机时由主机为每个玩家存一份是否可行？

调研结论写入本节后再实现存档部分。在结论出来之前，`MedicalBodyState` 只依赖 CUCoreLib 的单机存档。

---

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
