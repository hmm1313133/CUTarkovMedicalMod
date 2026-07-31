# CUTarkovMedicalMod Changelog

## v0.3.8 (2026-07-31)

### Bug 修复 / Bug Fixes

- **[严重] 原版 medkit 翻译显示 "medkit.name"/"medkit.dsc"**: `EtgStimRegistryPatch` 遍历 `MedicalCatalog.DefaultItems` 时对原版物品（如 medkit）也调用了 `I18n.Tr`，由于原版物品没有 mod 翻译，覆盖了游戏原生的本地化名称。修复：跳过 `GameItemId == Key` 的原版物品
- **[严重] 铝固定夹板/Tigzresq 夹板无法放入原版 medkit**: 夹板的 `ItemInfo.tags` 为 `"medical,splint"`，缺少 `"medicine"` 标签。原版 medkit 的 `tagRestriction` 为 `["medicine"]`，导致 `CanHoldItem` 标签匹配失败。修复：tags 改为 `"medicine,medical,splint"`
- **[中等] 夹板 ItemInfo 从零创建而非从原版 splint 克隆**: 其他物品（ETG-c、GrizzlyKit 等）通过 `CloneItemInfo` 从原版物品克隆 ItemInfo，继承完整的原生属性。夹板使用 `new ItemInfo { ... }` 从零创建，可能缺少 `CanHoldItem` 依赖的某些原生属性。修复：改为从原版 `splint` 的 ItemInfo 克隆，确保继承所有属性
- **[轻微] 旧存档夹板 ItemInfo 不更新**: `EnsureRegisteredInItemTable` 在 item 已存在时直接 `return false` 跳过注册，导致旧版无 tags 的 ItemInfo 持久停留在 `GlobalItems` 中。修复：改为 `Remove` 旧条目后重新注册

### 变更 / Changes

- **夹板 ConfigureSpawnedItem 添加注册保障**: 在设置 `item.id` 前调用 `EnsureRegisteredInItemTable()`，与其他针剂/药品行为一致
- **MedicalInjectionBridge 添加夹板 ConfigureCustomItem 分支**: `ConfigureCustomItem` 新增 `AluSplintItemSystem` 和 `TigzresqItemSystem` 的配置分支，确保开局发放的夹板正确配置 id 和图标

## v0.3.7 (2026-07-30)

### 新增物品 / New Items

- **曲马多注射器** (`trimadol`): 阿片类镇痛剂。阿片镇痛+30（一次性）；耐力每秒+1（上限100），持续6分钟。副作用：延迟5s后饱食/水分每秒-0.2，持续6分钟。价值16

### 变更 / Changes

- **ETG-c 重新平衡**: 肌肉恢复从每部位每秒+2（肌肉+表皮）改为每部位每秒+1（仅肌肉）；血容量恢复改为每秒+0.02L（0.8单位/s）；价值从17改为32；物资箱/医疗箱刷率从权重4降为3
- **SJ6 重新平衡**: 移除耐力恢复+120%；新增移动速度+20%（stimulantMultiplier）和跳跃速度+20%（jumpSpeed）；保留耐力上限+20%
- **急救包贴图修复**: Grizzly/AFAK/IFAK/Salewa/CMS/Surv12 的世界贴图 PPU 从硬编码32f改为使用基础预制体PPU，移除不必要的 localScale 调整
- **急救包随耐久减重**: Grizzly/AFAK/IFAK/Salewa 的 `scaleWeightWithCondition` 改为 `true`

### Bug 修复 / Bug Fixes

- **[严重] 多人模式健康状态不同步**: `KrokMpHealthSyncPatch` 从完全阻止同步改为选择性字段保护（保存->允许Apply->恢复），保护字段：fibrillationForced/fibrillationProgress/stimulantMultiplier/jumpSpeed/bloodVolume/opiateAmount
- **[严重] 多人模式穿戴装备丢失**: `MultiPlayerStateSaveProvider.CaptureInventory` 新增 Wearable 装备捕获；`KrokMpStateBridge.RestoreInventory` 新增穿戴装备恢复分支
- **[严重] 多人模式管视/震颤跨端影响**: `SkillEffectHelper` 的 SetTunnelVision/ClearTunnelVision/AddStimulantTremor/MaintainStimulantTremor 添加本地 Body 检查；SJ6 的 stimulantMultiplier 设置添加本地 Body 检查
- **[严重] ETG 血容量恢复无效**: bloodVolume 未在 KrokMpHealthSyncPatch 保护字段中，被 KrokMP 同步覆盖。修复：添加 bloodVolume 到保护字段
- **[严重] 药品耐久为负可继续使用**: 8 个物品的 `item.condition -= X` 改为 `Mathf.Max(0f, item.condition - X)`，防止耐久为负导致 destroyAtZeroCondition 不触发
- **[严重] 开局脚边生成物品（旧DLL残留）**: plugins根目录存在旧DLL副本导致资源路径解析错误，已删除
- **[中等] 注射器收纳盒配方显示异常**: 缺少 TryLoadIconPublic 方法导致 CUCoreLib 无法获取图标；RegisterRecipe 未先调用 EnsureRegisteredInItemTable 导致名称/描述未注册
- **[中等] ETG 血容量单位错误**: TargetBloodVolume 从 5.0f（升）改为 100f（游戏单位 -100~100）
- **[轻微] R1E/Trimadol 缺少"二次注射 计时器已刷新"提示**: 补充 i18n 条目

## v0.3.5 (2026-07-25)

### 新增物品 / New Items

- **R1E 兴奋剂注射器** (`r1e`): 22 世纪军用注射器
- **注射器收纳盒** (`injectorbox`): 可穿戴容器，100% 负重减免
- **铝固定夹板** (`alusplint`): 从武器模组迁移，4 次使用
- **Tigzresq 夹板** (`tigzresq`): 6 次使用

### 新增功能 / New Features

- 太阳耀斑/无芯片模式下隐藏效果描述
- 空投容器针剂掉落
- 世界掉落概率提升约 50%

### Bug 修复 / Bug Fixes

- Obdolbos 2 永久负重丢失
- ETG 副作用结束后状态栏卡在 1 秒
- 开局脚边生成物品
- EffectSyncNetwork 未注册服务器 handler
- 注射器收纳盒双臂显示

## v0.3.1 (2026-07-23)

### Bug 修复 / Bug Fixes

- 英文本地化不生效
- 切换语言后物品名称不刷新
- 注射后状态栏不显示
- 技能等级调整反弹

### 变更 / Changes

- Obdolbos 2 重新平衡
