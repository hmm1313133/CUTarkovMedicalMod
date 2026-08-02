# CUTarkovMedicalMod v0.4.0 - 新物品 + 刷新系统改版

**发布日期**: 2026-08-02

---

## 新增物品

### 3 种新针剂
- **Adrenaline（肾上腺素）** `adrenaline`：注射 20ml epinephrine + 10ml oxyline，通过原生液体系统触发效果
- **P22** `p22`：战斗兴奋剂
- **3B-TG** `3btg`：听力 +3db，体力 +0.2/s；2min 后饱食下降，10min 后颤栗

### 2 种新药品
- **双氧水（H2O2）** `h2o2`：对肢体使用，消毒 8 分钟，疼痛随皮肤完整度降低而增加（最低 1 最高 90），可使用 5 次
- **维生素（Multivitamin）** `multivitamin`：维生素补充，多项身体状态恢复

## 世界刷新系统改版

### 针剂刷新
- 移除 WorldContainerLootSpawner 的第一套针剂刷新（25%）
- 仅保留 MedcrateStimSpawner 第二套针剂刷新（30%，0~3 根）
- 新增 adrenaline(权重4)、p22(权重5)、3btg(权重7) 进入针剂刷新池

### 药品刷新
- 药品刷新不再与针剂互斥（医疗箱可同时掉落针剂和药品）
- 新增 h2o2(权重8)、multivitamin(权重10) 进入药品刷新池
- 调整权重：AI-2 9->8、金星 14->10、布洛芬 9->10

## 效果调整

### 双氧水
- 消毒时间 5 分钟 -> **8 分钟**
- 疼痛从固定 +15 -> **随皮肤完整度反比计算**（完整度 100 时疼痛 1，完整度 0 时疼痛 90）

### Obdolbos
- 多次同时注射的不同效果现在**叠加**而非互相覆盖
- 每次注射创建独立的效果控制器实例，各自独立运行

### 3B-TG
- 状态栏格式与其他针剂统一（每个效果单独一行，不再用 `|` 分隔）

## 价格调整

| 物品 | 原价格 | 新价格 |
|------|-------:|-------:|
| 3B-TG | 16 | **13** |
| Adrenaline | 14 | **20** |
| 双氧水 | 6 | **14** |
| 凡士林 | 10 | **6** |
| AI-2 | 7 | **14** |
| 维生素 | 10 | **8** |

## Bug 修复

### Adrenaline 液体注射失效
- 游戏原生液体注册表中肾上腺素的 ID 是 `epinephrine`（化学名）而非 `adrenaline`
- 修复液体 ID 后，原生 `onHealthUse` 回调正常触发

### 双氧水/维生素图标过大
- 根因：物品克隆自 bruisekit（大物品），CUCoreLib `AdjustIconToWorldSize` 用 bruisekit 的 sprite 做基准导致 ppu 偏低
- 修复：调整 `WorldSizeMultiplier`（H2O2=1.04, Multivitamin=1.0），使 worldSize 与 AI-2 一致

### Surv12 手术包体积偏小
- `WorldSizeMultiplier` 从 2.5 调整为 3.5，增大约 40%

---

**完整发布包**: `CUTarkovMedicalMod_v0.4.0.zip`
