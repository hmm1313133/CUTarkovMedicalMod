# CUTarkovMedicalMod Changelog

## v0.3.5 (2026-07-25)

### 新增物品 / New Items

- **R1E 兴奋剂注射器** (`r1e`): 22 世纪军用注射器。心情+15；3 分钟内脑部治疗（大脑完整度+30、创伤-40）；1 分钟内患病-65、听力损失-50；5 分钟内治疗中风-200。副作用：延迟 30s 后饱食-1/s、体重-0.04kg/s（1min）；延迟 2min 后 20% 几率心脏纤颤+10
- **注射器收纳盒** (`injectorbox`): 可穿戴容器，装备在手臂槽位，100% 负重减免，容量 1u，只收纳 mod 针剂。不腐坏不消耗耐久。合成配方：1 废料管+4 帆布+2 细绳+2 钉子+3 锤打+2 切割（INT 10）
- **铝固定夹板** (`alusplint`): 从武器模组迁移。4 次使用，5 分钟夹板，骨折愈合加快约三倍。取下不返还
- **Tigzresq 夹板** (`tigzresq`): 6 次使用，6 分钟夹板，骨折愈合加快约三倍。取下不返还

### 新增功能 / New Features

- **太阳耀斑/无芯片模式**: IonizedModifier 或 UnchippedModifier 激活时，即使智力达标也只显示针剂名称，不显示效果描述
- **空投容器针剂掉落**: DropCapsule 20%、LifePod 15% 掉落针剂（通过 WorldGeneration.GenerateLifePods/GenerateDropCapsules 补丁）
- **世界掉落概率提升**: 医疗箱针剂 17%→25%、医疗箱药品 20%→30%、物资箱药品 15%→22%、尸体药品 10%→15%
- **铝夹板从武器模组迁移**: AluSplintItemSystem 从 CUTarkovWeaponMod 迁移到 CUTarkovMedicalMod，武器模组中所有引用已删除

### Bug 修复 / Bug Fixes

- **[严重] Obdolbos 2 永久负重丢失**: `IsCarryWeightActive` 依赖 `_phaseTimer > 0f`，30 分钟后控制器禁用导致存档不包含负重加成。修复：去掉 `_phaseTimer` 条件，定时效果结束后进入永久模式；Eff.Ser 新增永久模式序列化检查
- **[严重] ETG 副作用结束后状态栏卡在 1 秒**: debuff 阶段 `enabled = false` 前未调用 `HideBuff`。修复：添加 `HideBuff` 调用
- **[严重] 开局脚边生成物品**: `IsCustomItem` 只检查部分物品，未覆盖的物品通过 `TryInjectWorldLoot` 放在玩家出生位置。修复：`IsCustomItem` 改为始终返回 `true`
- **[严重] EffectSyncNetwork 未注册服务器 handler**: `Install()` 未调用 `RegisterServerHandler`，客户端状态请求无人处理。修复：添加主机端 handler 注册
- **[严重] ClientRequestState 从未被调用**: 客户端重连晚于广播时无法恢复效果。修复：在 `TryClientRestore` 中 Body 变化时调用 `ClientRequestState`
- **[严重] OnReceiveState 去重检查失效**: `health == null && skills == null` 条件导致延迟广播重复恢复。修复：仅比较 effectsJson
- **[严重] _lastRestoredEffectsJson 在 Body 变化时未清除**: 新 Body 收到相同效果被误判为重复。修复：新增 `ClearLastRestored()` 方法
- **[中等] 注射器收纳盒配方耐久显示 10000%**: `resultCondition = 100f` 应为 `1f`（游戏用 0-1 比例）
- **[中等] R1E 耐久为负**: `StimConditionFix.ModStimKeys` 缺少 R1E。修复：添加 `R1EItemSystem.ItemKey`
- **[中等] 注射器收纳盒双臂显示**: Wearable 组件的 `secondaryLimbs` 导致双臂复制精灵。修复：清空 `secondaryLimbs` 和 `secondaryLimbSprites`
- **[轻微] 死代码清理**: 删除 `EffectBackup.DelayedRestore`（从未调用）
- **[轻微] 冗余 null 检查**: `string.IsNullOrEmpty(pid) || pid == null` 简化为 `IsNullOrEmpty(pid)`
- **[轻微] CanHoldItem 反射性能**: 缓存 `ModStimIds` 引用避免每次拖拽反射

### 变更 / Changes

- Obdolbos 2 负重加成从 30 分钟改为永久
- R1E 心脏纤颤概率从 30% 改为 20%，触发方式从线性增长 +81 改为 `fibrillationForced = true` + `fibrillationProgress += 10`
- R1E 状态栏正面效果：脑部治疗和创伤合并为"脑部治疗"，新增"治疗中风"
- R1E 心情改为一次性效果（不在持续状态栏显示）
- R1E 副作用不提前提示（仅在实际生效期间显示）

### 多人模式修复 / Multiplayer Fixes

- `EffectSyncNetwork.Install()` 注册 `RegisterServerHandler(RequestChannel, OnClientRequestState)`
- `TryClientRestore()` 添加 `ClientRequestState()` 兜底调用
- `OnReceiveState` 去重逻辑修复
- `ClearLastRestored()` 在 Body 变化时清除去重缓存
- `OnClientRequestState` 返回 `new JArray()` 替代 `null!`

### 性能优化 / Performance

- `CanHoldItem` 补丁缓存 `ModStimIds` 反射结果
- `PodStimSpawner` 使用 `HashSet<int>` 防止重复处理

## v0.3.1 (2026-07-23)

### Bug 修复 / Bug Fixes

- 英文本地化不生效 (`Locale.currentLangName` 是属性不是字段)
- 切换语言后物品名称不刷新 (新增 `ItemI18nRegistry`)
- 注射后状态栏不显示 (`Time.realtimeSinceStartup` 异常导致 `Update()` 被禁用)
- 技能等级调整反弹 (`AdjustLevel` 未同步 `exp`)
- 存档恢复技能等级反弹 (改用 `SetLevel`)

### 变更 / Changes

- Obdolbos 2 重新平衡: STR/RES/INT +8, 负重 +10u, 耐力恢复 -20%, 持续 30min

### 性能优化 / Performance Optimizations

- ImmunityReductionManager: 消除 lambda 闭包 GC 分配
- StimBuffIndicator/I18n: 移除 Time API 依赖
- KrokMpHelper/StimConditionFix/MuleItemSystem/TunnelVisionOverlay/MedcrateStimSpawner: 缓存和节流优化
