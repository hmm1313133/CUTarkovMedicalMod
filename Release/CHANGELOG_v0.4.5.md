# CUTarkovMedicalMod v0.4.5 - 噩梦系统与多人稳定性更新

**发布日期**: 2026-09-02

---

## 新增

### 噩梦系统
- 心情为负时主动睡眠有概率做噩梦：心情越差 / 创伤越高概率越大
- 触发后：惊醒 + 惊恐表情 20s + 流泪 40s + 60s 无法再次入睡 + 心情 -5 + 惊呼台词
- 可在游戏设置（Settings）中开关，并新增状态栏噩梦图标与中英文文本
- **药物免疫**：体内有安眠药（SleepingPills）或抗抑郁药（Antidepressants）成分时不会做噩梦，
  两条触发途径（概率检测 / 原生低心情中断）均豁免——原生中断仍会发生，但表现为普通醒来

### 医疗箱刷新补全
- 医疗箱成功掉落针剂时由 `0~3` 根改为 **必掉 1~3 根**
- 医疗箱针剂权重表加入 **Trimadol（曲马多）**

## 修复

### KrokMP 多人兼容
- 为全部模组注射器/口服药品的 useAction 补充 `KrokMpHelper.ShouldApplyUseEffect` 守卫
  - 多人同步产生的 phantom `UseItem` 不再给远程 body 附加效果控制器
  - 避免远程重复销毁物品镜像、效果双倍应用
- 状态栏图标注入加入噩梦图标入口

### 免疫 Transpiler 健壮化
- `ImmunityReductionPatch` 不再假设 `Body.HandlePeriodicChecks` 中恰好出现 3 次 `stfld immunity`
- 改为扫描全部 `stfld immunity`：
  - 第一个位置前注入 `ImmunityBonusManager` 加成
  - 最后一个位置前注入 `ImmunityReductionManager` 减幅
- 找不到任何目标字段时记录警告并跳过，避免整个补丁抛异常

### Obdolbos 2 副作用
- 副作用阶段结束（`_sideEffectCompleted`）后不再落入持续消耗分支
- 修复饱食/水分 drain 持续到增益结束的问题

### Aquapeps（净水片）
- 配方 `minimumCondition` 由 `0.1f` 调整为 `0.0999f`，修复浮点累积误差导致第 10 次无法使用
- 新增 `RecipeItem.UseItem` Postfix：第 10 次使用后条件归零，确保用完后正常销毁

## 文档与版本
- 更新 README 版本号为 **v0.4.5**
- 修正 README 中与当前实现不一致的数值：
  - Zagustin 防出血 600s / 10min（原误写 180s）
  - M.U.L.E. 负重 +10u、肌肉 -0.1/s（原误写 +15u / -0.2/s）
  - Propital 再生 +0.2 肌肉与表皮/s（原误写 +0.1）
  - 2A2-(b-TG) 负重 +4u（原误写 +7u）
  - 布洛芬抵抗力 +100%、感染降至 10%、20 分钟过量窗口
  - 凡士林表皮 +10（原误写 +5）
  - 双氧水使用方式修正为 5 次耐久（原误写为液体 10ml/2ml）
  - 物资箱掉落 15% / 1~3 药品、医疗箱另含 30% / 1~2 药品
  - 3B-TG 总时长 13min，并补充 RES 经验 +100 永久
- 项目结构补充 `Integration/MedicalItemDefinitions.cs` 与 `MultiPlayerStateSaveProvider.cs`
- 依赖表补充 CUCoreLib 硬依赖
- 修正解决方案说明：当前 sln 为医疗模组项目，武器模组已拆分至独立仓库

---

**完整发布包**: `CUTarkovMedicalMod_v0.4.5.zip`
