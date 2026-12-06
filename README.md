# Casualties: Unknown - Tarkov-Style Medical Mod

> `未知伤亡（Casualties: Unknown）：塔科夫医疗模组`
>
> **v0.6.5** — 面向 **Casualties: Unknown v1.0.2 / CUCoreLib 1.1 / Together-CasualtiesMP 5.5.5 / HarmonyX 2.9** 的器官负担与手术流程修正版

一个为 **Casualties: Unknown** 开发的 BepInEx 模组，将《逃离塔科夫》中的 21 种战斗兴奋剂注射器、16 种医疗物品及其完整医疗系统引入游戏。

> **相关模组：** 枪械/弹药/弹匣系统已拆分至独立模组 [CUTarkovWeaponMod](https://github.com/hmm1313133/CUTarkovWeaponMod)（`com.yourname.cu.tarkovweaponmod`）。
> 武器模组依赖本医疗模组，需同时安装。
> 本模组硬依赖 **CUCoreLib 1.1**（`net.cucorelib`）；多人部分依赖 **Together / CasualtiesMP 5.5.5**。

**v0.6.5**：器官负担与免疫修正、止血按针计费、多处伤口依次缝合、手术包耐久重做。说明见 [Release/CHANGELOG_v0.6.5.md](Release/CHANGELOG_v0.6.5.md)。

**v0.6.0 分层重写**：模拟只在主机、表现只画本机、物品全部是数据定义，删除 38 个物品系统文件。说明见 [docs/ARCHITECTURE_V2.md](docs/ARCHITECTURE_V2.md)、[docs/REWRITE_PLAN_V0.6.md](docs/REWRITE_PLAN_V0.6.md) 与 [Release/CHANGELOG_v0.6.0.md](Release/CHANGELOG_v0.6.0.md)。

**v0.5.0 架构变化（完整说明见 [docs/REFACTOR_PLAN.md](docs/REFACTOR_PLAN.md) 与 [Release/CHANGELOG_v0.5.0.md](Release/CHANGELOG_v0.5.0.md)）：**

| 旧实现 | v0.5.0 |
|--------|--------|
| 8~11 份平行物品 ID 清单 + 38 份复制粘贴注册样板 | `Core/MedicalItemSpec.cs` 单一物品定义源（42 项）+ `[MedicalUse]` / `[MedicalLiquid]` / `[MedicalEffect]` 特性扫描 |
| 反射 `Item.GlobalItems`、`CloneItemInfo`、`Delegate.CreateDelegate` 手工注册 | CUCoreLib 官方 `ItemRegistry` / `LiquidRegistry` / `RecipeRegistry` / `LocaleRegistry` / `ModOptionsRegistry` / `AssetLoader` / `DropPool` |
| 2 个 IL Transpiler 注入 `HandlePeriodicChecks`（v0.4.6 事故根因） | `CCLBody` 官方公式贡献 + 稳定的 Postfix，零 Transpiler |
| 4 套自定义 SaveProvider + 旧档迁移层 | `BodyStatus`（`MedicalEffectStatus`）+ 自描述状态序列化；旧档只保证不崩，效果可丢 |
| 4~6 套多人补丁层 + 反射 Together 内部类型 | 主机唯一权威 + 单一 `SyncEnvelope`（`MedicalSync`）走 CUCoreLib `MultiplayerApi` |
| Buff 图标直接操作 `MoodleManager` 内部列表 | `MoodleRegistry.AddMoodle` |
| 补齐 3 个真实 NPE、空 catch、可伪造的手术请求、内存泄漏、Harmony003 | — |

## 目录

- [功能概览](#功能概览)
- [21 种针剂一览](#21-种针剂一览)
- [医疗物品一览](#医疗物品一览)
- [项目结构](#项目结构)
- [核心架构](#核心架构)
- [原生游戏系统](#原生游戏系统)
- [构建与部署](#构建与部署)
- [分支与提交](#分支与提交)
- [配置项](#配置项)
- [调试热键](#调试热键)
- [技术要点](#技术要点)
- [依赖](#依赖)

## 功能概览

| 功能 | 说明 |
|------|------|
| 21 种自定义针剂 | 每种针剂有独立的 ItemKey、ItemInfo、useAction 委托和效果控制器；无临时技能等级增加 |
| 16 种医疗物品 | 急救包（BandageMinigame）、手术包（自动检测）、药膏/药片（液体系统）、骨折夹板、净水片 |
| 可穿戴容器 | 注射器收纳盒（手臂槽位，100% 负重减免，只收纳 mod 针剂） |
| 开局发放 | 默认不发放（可通过配置 MinItems/MaxItems 开启）；MaxItems=0 时完全跳过（含保证针剂） |
| 世界战利品 | 医疗物品在世界中刷新 |
| 容器掉落 | 医疗箱 30% 掉 1~3 根针剂（含曲马多）且另有 30% 掉 1~2 药品；物资箱 15% 掉 1~3 药品；尸体 15% 掉 1 药品；空投舱 15% / 空投胶囊 20% 各掉 1 根针剂 |
| 智力识别系统 | 所有物品支持原生 Recognition 系统，智力不足时隐藏名称和效果 |
| 多语言支持 | 中/英双语 I18n 系统，通过 Lang 文件夹下的 JSON 加载 |
| 外部模组集成 | I18n 支持外部翻译注入；ConsoleSpawnPatch 支持外部物品配置回调 |
| Buff 指示器 | 通过原生 MoodleManager 显示针剂效果图标和倒计时 |
| 管视效果 | URP Vignette 后处理实现暗角遮罩，部分针剂副作用触发 |
| 注射器音效 | 自定义 `med_stimulator_use.wav` 音效，使用时播放 |
| 悬停描述 | 按住 SHIFT 展开物品效果详情，不按则仅显示简介 |
| 噩梦系统 | 心情为负时主动睡眠有概率做噩梦（心情越差/创伤越高概率越大）：惊醒 + 惊恐表情 + 流泪 + 60s 无法再睡 + 心情 -5；可在游戏设置中关闭 |
| 控制台 Spawn | 控制台 `spawn` 命令支持所有自定义物品 ID |
| 假肢兼容 | 治疗/手术/夹板/AI-2 对假肢无效（与原版 bruisekit 一致）；消毒/清洁类仍可对假肢使用 |
| 多人兼容 | 主机唯一权威：效果状态通过 `BodyStatus` 由 CUCoreLib 官方同步；所有器官/手术/假肢/剂量请求经单一 `MedicalSync` 通道；世界掉落仅主机生成 |
| 启动自检 | `MedicalDiagnostics` 校验 42 个图标、36 个使用入口、23 个效果控制器、5 个液体构建器、5 个 ModOption 与 Harmony 补丁数；失败项写入启动报告 |

## 21 种针剂一览

| # | 针剂 | ItemKey | 定位 | 增益 | 副作用 | 持续 |
|---|------|---------|------|------|--------|------|
| 1 | **eTG-c** | `etg_c` | 再生兴奋剂 | 每部位 +1 肌肉/s，血容量 +20ml/s 至 5L | 60s 后：每秒 -1 饱食/水分，胸口 +40 疼痛，STR 经验 -200 永久 | 60s + 20s debuff |
| 2 | **Zagustin** | `zagustin` | 止血剂（紫针） | 立即止血 + 600s 防出血 | 血液粘稠度 +50，前 120s 每秒 -0.3 水分 | 600s（10min） |
| 3 | **Morphine** | `cu_morphine` | 止痛剂 | 原生 Painkillers 止疼（opiateAmount=100） | 一次性 -10 饱食 / -15 水分 | ~300s |
| 4 | **SJ12** | `sj12` | 体温调节 | 体温每秒 -0.05°C（下限 -4°C），每秒 +0.2 饱食/水分 | +4 患病，-2kg；增益后体温每秒 +0.15°C（上限 +4°C） | 600s + 120s debuff |
| 5 | **M.U.L.E.** | `mule` | 负重增强 | 负重上限 +10（`CCLBody.MaxEncumberance` 官方贡献） | +10 患病，每秒 -0.1 肌肉/s（25min），意识 ≤90 | 2400s（40min） |
| 6 | **Propital** | `propital` | 再生兴奋剂 | 每部位 +0.2 肌肉/s +0.2 表皮/s，阿片 +20 | +10 患病；3min 后 RES/STR 永久 -90 经验值；10min 后管视+震颤 5min | 900s（15min） |
| 7 | **SJ1** | `sj1` | 耐力强化 | 耐力上限 +10%、耐力恢复 +50%，阿片镇痛 +5 | +10 患病，每秒 -0.1 饱食/水分 | 300s（5min） |
| 8 | **SJ6** | `sj6` | 耐力强化 | +20% 耐力上限，+20% 移动速度，+20% 跳跃速度 | +25 患病，10min 后管视+震颤 5min，15min 后 STR/RES 经验 -90 永久 | 900s（15min） |
| 9 | **SJ9** | `sj9` | 体温抑制 | 体温锁定 31°C | +15 患病，RES 永久 -200 经验值；10min 后胸口疼痛+肌肉损伤 10min | 1200s（20min） |
| 10 | **PNB** | `pnb` | 肌肉修复 | 指甲恢复满值，2min 内 +0.2 肌肉/s | 增益后 STR 永久 -200 经验值，震颤 60s | 300s + 60s debuff |
| 11 | **Obdolbos** | `obdolbos` | 赌命鸡尾酒 | 随机触发 8 种效果之一（含猝死） | 每次不同 | 随机 |
| 12 | **Obdolbos 2** | `obdolbos2` | 永久强化 | 永久 STR/RES/INT +350 经验值，负重 +10u（永久） | -20% 耐力恢复，-20% 耐力上限（30min）；5min 后饱食/水分 -0.1/s + 头/胸肌肉 -0.5/s（5min） | 1800s（30min） |
| 13 | **Blue Blood** | `blueblood` | 人造血/解毒 | 止血+防出血 120s，毒素 -70%，辐射 -10Gy | 延迟 3min 后免疫力 -40（60s），33% 呕吐，-0.3 饱食/s | 120s + 60s debuff |
| 14 | **xTG-12** | `xtg12` | 解毒剂 | +70 免疫力，毒素清零，感染 -95%（2min），败血 -70（2min） | 3min 时 20% 呕吐；5min 后颤栗 1min | 300s + 60s debuff |
| 15 | **Mildronate** | `mildronate` | 心脏保护 | 纤颤 -20%，+10% 耐力上限，+50% 耐力恢复 | 前 15min 每秒 -0.1 饱食/水分 | 1500s（25min） |
| 16 | **2A2-(b-TG)** | `2a2btg` | 负重增强 | 负重 +4u，心情 +5 | 前 15min 每秒 -0.1 水分 | 1200s（20min） |
| 17 | **R1E** | `r1e` | 军用兴奋剂 | 心情+15；3min 内脑部治疗（大脑完整度+30、创伤-40）；1min 内患病-65、听力损失-50；5min 内治疗中风-200 | 延迟30s后饱食-1/s、体重-0.04kg/s（1min）；延迟2min后20%几率心脏纤颤+10 | 300s（5min） |
| 18 | **Trimadol** | `trimadol` | 镇痛兴奋剂 | 阿片镇痛 +30，耐力每秒 +1（上限100） | 延迟 5s 后每秒 -0.2 饱食/水分 | 360s（6min） |
| 19 | **Adrenaline** | `adrenaline` | 肾上腺素 | 注射 20ml epinephrine + 10ml oxyline（原生液体效果） | - | 一次性 |
| 20 | **P22** | `p22` | 战斗兴奋剂 | 战斗增益效果 | 延迟副作用 | - |
| 21 | **3B-TG** | `3btg` | 感知增强 | 听力 +3db，体力 +0.2/s，RES 经验 +100 永久 | 2min 后饱食 -0.1/2s（2min）；10min 后颤栗（3min） | 13min（正面 10min） |

## 医疗物品一览

| # | 物品 | ItemKey | 模板 | 使用方式 | 效果 | 副作用 |
|---|------|---------|------|----------|------|--------|
| 1 | **AI-2** | `ai2` | syringe | 贴肢 SyringeMinigame（100ml，每次10ml） | 辐射 -1Gy，阿片 +0.2，内出血 -2（每10ml） | +3 患病，-10% 免疫力，-1 饱食/水分 |
| 2 | **Grizzly** | `grizzlykit` | bruisekit | 贴肢 BandageMinigame | 大幅止血+骨折恢复+脱臼恢复+表皮+肌肉恢复+消毒（每整圈 10s），耐久极高 | 重量 3u（很重） |
| 3 | **AFAK** | `afak` | bruisekit | 贴肢 BandageMinigame | 中幅止血+骨折/脱臼恢复+表皮恢复，耐久较高 | - |
| 4 | **IFAK** | `ifak` | bruisekit | 贴肢 BandageMinigame | 中幅止血+骨折/脱臼恢复+表皮恢复，耐久中等 | - |
| 5 | **Salewa** | `salewa` | bruisekit | 贴肢 BandageMinigame | 中幅止血+骨折/脱臼恢复+表皮恢复，耐久很高 | - |
| 6 | **Salewa（保温）** | `salewa` | - | 胸部+体温<30°C 时触发 | 绷带变卡其色，体温回升至 36°C | - |
| 7 | **CMS 手术包** | `cms` | bruisekit | 贴肢自动检测 | 拔弹片(ShrapnelMinigame)/复位脱臼(DislocationMinigame)/加速50%骨折恢复(+50疼痛) | - |
| 8 | **Surv12 手术包** | `multitool` | bruisekit | 贴肢自动检测 | 拔弹片/复位脱臼/加速90%骨折恢复(+30疼痛)，耐久很高 | - |
| 9 | **金星药膏** | `goldenstar` | bruisekit | 贴肢（10ml，每次2ml） | 消毒 30s，延迟止痛 15s（疼痛降至10%） | 表皮 -5，心情 -5，意识清醒度降低 10s |
| 10 | **凡士林** | `vaseline` | bruisekit | 贴肢（10ml，每次2ml） | 脏污度 -2，表皮 +10，手部使用爪子 +10 | - |
| 11 | **力百汀** | `libatine` | bruisekit | 物品栏饮用（2ml，1次） | 抵抗力 +80 持续5min，1min内感染降至60% | 心情 -3，5/7/10min各5%概率呕吐 |
| 12 | **布洛芬** | `ibuprofen` | bruisekit | 物品栏饮用（10ml，每次2ml） | 抵抗力+100%、耐力恢复+20% 持续7min；1min 内感染降至 10%；中幅止痛；体温-2°C | 心情-3，7/10min各10%呕吐；20min内二次服用触发过量（过量后连续服用可能致死） |
| 13 | **铝固定夹板** | `alusplint` | splint | 贴肢 | 骨折夹板5min，骨折愈合加快约三倍（4次使用） | 取下不返还物品 |
| 14 | **Tigzresq 夹板** | `tigzresq` | splint | 贴肢 | 骨折夹板6min，骨折愈合加快约三倍（6次使用） | 取下不返还物品 |
| 15 | **双氧水** | `h2o2` | bruisekit | 贴肢直接使用（5 次耐久） | 消毒 8min，疼痛随皮肤完整度降低而增加（最低1最高90） | - |
| 16 | **维生素** | `multivitamin` | bruisekit | 物品栏使用 | 维生素补充，多项身体状态恢复 | - |
| 17 | **净水片** | `aquapeps` | bruisekit | 配方界面消耗耐久 | 净化地下水：10% 耐久 + 100ml 地下水 → 100ml 饮用水（每片 10 次） | - |

### 可穿戴容器

| # | 物品 | ItemKey | 模板 | 装备槽位 | 效果 |
|---|------|---------|------|----------|------|
| 1 | **注射器收纳盒** | `injectorbox` | bruisekit | 手臂（arms） | 负重减免100%，容量1u，只收纳 mod 针剂；不腐坏不消耗耐久；合成配方需 INT 10 |

## 项目结构

```
CUTarkovMedicalMod/
├── CUTarkovMedicalMod.csproj          # net48 / C# latest / Nullable enable / 资源复制
├── Plugin.cs                          # BepInEx 入口：分阶段 Run(...) + PatchAllIsolated + 启动报告
├── Core/                              # v0.5 新架构（唯一定义源、官方 API 封装、状态与同步）
│   ├── MedicalItemSpec.cs             # ★ 单一物品定义源：42 个 MedicalItemSpec + 分组/权重表
│   ├── MedicalUseAttribute.cs         # [MedicalUse] / [MedicalLiquid] / [MedicalEffect] / IMedicalEffectController
│   ├── MedicalRegistrar.cs            # ★ 一次性官方注册（Item/Liquid/Recipe/Locale/ModOptions/DropPool）
│   ├── MedicalConfig.cs               # BepInEx Config + ModOptionsRegistry 双写（5 个选项）
│   ├── MedicalAssets.cs               # AssetLoader 图标/音效缓存
│   ├── MedicalLocalization.cs         # LocaleRegistry 物品名/描述
│   ├── MedicalEffects.cs              # 反射扫描 [MedicalEffect]；效果控制器注册表
│   ├── MedicalEffectStatus.cs         # ★ [StatusOptions] BodyStatus（主机权威、可存档/同步）
│   ├── MedicalEffectBridge.cs         # 每 Body 一个：采集快照 / 按 Revision 还原 / 应用公式
│   ├── MedicalStateSerializer.cs      # 自描述反射序列化（标量/Vector/Color/Dictionary<Limb,float>）
│   ├── MedicalFormula.cs              # ★ CCLBody 官方公式贡献 + 免疫力 Postfix
│   ├── MedicalSync.cs                 # ★ 单一 SyncEnvelope(v3) + MultiplayerApi 通道
│   ├── MedicalMoodles.cs              # MoodleRegistry.AddMoodle
│   ├── MedicalDiagnostics.cs          # 启动一致性自检 + Harmony 补丁报告
│   ├── MedicalBootstrap.cs            # Body.Start Postfix → 挂载 MedicalEffectBridge
│   ├── MedicalExecution.cs            # 会话 id / 主机权威判定 / useAction 守卫
│   └── Net48Polyfills.cs              # IsExternalInit（net48 支持 init 访问器）
├── Framework/                         # 玩法实现与必要的游戏逻辑补丁
│   ├── *ItemSystem.cs (38)            # 每个物品一个文件：useAction / EffectController / 液体 / Hover 补丁
│   ├── MedicalAuthorityService.cs     # 门面 → MedicalExecution / MedicalSync
│   ├── KrokMpHelper.cs                # 门面 → MultiplayerApi
│   ├── EffectBackup.cs                # 门面 → pid/body 解析（兼容旧调用）
│   ├── MedicalCompat.cs               # 旧 KrokMpHealthSyncPatch / CoroutineRunner 兼容垫片
│   ├── StimBuffIndicator.cs           # 门面 → MedicalMoodles
│   ├── MedAudioCache.cs / ItemI18nRegistry.cs   # 门面 → MedicalAssets / MedicalLocalization
│   ├── MedicalCatalog.cs（MedicalFramework.cs）# DefaultItems 从 MedicalItems 派生
│   ├── ConsoleSpawnPatch.cs           # 控制台 spawn / 物品 ID→预制体（从 MedicalItems 派生）
│   ├── WorldContainerLootSpawner.cs / MedcrateStimSpawner.cs  # 权重表从 MedicalItems 派生
│   ├── RecipePatch.cs                 # RecipeRegistry 官方配方 + 净水片精度修复 Postfix
│   ├── OrganDoseSync.cs / OrganRepairSync.cs / ProsthesisInstallSync.cs / LimbProcedureSync
│   │                                  # 全部经 MedicalSync 单一通道
│   ├── OrganFunctionSaveProvider.cs   # 器官状态官方 SaveProvider
│   ├── OrganRepairMinigame.cs / SurgeryMenuMinigame.cs / ProsthesisInstallMinigame.cs
│   ├── NightmareSystem.cs             # 噩梦玩法（开关由 MedicalConfig 官方注册）
│   ├── ImmunityReductionManager.cs    # 4 个 BonusManager（不再含 Transpiler）
│   └── …（Hover / 液体 / 假肢 / 管视 / 音效 / 更新通知等游戏逻辑补丁）
├── Lang/                              # 中英文翻译 JSON
├── Assets/                            # *.png / *.webp 图标与 *.wav 音效
└── Integration/（已删除）             # 旧 CUCoreLibMode / MedicalItemDefinitions / 4 套 SaveProvider
```

> **已删除的 23 个文件**：`Integration/CUCoreLibMode.cs`、`MedicalItemDefinitions.cs`、
> `AuthoritativeMedicalSaveProvider.cs`、`MultiPlayerStateSaveProvider.cs`、
> `LegacyMedicalStateMigration.cs`、`Framework/Eff.cs`、`MedicalEffectStateSchema.cs`、
> `MedicalBonusLedger.cs`、`MedicalTemplateFactory.cs`、`MedicalUseActionRepair.cs`、
> `CustomItemUsePatch.cs`、`MedicalUseRequestSync.cs`、`TogetherMpTransport.cs`、
> `KrokMpStateBridge.cs`、`KrokMpHealthSyncPatch.cs`、`KrokMpLiquidSyncPatch.cs`、
> `QolMpSaveCompat.cs`、`MedicalFieldProtection.cs`、`MedicalMindwipeAuthorityPatch.cs`、
> `MedicalDisconnectSnapshotPatch.cs`、`NetworkItemLifecycle.cs`、`StimUseProbe.cs`、
> `SpawnDiagnostics.cs` 等。

## 核心架构

### 启动流程（`Plugin.Awake`，每个阶段独立 try/catch + 自检报告）

```
Plugin.Awake()
  ├─ tunnel vision         SkillEffectHelper.InitializeTunnelVision()
  ├─ config                MedicalConfig.Initialize(this)  → 5 个 ModOption
  ├─ assets                MedicalAssets.Initialize(this)
  ├─ registration          MedicalRegistrar.RegisterAll(Settings)
  │    ├─ 扫描 [MedicalUse] / [MedicalLiquid] / [MedicalEffect]
  │    ├─ ItemRegistry.BeginOwnerRegistration / Register(42 项)
  │    ├─ LiquidRegistry × 5、RecipeRegistry × 2
  │    ├─ LocaleRegistry / ModOptionsRegistry / AssetLoader / DropPool
  │    └─ OrganSupportItems.Register()
  ├─ effect self-check     MedicalEffects.SelfCheck()（诊断 23 个控制器契约）
  ├─ consistency checks    MedicalDiagnostics.Validate()
  ├─ harmony patches       PatchAllIsolated(harmony)  ← 逐类 try/catch，避免 v0.4.6 事故
  ├─ sync handlers         MedicalSync.Install() + 4 个 Sync Kind 注册
  ├─ multiplayer sync      MedicalAuthorityService.Install()
  ├─ nightmare             NightmareSettings.RegisterSettings()
  └─ startup report        MedicalDiagnostics.ReportStartup()
```

`PatchAllIsolated` 必须保留：HarmonyX 2.9 的 `Harmony.PatchAll(Assembly)` 仍是
`AccessTools.GetTypesFromAssembly(assembly).Do(type => CreateClassProcessor(type).Patch())`，
**没有**逐类异常隔离；一个 patch 抛异常会中断后续所有 patch。v0.4.5 的
`MuleEncumberancePatch.Transpiler` 就因此让 36 个后续补丁没装上。

### 物品注册：单一定义源

`Core/MedicalItemSpec.cs` 是唯一的物品 ID / 预制体 / 图标 / 标签 / 权重 / 掉落池 /
配方 / 效果 id 来源。`MedicalRegistrar.BuildInfo` 从一条 `MedicalItemSpec` 构造
`CustomItemInfo` 并交给官方 `ItemRegistry.Register(id, info, icon)`：

- `[MedicalUse("xxx")]` / `[MedicalUse("xxx", onLimb: true)]` → `ItemInfo.Use` / `UseLimb` 委托
- `[MedicalLiquid("xxx_liquid")] BuildLiquidInfo()` → `LiquidRegistry.Register`
- `[MedicalEffect("xxx")]` → 效果控制器注册表
- `MedicalItems.LootGroupOf/LootWeight(id)` → 容器掉落权重（唯一表）
- `MedicalCatalog.DefaultItems` / `ConsoleSpawnPatch.CustomItemPrefabs` / `OrganSupportItems` 全部派生自 `MedicalItems.All`

过去 38 份 `EnsureRegisteredInItemTable()` 复制粘贴样板、反射 `Item.GlobalItems`、
`CloneItemInfo`、`EtgStimRegistryPatch`（`Item.SetupItems` Postfix 重新注册）已移除。

### 使用流程

```
玩家点击针剂 / 在肢体上使用医疗包
  -> Body.UseItem / Body.UseItemOnLimb
    -> ItemInfo.Use / UseLimb 委托（由 [MedicalUse] 绑定）
      -> XxxUseAction / XxxLimbAction
        -> MedicalExecution.ShouldApplyUseEffect(body, item)   # 主机权威守卫
        -> XxxEffectController.ActivateOrRefresh() 或 MinigameBase.StartMinigame(...)
        -> MedicalEffectBridge 每秒把控制器快照写入 MedicalEffectStatus
```

### 效果状态：BodyStatus（主机权威）

`MedicalEffectStatus : BodyStatus` 带
`[StatusOptions(Key="cutarkovmedical.effects", SaveEnabled=true, ClientAuthoritative=false)]`：

- `Dictionary<string, JObject> Controllers` + `int Revision` + `string Signature`
- `MedicalStateSerializer` 自描述反射序列化，无需为每个效果手写 `Eff.Ctrl` / `Eff.ESD` / `MedicalEffectStateSchema.Fields` / `Eff.Res` 四套映射
- 主机每 1 秒采集一次；快照变化才递增 `Revision`
- 客户端检测到 `Revision` 变化即销毁并按快照重建控制器
- 存档/联机同步由 CUCoreLib `BuiltInBodyStatusSaveProvider` + `StatusRegistry` 官方机制负责
- 旧档 `LegacyMedicalStateMigration` 已删除：旧格式被忽略（不崩溃），效果可丢失

### 公式贡献：CCLBody（零 Transpiler）

`MedicalFormula.Apply(body)` 通过 `CCLBody.Use(body)` 写入官方
`BodyFormulaData` 贡献字典：

| 贡献 | 来源 |
|------|------|
| `Immunity` | `ImmunityBonusManager.GetTopBonus(body)` |
| `MaxEncumberance` | `MuleEncumberancePatch.GetEncumberanceBonus(body)` |
| `MaxSpeed` / `JumpSpeed` / `AveragePain` / `TotalEncumberance` | 0（保留扩展位） |

免疫力减幅由 `MedicalImmunityReductionPostfix`（`HandlePeriodicChecks` 稳定 Postfix）
以 `Mathf.Max(0f, immunity - reduction)` 应用。**两个冲突的 `HandlePeriodicChecks`
Transpiler 已删除**——它们与 CUCoreLib `BodyFormulaPatches.Transpiler` 争夺同一 IL，
且游戏 v1.0.2 的 IL 变化会让注入位置失效。

### 多人：主机唯一权威 + 单一 SyncEnvelope

```
客户端意图 → MedicalSync.Submit(kind, payload, pid)
           → SyncEnvelope { ver=3, session, revision, pid, kind, payload }
           → "cutarkovmedical.sync.v3" (MultiplayerApi.SendToServer)
主机       → MedicalSync.OnServerMessage → _serverHandlers[kind](payload)
           → 校验 + 结算 → MedicalSync.Broadcast(kind, result, pid)
```

- `Submit` 自动判断：联机客户端发给主机；单机/主机直接本地执行服务端逻辑
- 4 个 Kind：`organ.dose` / `organ.repair` / `prosthesis.install` / `limb.proc`
- `RegisterClientHandler` 供客户端接收广播
- `MultiplayerApi.ResolveKrokMpType` / `FindKrokMpMember` / `FindKrokMpMethod` 取代硬编码反射类型名
- 旧 `TogetherMpTransport`（签名不匹配）、`KrokoshaCasualtiesMP.*` 死分支、
  `MedicalAuthorityService.Ready` 反射、`QoL_Unknown` 兼容层全部删除
- **主机侧校验加固**：手术请求缺 `int` 字段一律拒绝（旧实现 `?? 99` 放行）

### 外部模组集成接口

| 接口 | 位置 | 用途 |
|------|------|------|
| `I18n.RegisterExternalLangDir(dir)` | I18n.cs | 外部模组注入翻译目录 |
| `ConsoleSpawnPatch.ExternalItemConfigurer` | ConsoleSpawnPatch.cs | 外部物品配置回调 |
| `ConsoleSpawnPatch.CustomItemPrefabs` | ConsoleSpawnPatch.cs | 物品 ID→预制体（现从 `MedicalItems` 派生） |
| `InternalsVisibleTo("CUTarkovWeaponMod")` | csproj | 暴露 internal 成员 |

## 原生游戏系统

| 系统 | 关键字段/方法 | 模组使用方式 |
|------|-------------|-------------|
| **疼痛** | `Body.averagePain`、`Limb.pain`、`Painkillers` 组件 | 吗啡注入 `opiateAmount`，原生系统自动降低 `limb.pain` |
| **体温** | `Body.temperature`、`HandleBodyTemperature()` | SJ12 渐进降温/升温（0.05°C/s）；SJ9 锁定 31°C；Salewa 低温保温；布洛芬 -2°C |
| **负重** | `Body.maxEncumberance`、`BodyFormulaData` | 通过 `CCLBody.MaxEncumberance` 官方贡献追加（M.U.L.E. +10、2A2-(b-TG) +4u、Obdolbos2 +10u），不再注入 IL |
| **耐力** | `Body.stamina`、`staminaStrength` 曲线 | Mildronate/SJ1/Ibuprofen 通过 StaminaBonusManager；SJ6 通过 StaminaCapBonusManager；Trimadol 直接操作 stamina |
| **技能** | `Skills.STR/RES/INT`、`AddExp()` | PNB/Propital/SJ9/eTG-c/SJ6 永久降低经验值；Obdolbos2/Obdolbos 永久提升经验值 |
| **智力识别** | `Recognition.min`、`recognizable` | 所有物品设置智力要求；Hover Patch 检查 recognizable |
| **出血** | `Limb.bleedAmount`、`blockedBleeding` | Zagustin/Blue Blood/急救包控制 |
| **骨折/脱臼** | `Limb.boneHealTimer`、`Limb.dislocated` | 急救包加速恢复；CMS/Surv12 手术治疗 |
| **弹片** | `Limb.shrapnel`、`ShrapnelMinigame` | CMS/Surv12 自动检测并启动镊子 minigame |
| **感染** | `Limb.infectionAmount` | 力百汀降至 60%；布洛芬降至 15% |
| **毒素/辐射** | `Body.venomCurrent`、`Body.radiationSickness` | Blue Blood/xTG-12 清除；AI-2 每次降辐射 |
| **免疫力** | `Body.immunity`、`BodyFormulaData` | `CCLBody.Immunity` 贡献 + 稳定 Postfix 减幅（零 Transpiler） |
| **Moodle** | `MoodleRegistry.AddMoodle()` | `MedicalMoodles` 官方 API，带 key 与 holdSeconds |
| **液体系统** | `LiquidRegistry`、`WaterContainerItem` | AI-2/力百汀/布洛芬/金星/凡士林经 `[MedicalLiquid] BuildLiquidInfo()` 官方注册 |
| **Minigame** | `BandageMinigame`、`SyringeMinigame`、`ShrapnelMinigame`、`DislocationMinigame` | 医疗包/手术包/注射器接入原生小游戏 |
| **震颤** | `Body.miscShakeIntensity` | SkillEffectHelper.AddStimulantTremor |
| **管视** | `TunnelVisionOverlay` (URP Vignette) | Propital/SJ6 副作用触发 |

## 构建与部署

### 目标环境（v0.5.0 验证基线）

| 组件 | 版本 |
|------|------|
| 游戏 | Casualties: Unknown **v1.0.2** |
| Unity | 2022.3.62.9860879 |
| BepInEx | 5.4.23.5 |
| CUCoreLib | **1.1**（`CUCoreLib.dll` 1.1.0.0） |
| Together / CasualtiesMP | **5.5.5**（`BepInEx/plugins/Together/CasualtiesMP.dll`） |
| HarmonyX | 2.9.0.0（`0Harmony.dll`） |
| 编译 | .NET SDK 8.0.428 / `net48` / C# latest / Nullable enable |

### 配置游戏路径

`vars.targets` 的 `BaseGamePath` 指向游戏安装目录。v0.5.0 起目标为**正式版**
（目录名 `Casualties Unknown`，不再是 `Casualties Unknown Demo`），本仓库当前值为
`E:/SteamLibrary/steamapps/common/Casualties Unknown`。

> ⚠ `BaseGamePath` 是**本机绝对路径**，每个人 clone 后都要改成自己的安装位置，
> 否则 `GameAssembliesDir` / 自动部署目录都会指错。该文件按仓库惯例随分支提交，
> 请勿直接把仓库里的盘符当成通用配置。

### 构建

```powershell
$d = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$env:DOTNET_ROOT = $d; $env:PATH = "$d;$env:PATH"
& (Join-Path $d 'dotnet.exe') build .\CUTarkovMedicalMod\CUTarkovMedicalMod.csproj -c Release
```

**验收标准：`0 Error(s) / 0 Warning(s)`**（baseline 为 39 警告 / 0 错误）。
`.devtools/env.ps1` 因执行策略无法直接加载，故用上面的手动环境变量方式。

构建成功后 MSBuild 自动复制到
`{BaseGamePath}/BepInEx/plugins/CUTarkovMedicalMod/`（DLL + `Framework/Assets/` + `Lang/`）。

> ⚠ **部署注意**：游戏目录里曾同时存在
> `BepInEx/plugins/CUCoreLib.dll` 与 `BepInEx/plugins/Together/CUCoreLib.dll`，
> BepInEx 会打印 `Skipping [CUCoreLib 1.1] because a newer version exists (CUCoreLib 1.1)`。
> 请只保留一份 CUCoreLib，并确认 `LogOutput.log` 中出现医疗模组启动阶段日志。
> 启动后检查 `[MedicalStartup]` / `MedicalDiagnostics.ReportStartup()` 输出的自检报告。

### 静态验证约束

本次升级按用户要求**只做静态分析**：依据是反编译签名（`.devtools/decompiled/`、
`.devtools/api/`）+ 编译期检查 + 启动自检日志，不依赖实机联机验证。
`docs/REFACTOR_PLAN.md` 记录了每一处需要实机确认的点。

五轮日志驱动的 hotfix 之后另有一次**设计层面复盘**：
[docs/DESIGN_REVIEW_2026-11-29.md](docs/DESIGN_REVIEW_2026-11-29.md) 判断了「代码 bug 还是设计缺口」，
给出状态 / 上下文 / 显示 / 定义四层收敛方案与 P0–P4 分期，并列出全库同类问题清单。
该轮**未修改生产代码**，仅确立方案。

2026-12-01 对架构做了重新评估：[docs/ARCHITECTURE_V2.md](docs/ARCHITECTURE_V2.md)。
核实 Together / CUCoreLib 反编译源码后，上一版 P1–P4 的两条关键前提不成立，
新方案改为按「输入 / 主机模拟 / 复制 / 本机表现」分层重写框架，并把物品效果改为数据定义、逐批迁移。
该方案等待确认，尚未实施。

### 本地回归测试

[tests/README.md](tests/README.md) 提供一套**离线可跑**的 net8.0 测试：零 NuGet 包、
不引用 Unity / 游戏 / CUCoreLib 程序集，通过 `<Compile Link>` 直接编译主项目里的纯逻辑源码。

```powershell
dotnet run --project tests/CUTarkovMedicalMod.Tests/CUTarkovMedicalMod.Tests.csproj -c Release
```

当前 **44 条用例全绿**（9 条纯逻辑 + 35 条源码静态规则，含 5 条 P0 结构性断言），
退出码 0/1 可直接挂 CI。

**P0 清障已落地**（修订记录 F）：删除 7 个死文件约 1617 行、32 处空调用与全部空门面，
活类型 `MedicalGrantRequest` 迁为独立文件；启动报告新增 DLL SHA256 指纹，
两端日志可直接比对是否部署了同一份 DLL。纯删除与等价替换，玩法逻辑未变。
P1 状态收敛尚未开始，需要新 DLL 的双端日志作为基线。
先以红灯记录待修项、修完转绿，每条规则对应一次真实故障。测试覆盖不了运行时与
联机时序，边界说明见 tests/README.md；未修的架构级风险见
[docs/AUDIT_2026-11-28.md](docs/AUDIT_2026-11-28.md)。

### 分支与提交

v0.5.0 重构提交在分支 **`refactor/v0.5.0-cucorelib1.1`**（基于 `main`，已推送到 `origin`）：

```powershell
git fetch origin
git checkout refactor/v0.5.0-cucorelib1.1
```

提交范围：`Core/` 新架构（17 个文件）、38 个 `*ItemSystem.cs` 的特性标记化与
旧注册样板清理（净删 5361 行）、23 个死文件删除、多人/存档/公式层收敛、
`Plugin.cs` 重写、文档与版本号（`0.5.0`）。

> `vars.targets` 与 `.gitignore` 是工作区既有改动，一并纳入该分支；
> 其中 `BaseGamePath` 为本机路径，请按上节说明自行调整。

**后续修订**：该分支上另有五次修复提交：

- **修订记录 A**（单机日志）：`SpriteScale` 误用导致物品放大、官方 DropPool
  小数频率被取整为 0、`goldenstar` 效果自检误报。
- **修订记录 B**（联机双端日志：客户端 1544 行 / 主机 4362 行）：
  图标 PNG 尺寸不一致导致部分物品仍偏大、跨体治疗时健康面板/物品作用对象
  错用本地 body、旧 `localHealer` 反射守卫让客户端打不开手术菜单、
  `SurgeryMenuMinigame` 的 `KeyNotFound` 兜底与堆栈日志。
  大日志采用「两个子代理并行定向 grep + 主代理关键行交叉验证」读取，不整份载入。
- **修订记录 C**（全库盘查）：三个只读子代理分块审计 111~114 个 `.cs`，确认
  「跨体 body 误用 / 旧联机权威判定」不是孤例，另修 8 项明确 bug；更正
  `KeyNotFound` 根因为 Together 5.5.5 自身 `MinigameMPManager`；建立本地测试用例库。
  完整报告见 [docs/AUDIT_2026-11-28.md](docs/AUDIT_2026-11-28.md)。
- **修订记录 D**（实机反馈）：客机打针时主机右下角显示客机的 buff。根因是
  `ContextBody` 恒 null 导致所有 body 的 buff 混进同一个静态表；补回控制器 /
  `useAction` 的 body 上下文注入，并让 `AddBuffs()` 只渲染本地玩家的桶。
- **修订记录 E**（双端日志：客机 5671 行 / 主机 8365 行）：肝/肾手术小游戏无法触发、
  客机跨体使用物品、物品同步不一致、注射环节退出。定位到「客机读不到权威器官状态」、
  「手术药 `usable=false` 被 Together SERVER DENY」与「minigame 切换静默退出」三类根因，
  修复 6 项并补上部署可观测日志。详见 [CHANGELOG_v0.5.0.md](Release/CHANGELOG_v0.5.0.md)。

完整证据与待实机复核项见 [CHANGELOG_v0.5.0.md](Release/CHANGELOG_v0.5.0.md)
的「修订记录 A / B / C / D / E」。

## 配置项

v0.5.0 用 `Core/MedicalConfig.cs` 统一注册 5 个选项（BepInEx Config + CUCoreLib
`ModOptionsRegistry` 双写，官方负责菜单、本地化、存档与联机同步）：

| 选项 ID | 类型 | 默认值 | 说明 |
|---------|------|--------|------|
| `cutarkovmedical.enable` | bool | `true` | 模组总开关 |
| `cutarkovmedical.debug` | bool | `false` | 调试日志 |
| `cutarkovmedical.loot` | bool | `true` | 世界战利品生成 |
| `cutarkovmedical.spawnmult` | float | `1.0` | 刷新频率倍率 |
| `cutarkovmedical.nightmare` | bool | `true` | 噩梦系统（同时驱动 `NightmareSystem.Enabled`） |

> 旧的 `FeatureMode` / `CompatibilityMode` / `UseExternalContentFile` /
> `AutoCreateContentFile` / `StartingLoadout.*` / `Distribution.*` / `LogGeneratedPlans`
> 配置已移除：JSON 内容文件、发放计划、兼容模式探测全部被官方注册与主机权威模型取代。
> 旧配置文件残留的键会被忽略，不会导致启动失败。

## 调试热键

| 按键 | 功能 |
|------|------|
| `F7` / `小键盘7` | 输出运行时状态（模组初始化、模式、KrokMP、手持物品） |

## 技术要点

### 物品键命名

- 所有针剂使用**独立 ID**（如 `etg_c`、`cu_morphine`），绝不与原生物品重名
- ID 只在 `Core/MedicalItemSpec.cs` 定义一次；静态构造在重复 ID 时直接抛异常（fail-fast）
- `MedicalItems.All / ById / Ids / TryGet / IsMedicalItem` 是其它模块的唯一查询入口

### useAction / useLimbAction 委托绑定

`MedicalRegistrar` 扫描 `[MedicalUse]` 并用 `Delegate.CreateDelegate` 绑定官方
`CustomItemInfo.Use` / `UseLimb`；无特性即无委托（`aquapeps` / `injectorbox` 等容器类）。
`MedicalDiagnostics.Validate()` 在启动时核对 42 个 spec 与 36 个实际绑定是否一致，
缺失会写入启动报告——不会再出现「某个 patch 抛异常导致 36 个补丁没装」的静默失败。

### 液体药品系统

AI-2、力百汀、布洛芬、金星药膏、凡士林经 `[MedicalLiquid] BuildLiquidInfo()` 构造
`CustomLiquidInfo` 并交给 `LiquidRegistry.Register`；`onHealthUse` / `onDrink` 回调官方注册，
不再每次 `EnsureLiquidRegistered()` 反射补写 `Liquids.Registry[id]`。

### 免疫力 / 负重操控（零 Transpiler）

原生 `Body.HandlePeriodicChecks` 每 0.5 秒重算 `immunity` / `maxEncumberance`。
v0.5.0 通过 `CCLBody.Use(body).Immunity / .MaxEncumberance` 写入
`BodyFormulaData` 官方贡献字典，由 CUCoreLib 统一汇总；减幅用稳定 Postfix。
旧的两个 IL Transpiler 与 CUCoreLib `BodyFormulaPatches.Transpiler` 争夺同一方法，
已删除。

### 体温操控

原生 `HandleBodyTemperature` 每 1 秒将体温 lerp 向 `WorldGeneration.world.ambientTemperature`（速率 `0.003 / insulation`）。SJ12 的效果控制器在 `Update` 中直接修改 `body.temperature`（每秒 ±0.05°C），与原生 lerp 并行博弈。玩家可通过提高环境温度（火堆、加热器等）对抗降温。SJ9 仍硬锁定 31°C。

### 智力识别系统（Recognition）

| 物品类别 | rec.min | 说明 |
|----------|---------|------|
| 手术包（Surv12/CMS） | 6 | 基础外科手术 |
| 药品/急救包 | 8 | 常见医疗知识 |
| 吗啡 | 9 | 简单止痛剂 |
| 注射器/兴奋剂 | 13 | 高级医疗化合物 |

### 多语言支持（I18n）

模组内置中/英双语系统，通过 `Lang/zh_CN.json` 和 `Lang/EN.json` 加载翻译。自动检测游戏 `Locale.currentLangName` 切换语言。

`I18n.RegisterExternalLangDir()` 方法允许其他模组（如武器模组）注册额外的翻译文件目录，翻译键会合并到统一的翻译字典中。

### 多人模式（Together / CasualtiesMP 5.5.5）

| 机制 | 实现 |
|------|------|
| **主机唯一权威** | `MedicalExecution.IsAuthority` = 单机 / 多人不可用 / 主机；效果只在主机结算 |
| **useAction 守卫** | `MedicalExecution.ShouldApplyUseEffect(body, item)`（经 `KrokMpHelper` 门面），过滤同步产生的 phantom 调用 |
| **效果状态同步** | `MedicalEffectStatus : BodyStatus`（`ClientAuthoritative=false`），CUCoreLib `StatusRegistry` / `BuiltInBodyStatusSaveProvider` 官方负责存档与网络快照 |
| **手术/剂量请求** | 4 类请求全部经 `MedicalSync` 单一 `SyncEnvelope(v3)` 通道；`Submit` 自动处理客户端→主机与主机本地执行 |
| **pid/body 解析** | `MultiplayerApi.ResolveKrokMpType("ScavPlayer")` / `FindKrokMpMember` / `FindKrokMpMethod`，不再硬编码 `KrokoshaCasualtiesMP.*` 类型名 |
| **状态栏** | `MedicalMoodles` 官方 `AddMoodle`，带 key 去重 |
| **世界掉落** | `KrokMpHelper.ShouldSpawnLoot` → 仅主机生成 |
| **旧档** | 旧 `Eff` / `QolMpSaveCompat` / 4 套 SaveProvider 全删；旧格式忽略，不崩溃 |

`useLimbAction`（跨体治疗）仍允许，但结果由主机权威结算后同步。

> **实机待验证点**（按用户要求仅静态分析推进，未跑联机）：
> `MultiplayerApi.IsRunning` 在 v5.5.5 的实际取值时机、
> `StatusRegistry` 网络快照对 `Dictionary<string,JObject>` 的还原行为、
> `MoodleRegistry.AddMoodle` 的显示时长，以及 4 个 Sync Kind 的端到端往返。
> 这些都由 `MedicalDiagnostics.ReportStartup()` 与 `[MedicalStartup]` 阶段日志覆盖，
> 若部署后发现异常可按日志定位。

### 噩梦系统

心情为负时主动睡眠有概率做噩梦（`NightmareSystem`）：

- 触发概率随心情降低而升高，创伤值（`trauma`）进一步增加概率
- 效果：立即惊醒 + 惊恐表情 20s + 流泪 40s + 60s 无法再次入睡 + 心情 -5 + 惊呼台词
- 可在游戏内设置（Settings）中开关

## 依赖

| 包 | 版本 | 用途 |
|----|------|------|
| BepInEx.Core | 5.4.23.5 | 插件框架 |
| BepInEx.AssemblyPublicizer.MSBuild | 0.4.2 | 公开化游戏程序集私有成员 |
| **CUCoreLib** | **1.1** | 硬依赖；官方注册/Status/Moodle/CCLBody/Locale/AssetLoader/ModOptions/Recipe/Liquid/DropPool/MultiplayerApi |
| Together / CasualtiesMP | 5.5.5 | 多人运行时（经 CUCoreLib `MultiplayerApi` 间接使用） |
| HarmonyX (`0Harmony.dll`) | 2.9.0.0 | Harmony 补丁 |
| UnityEngine.Modules | 2022.3.18 | Unity 引擎模块 |
| Assembly-CSharp | v1.0.2 | 游戏主程序集（通过 `vars.targets` 路径引用） |
| Newtonsoft.Json | - | `JObject` / `JToken` 状态与同步信封 |
| Unity.RenderPipelines.Universal.Runtime | - | URP 后处理（管视遮罩） |
| Unity.TextMeshPro | - | 文本渲染 |
| UnityEngine.UI | - | UI 组件 |

> `QoL_Unknown` **未安装**，所有 `QoL_Unknown.*` 分支已删除。
