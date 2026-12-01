# v0.6.0：分层框架重写

**目标环境**：Casualties: Unknown v1.0.2 / CUCoreLib 1.1 / Together-CasualtiesMP 5.5.5 / HarmonyX 2.9

**验证方式**：Release 构建 0 错误 0 警告；本地测试 130 条全绿（数值核对、结构性断言、纯逻辑）。
联机行为需要双端日志确认，清单见 [docs/REWRITE_PLAN_V0.6.md](../docs/REWRITE_PLAN_V0.6.md) 第七节。

**数值**：所有持续时间、加成、副作用、概率照搬 v0.5 的代码（不是注释）。注释与代码不一致的地方保留了代码的实际行为，
逐项列在执行方案里。

**存档**：新状态 key 是 `cutarkovmedical.body.v6`。v0.5 的 `cutarkovmedical.effects` 不再读取，旧档里进行中的效果会丢失，
读档不会报错（CUCoreLib 对不认识的 key 只记一条警告）。

---

## 为什么重写

v0.5 的同一个类既改数值又画界面，而 Together 下一次「A 对 B 用物品」会在 A 的客户端、主机、其他客户端各触发一次回调。
结果是 buff 画到主机屏幕上、主机试图替客户端开手术菜单、自定义小游戏每次都抛 `KeyNotFoundException`。
详细诊断见 [docs/ARCHITECTURE_V2.md](../docs/ARCHITECTURE_V2.md)。

## 结构

```
Core/Effects/        数据定义（纯 C#，测试工程直接编译）：针剂、急救包、夹板、液体、器官公式、回调角色
Runtime/Invocation/  判定本次回调的角色（单机 / 施救者预测 / 主机权威 / 旁观重放），唯一的使用回调表 ItemUseTable
Runtime/Simulation/  只在主机推进效果、写原版字段（FieldWrites 是唯一写字段的地方）
Runtime/Replication/ 主机每秒把所有玩家的医疗状态广播给客户端；同局断线重连时保留状态
Runtime/Presentation/ 每台机器只画本机玩家的 buff、管视、颤抖、音效
Runtime/Interaction/ 手术菜单、急救包、夹板、注射器小游戏的打开时机
Runtime/Compat/      唯一接触 Together 内部的地方（小游戏类型注册、施救者识别、pid 映射、断线状态）
```

- 38 个 `*ItemSystem.cs` 全部删除。物品的图标、碰撞箱、悬停名称由 CUCoreLib 统一处理。
- 删除 `StimBuffIndicator`、`MedicalEffectContextPatch`、`MedicalAuthorityService`、`MedicalEffectBridge`、
  `MedicalEffects`、`MedicalEffectStatus`、`MedicalStateSerializer`、`MedicalMoodles`、`[MedicalUse]` / `[MedicalLiquid]` / `[MedicalEffect]` 特性。
- 生产代码从 107 个文件、26,604 行减到 92 个文件、16,868 行。

## 联机修复

- buff、管视、颤抖只出现在被注射者自己的屏幕上（v0.5 客机打针时显示在主机）。
- 手术菜单、器官修复、假肢安装只在施救者本机打开；主机不再试图替客户端开界面。
- 本 mod 的小游戏在启动时注册进 Together 的类型表，不再抛 `KeyNotFoundException`。
- 器官负担与完整度随存档保存，并复制给所有客户端：打开队友的健康面板能看到队友的肝肾状态。
- 音效只在施救者本机播放。
- 同局里客机断线重连后，进行中的针剂效果与器官状态保留（与 Together 恢复生命值的规则一致）。

## 行为变化（有意为之）

1. 读档后耐力上限、耐力恢复、免疫、负重加成按剩余时间重新生效（v0.5 读档后这些加成失效）。
2. 3-(b-TG) 的颤抖按设计连续 180 秒；听觉增强不会逐帧累加。
3. 肌肉损耗只在主机结算，随 HealthSync 下发。
4. 液体药品、双氧水、夹板只在主机（或单机）改数值和扣物品；客户端施救者的操作由 Together 转发给主机执行。
5. 世界物品贴图尺寸由 CUCoreLib 决定，不再按原预制体尺寸重新缩放。

完整列表见执行方案第七节。
