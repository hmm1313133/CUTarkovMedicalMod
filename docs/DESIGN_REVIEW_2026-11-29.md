# 设计复盘：从「打补丁」转向「四层收敛」

> **2026-12-01 更新**：本文件的问题诊断仍可参考，但 P1–P4 方案已被
> [ARCHITECTURE_V2.md](ARCHITECTURE_V2.md) 替代。核实反编译源码后发现，
> 「改用 `CUCoreMinigames.TryStartDefinition` 可根治 KeyNotFound」与
> 「`BodyStatus` 可自动存档」两条前提在联机下不成立。

**触发**：用户指出前五轮都是「日志报一个、补一个」的 hotfix，要求先判断是代码 bug 还是设计问题，
再制定系统性方案，并评估其他地方有没有同类问题。

**结论先行**：五轮 hotfix（b2a6fe1 / d8c2057 / 2522057 / 1bc88f8 / d600583）里，
**绝大多数不是孤立代码 bug，而是同一个架构缺口在不同边界上的投影** ——
v0.5 只把「物品注册」和「效果控制器状态」迁到了 CUCoreLib 官方 API，
**状态、显示、minigame、图标、存档、掉落六层仍留在 v0.4 的自建轨道上**。
新旧两套并存，每次跨体 / 联机场景都会在边界上出错。继续逐条修，只会继续产生第 6、第 7 轮 hotfix。

> 本文件是**方案**，不是变更记录。本轮**未修改任何生产代码**。

---

## 一、证据

### 提交历史

```
d6f4c87  refactor(v0.5.0)  一次大重构（120 文件，+3135 / -12234）
b2a6fe1  fix  物品放大 / DropPool 频率 / 效果自检           ← 日志驱动
d8c2057  fix  图标 PPU / 跨体手术包 / KeyNotFound            ← 日志驱动
2522057  fix  全库盘查 8 项跨体/权威 bug + 测试库             ← 日志驱动
1bc88f8  fix  客机 buff 串到主机右下角                       ← 日志驱动
d600583  fix  器官手术门控 / 手术药 DENY / minigame 静默退出   ← 日志驱动
```
1 次重构 + **5 个连续 fix**，每个都由一份新日志触发。这是典型的「症状驱动」而非「结构驱动」。

### 全库扫描（113 个 `.cs`，28,606 行）

| 模式 | 命中 | 分布 | 说明 |
|---|---|---|---|
| `[HarmonyPatch]` | 96 | 62 文件 | 其中约 38 个 `ItemHoverDescription` Prefix 全调用空门面 |
| `PlayerCamera.main?.body` | 20 | 10 文件 | 「本地玩家」被当成默认目标反复硬编码 |
| `static Dictionary/HashSet/List` | 46 | 24 文件 | 大量 per-body / 全局状态自建容器 |
| `GetPidForBody` / `PidOf` | 8 | **4 文件各一份逐字重复** | `LimbSurgery` / `OrganDoseSync` / `OrganRepairSync` / `ProsthesisInstallSync` |
| `payload["pid"]` + `FindBodyByPid` | 9 | 5 文件 | 4 个 handler 各自反查目标 Body |
| `MedicalSync.Submit` | 4 | 4 文件 | 4 份手拼 `pid` + `limbIndex` payload |
| `EndMinigame()` | 21 | 3 文件 | 自建 minigame 生命周期 |
| `StartCoroutine` / `currentMinigame != null` | 6 / 11 | 4 文件 | 「End + 协程 + 下一帧检查槽位」同一模式 |
| `Stats.usable =` | 12 | 12 文件 | 运行时改写物品定义 |
| `MoodleRegistry.AddMoodle` | 3 | 2 文件 | 用了全局队列 |
| **`MoodleRegistry.RegisterBody<`** | **0** | — | **官方按 Body 驱动显示，完全没用** |
| **`CUCoreMinigames.*`** | **0** | — | **官方 minigame 入口，完全没用** |
| `Plugin.Log?.` | 34 | 15 文件 | 与 v0.5 统一的非空写法不一致 |
| `asm.GetType("Together.` / 空 catch | 0 / 0 | — | 这两项已清干净 |

### 五个 hotfix 其实是四个缺口

| 用户看到的现象 | 表层修复 | 真正的设计缺口 |
|---|---|---|
| 物品特别大 | `SpriteScale=1f` + PNG PPU 归一化 | 图标双轨：43 文件仍 `File.ReadAllBytes → Sprite.Create`，官方 `AssetLoader` 只在 1 文件用 |
| 手术包跨体、健康面板显示自己 | `view.body` / 命中解析 / 删 `localHealer` 守卫 | 没有 `MedicalContext`，目标 Body 被 ~70 处独立解析 |
| 假肢装错人、器官剂量丢弃队友 | 4 处 `GetPidForBody(parent.body)` | 协议把定位信息当业务数据：4 份手拼 payload + 4 份反查 |
| 客机 buff 串到主机右下角 | `ContextBody` 注入 + `EntriesFor(localBody)` | 状态不在 `BodyStatus` 上、显示不绑定 Body |
| 器官手术打不开 / minigame 静默退出 | `stateUnknown` 兜底 + 30 帧等待 + 日志 | 器官状态是本地 MonoBehaviour（默认 100/100）；minigame 自撞 Together 类型快照 |

---

## 二、四个根本设计缺陷

### 缺陷 1：状态源不是 `BodyStatus`（最高优先级）

`Core/MedicalEffectStatus.cs` 是**唯一**一个 `BodyStatus`（`ClientAuthoritative=false`，
由 `StatusRegistry` + `BuiltInBodyStatusSaveProvider` 自动同步/存档）。其余 per-body 状态分散在
**5 套自建容器**，既不同步也不存档：

| 容器 | 位置 | 问题 |
|---|---|---|
| `OrganFunctionState : MonoBehaviour` | [OrganFunctionState.cs](../CUTarkovMedicalMod/Framework/OrganFunctionState.cs):27-62, 521 行 | `Get(Body)` 是 **`AddComponent` 语义**：任何读者在任何 Body 上都会就地造出默认 `LiverIntegrity=100`。客机读队友器官 → 恒「没有衰竭」→ 修订 E 根因 |
| `StimBuffIndicator.LocalBuffs` / `BodyBuffs` | [StimBuffIndicator.cs](../CUTarkovMedicalMod/Framework/StimBuffIndicator.cs):19-32 | 静态双字典，靠 `[ThreadStatic] ContextBody` 猜归属 → 修订 D 根因 |
| `ImmunityReductionManager` 4 组字典 | [ImmunityReductionManager.cs](../CUTarkovMedicalMod/Framework/ImmunityReductionManager.cs):32,114,210,332 | 到期用 `Time.time + duration` 绝对时刻，存档后失效 |
| `MedicalAuthorityService.TunnelViews` | [MedicalAuthorityService.cs](../CUTarkovMedicalMod/Framework/MedicalAuthorityService.cs):20 | **只写不读**，纯死状态 |
| `NightmareSystem` / `TunnelVisionOverlay` 全局静态 | [NightmareSystem.cs](../CUTarkovMedicalMod/Framework/NightmareSystem.cs):46-78 | 全局单份，本质上是「本机玩家」的 per-body 状态 |

连带问题：`MedicalEffectBridge.cs:32-42` 主机分支从不 `RestoreFrom`（读档后效果被清空并广播）、
`MedicalStateSerializer.cs:46` `Restore` 默认 `body=null` 导致 Limb 引用静默丢弃、
`MedicalEffects.cs:178` 客户端恢复的控制器 `enabled=true` 会反过来写世界状态。

**官方替代**：`BodyStatus` + `[StatusOptions(Key, SaveEnabled=true, ClientAuthoritative=false)]`
+ `StatusRegistry` 的 `ConditionalWeakTable<Body, ...>` 懒创建（无 `AddComponent` 副作用）
+ `BuiltInBodyStatusSaveProvider` 自动持久化 + `MultiplayerPlayerStatusSync` 自动主机快照。

> ⚠ **最容易被漏掉的前提**（来自状态层评估）：`MultiplayerPlayerStatusSync.cs:106` 的服务端 handler
> 只捕获**发起请求的那个客户端自己的 Body**，`StatusRegistry.cs:359` 也只把快照应用到
> `PlayerCamera.main.body`。**BodyStatus 同步是「每个客机只看得到自己」**。
> 所以收敛之后，「客机打开队友健康面板」仍需要一条显式只读通道，否则问题 1 不会消失。

### 缺陷 2：没有「一次解析、全程传递」的上下文

约 **70 行代码 / 30 文件**在独立解析「谁是被治疗者」，写法有
`PlayerCamera.main?.body`、`view.body`、`__instance.body`、`limb.body`、
`GetComponentInParent<Body>()`、`selectedLimb`、`payload["pid"]` 七种，且真值不一致：
[WoundDropFallback.cs](../CUTarkovMedicalMod/Framework/WoundDropFallback.cs):49 用 `view.body`，
[OrganMoodleIndicator.cs](../CUTarkovMedicalMod/Framework/OrganMoodleIndicator.cs):44 恒用本地玩家，
[CmsKitItemSystem.cs](../CUTarkovMedicalMod/Framework/CmsKitItemSystem.cs):142 把队友 limb 写进本地 `selectedLimb`
再静默换成腹部。同步侧另有 4 份 `GetPidForBody` + 4 份 `payload["pid"]` 反查 + 4 份手拼 payload；
[MedicalSync.cs](../CUTarkovMedicalMod/Core/MedicalSync.cs):38 的 `envelope.pid` 是死字段，
`session` / `revision` 生成后从未消费（**无网络幂等**，phantom 重放会让 `bleedAmount +=` 翻倍）。

**结论**：接口设计鼓励调用方自己猜目标 → 「pid 与 limbIndex 不同源」「客户端本地结算」必然复发。
单点修复只能覆盖一条路径。

### 缺陷 3：显示与 minigame 生命周期自建

- 显示：`MoodleRegistry.RegisterBody<TStatus>` **0 命中**，官方
  `MoodleManagerPatches.cs:224` 本来就用 `PlayerCamera.main.body` 按 Body 驱动；
  本 mod 用静态 buff 字典 + 13 文件反射注入 `MoodleManager.icons` +
  `MedicalEffectContextPatch.cs`（113 行，用 `TargetMethods()` 给控制器方法打补丁来模拟参数传递）。
- minigame：13 处裸 `MinigameBase.main.StartMinigame`，21 处 `EndMinigame()`，
  3 处「`EndMinigame` + `StartCoroutine` + 下一帧检查 `currentMinigame != null` → `yield break`」。
  反编译证据：`Together/MinigameMPManager.cs:894,967-998` 在 **Awake 时刻**扫
  `AppDomain.CurrentDomain.GetAssemblies()` 生成 `Minigame` 子类的静态类型快照；
  `:887-889` `GetMinigameTypeId(Type)` 用无 `TryGetValue` 的字典索引 →
  自定义 `SurgeryMenuMinigame` 不在表里即抛 `KeyNotFoundException`（34 次日志 Warning 的由来）。
  `MinigameBase_EndMinigame_MultiplayerPatch` 每次结束都发网络包，下一帧槽位可能被远端占用，
  而 mod 侧却「检查一次就静默放弃」→ 修订 E 的静默退出。

**官方替代（关键洞察）**：`CUCoreMinigames.TryStartDefinition` 会包装成
`CUCoreDefinitionMinigame`（**CUCoreLib 程序集内的具体 Minigame 子类，必然进入 Together 的启动快照**），
`TryStart` 先判 `IsBusy()` 并返回 bool 而非抛异常；`CUCoreMinigameSession` +
`Definition.End(session, CUCoreMinigameEndReason)` 提供显式阶段交接与结束原因。
→ 这不是「换个 API 就完事」，但它是**根治 KeyNotFound 与静默退出的唯一结构性路径**：
所有自定义小游戏收敛为单一 CLR 类型 + 定义式生命周期。

### 缺陷 4：物品定义「一源三轨」

[MedicalItemSpec.cs](../CUTarkovMedicalMod/Core/MedicalItemSpec.cs) 是唯一源，但被两处旁路覆盖：

1. [MedicalRegistrar.cs](../CUTarkovMedicalMod/Core/MedicalRegistrar.cs):63 `if (spec.OrganItem) continue;`
   把 4 个器官物品排除出统一注册；
2. [OrganSupportItems.cs](../CUTarkovMedicalMod/Framework/OrganSupportItems.cs):24-65 手写一份 `CustomItemInfo`
   （无 `BeginOwnerRegistration`），自设 `usable` / `useAction`；
3. **11 个 `ConfigureSpawnedItem`** 在运行时写 `item.Stats.usable = false`，
   [GroundMedicalUsePatch.cs](../CUTarkovMedicalMod/Framework/GroundMedicalUsePatch.cs):100 又在径向路径临时写回 `true`。

`Together/Body_UseItem_MultiplayerPatch.cs:92` 校验 `(Stats.usable || Stats.wearable)`，
最终值取决于「注册 → 生成 → Configure → 径向临时改」谁最后跑 →
`SERVER DENY ... res: renal_surgery` 与「跨体使用被拒」都源于此。
另有 **43 文件自建图标**（`Sprite.Create` 117 处）与 13 文件反射注入 moodle 图标，
是「部分物品仍偏大」的残留来源。

---

## 三、目标设计：四层收敛

### L1 状态层 —— 一个 `MedicalBodyState : BodyStatus`

```csharp
[StatusOptions(Key = "cutarkovmedical.body", SaveEnabled = true, ClientAuthoritative = false)]
public sealed class MedicalBodyState : BodyStatus {
    // 器官（吸收 OrganFunctionState 521 行的数据部分）
    public float LiverLoad, KidneyLoad, LiverIntegrity = 100f, KidneyIntegrity = 100f;
    public Dictionary<string, DoseWindow> DoseWindows = new();
    // 效果（合并/兼容 MedicalEffectStatus 的 Key="cutarkovmedical.effects"）
    public Dictionary<string, JObject> Controllers = new();
    public int Revision; public string Signature = "";
    // buff 显示：只存 iconId + 剩余秒 + 文案 key，绝不存 Sprite / Time.time
    public Dictionary<string, BuffView> Buffs = new();
    // 管视 / 数值贡献 / 噩梦：全部改为 remainingSeconds 而非绝对时刻
    public TunnelState Tunnel = new();
    public List<TimedContribution> ImmunityReductions = new();
    public NightmareState Nightmare = new();
    // 运行时引用（Sprite / Volume / MonoBehaviour / Body / Limb）一律不进状态
}
```

契约：
- **写**：只有 `MedicalExecution.IsAuthority` 能改，`body.GetStatus<MedicalBodyState>()` 是唯一入口。
- **读（本机）**：显示层必须读 `PlayerCamera.main.body.GetStatus<MedicalBodyState>()`，
  用 `MoodleRegistry.RegisterBody<MedicalBodyState>` 生成 moodle（天然按 Body 归属，串端消失）。
- **读（队友面板）**：`WoundView.body` → 若非本地 Body，走 `MedicalSync` 的 `state.query`，
  服务端从目标 Body 取只读 JObject，客机缓存进 `Dictionary<pid, ViewModel>`（带 TTL），
  **只喂 UI，绝不写回 `GetStatus`**。← 这条通道不能省（见缺陷 1 的官方限制）。
- **控制器**：降级为权威端-only 薄驱动，客户端不创建或 `enabled=false`；
  主机读档后也执行一次 `RestoreFrom`；`env.session/revision` 加幂等闸门。

### L2 上下文层 —— 一个 `MedicalContext`

```csharp
public sealed class MedicalContext {
    public Body Target; public Body Healer; public string Pid;
    public Limb? TargetLimb; public int LimbIndex; public Item Item;
    public bool IsAuthority; public bool IsValid => Target != null && !string.IsNullOrEmpty(Pid);
}
```

**4 个一次性解析入口**（全部产出同一个 ctx）：
`useAction/useLimbAction` 绑定处、两条拖放路径合并为 `MedicalDragResolver`、
`CUCoreMinigameSession`、`MedicalSync.OnServerMessage`（解 envelope 后按 `env.pid` 建 ctx）。

```csharp
MedicalSync.Submit(string kind, MedicalContext ctx, JObject data)
// 内部填 data["pid"]/["limbIndex"]、NewEnvelope(kind, data, ctx.Pid)
// 服务端 handler(ctx, data) —— 不再自己 FindBodyByPid / Array.IndexOf
// env.session/revision 在这里消费，做 (session,revision) 单调闸门
```

### L3 显示 / 交互层

- 删 `StimBuffIndicator` 双字典、`OrganMoodleIndicator` 反射注入、
  `MedicalEffectContextPatch.cs` 整文件、`MedicalAuthorityService` 门面；
  `MedicalMoodles` 改为 `RegisterBody<TStatus>` 驱动。
- 13 处裸 `StartMinigame` → `CUCoreMinigames.TryStartDefinition`；
  `EndMinigame + StartCoroutine` 状态机 → `Definition.End(session, reason)`。
- 保留 `PatchAllIsolated`（v0.4.5 事故：1 个 patch 抛异常会中断后续 36 个）。

### L4 定义层

单一 `MedicalItemSpec` → 官方 `ItemRegistry`（含 4 个器官物品，删 `OrganItem` 跳过）；
删 `OrganSupportItems` 手写 `CustomItemInfo` 与 11 处 `Stats.usable =` 运行时改写；
43 文件自建图标 → `MedicalAssets.GetIcon` / `AssetLoader`。

### 收敛后的形态

| 类别 | 保留 | 删除 |
|---|---|---|
| 定义/注册 | `MedicalItemSpec` / `MedicalRegistrar` / `MedicalLocalization` / `MedicalConfig` / `MedicalAssets` | `MedicalFramework`(640) / `MedicalContentStore`(247) / `MedicalInjectionBridge`(663) / `MedicalDebugHotkeys`(47) / `OrganFunctionSaveProvider`(20) |
| 状态 | `MedicalBodyState` / `MedicalFormula` | `OrganFunctionState`(521) 数据部分 / `MedicalStateSerializer`(188) / `MedicalEffectBridge` 轮询 / 5 套静态容器 |
| 上下文 | `MedicalExecution` / `MedicalContext` / `MedicalSync` 薄封装 | `MedicalAuthorityService` / `KrokMpHelper` 门面 / `EffectSyncNetwork` 9 个 no-op / 4 份 `GetPidForBody` |
| 显示 | `MedicalMoodles`(RegisterBody) / `SurgeryArt` | `StimBuffIndicator`(205) / `OrganMoodleIndicator` / `MedicalEffectContextPatch`(113) / 13 文件图标注入 |
| Harmony 入口 | ~15 个（拖放、面板、假肢、掉落注入） | ~81 个（38 个 Hover 样板 + 重复 patch-on-patch + 诊断补丁） |

预计 **删除 3000+ 行**、文件 113 → ~60、`[HarmonyPatch]` 96 → ~15。

---

## 四、分期与验收（用结构性断言，不用 bug 断言）

| 期 | 动作 | 风险 | 验收 |
|---|---|---|---|
| **P0 冻结与清障**（零风险）**✅ 已完成（修订记录 F）** | 删 7 个死文件约 1617 行 + 32 处空调用 + 全部空门面；启动自检补 DLL SHA256 指纹 | 0 调用点，行为不变 | 构建 0/0；**44 条测试全绿**（新增 5 条结构性断言）；diff `+88 / -1766` 审查通过；玩法逻辑未改 |
| **P1 状态收敛**（最高价值） | 新增 `MedicalBodyState` 影子双写 → 器官状态切读 → 显示层 `RegisterBody` + 跨体 `state.query` 只读通道 | `StatusRegistry` 按 `Key`/`AssemblyQualifiedName` 恢复，**保持 `Key="cutarkovmedical.effects"` 不变**；旧档允许丢效果但不崩 | 客机能打开肝/肾手术；buff 不串端；单机存/读回环字段相等；MP 1s 后两端**本地**值一致；队友面板数值与目标一致 |
| **P2 上下文统一** | `MedicalContext` + `Submit(ctx,data)` + `(session,revision)` 幂等 | 协议 `ver` 需 bump；旧消息忽略 | 全库 `GetPidForBody` 定义数 = 1；`payload["pid"]` = 0；`PlayerCamera.main?.body` 只出现在本地显示层；重放同一 envelope 不重复结算 |
| **P3 minigame / 图标官方化** | 13 处 → `TryStartDefinition`；43 文件图标 → `AssetLoader` | `CUCoreDefinitionMinigame` 能否承载现有手术 UI 需先做 1 个最小验证 | 全库裸 `StartMinigame` = 0；`EndMinigame()+StartCoroutine` = 0；日志无 `KeyNotFound`；`Sprite.Create` = 0 |
| **P4 定义层统一 + 收尾** | 器官物品回归单一注册；删运行时 `Stats.usable` 改写；删剩余双轨 | Together `RequestUseItem` 的 `usable` 校验 | `RegisterBody<` ≥ 1；`CUCoreMinigames` ≥ 1；`Stats.usable =` = 0；patch ~15；文件 ~60 |

**测试库也要升级**：现有 39 条用例大多是「防某个具体 bug 回归」的断言，
正好是 hotfix 模式的产物。建议改成**结构性断言**——
「全库不得出现 `static Dictionary<Body,`」「`EndMinigame` 与 `StartCoroutine` 不得同文件出现」
「`GetPidForBody` 定义数 = 1」「`RegisterBody<` ≥ 1」——
让每期的验收条件本身就防设计退化，而不是每轮再补一条 hotfix 断言。

### 全程约束

- **ContentReload 排除项**：`MoodleRegistry.RegisterBody`、`SaveRegistry.Register*`、
  `MultiplayerApi.Register*`、`ModOptionsRegistry.Register`、Harmony 注册都被
  `ContentReloadSession.AssertNotActive` 排除 → **必须在 `Plugin.Awake` 一次性注册**，不能放进 reload replay。
  `BeginOwnerRegistration` 4 处保留。
- `ClientAuthoritative=false` 必须保持（`StatusRegistry` 会排除 `true` 的状态出快照）。
- `BuiltInBodyStatusSaveProvider` 用 `ObjectCreationHandling.Replace`，新增 `Dictionary` 字段要给默认值，
  否则旧档 `Populate` 后为 null。
- `PatchAllIsolated` 必须保留。
- 旧档：`StatusOptions.Key` / `SaveEnabled` 不变，`ver=3` 旧消息忽略；类型改名只丢状态不崩（用户已允许）。
- 每期结束：构建 0/0 + 测试全绿 + **双端实机日志**（P1/P3 尤其需要），不能只靠静态分析。

---

## 五、分类：代码 bug / 设计问题 / 第三方

**纯代码 bug（现有架构内可修，但不该再单独打补丁，应并入对应期）**
`ProsthesisInstallSync` pid/limbIndex 错配、`OrganDoseSync` 丢弃队友剂量、
`GroundMedicalUsePatch` radial NPE、`SyncEnvelope.session/revision` 未消费、
`OrganFunctionSaveProvider.GetVersion()=>1` 而 `Capture` 写 `version=3`、
`OrganRepairMinigame` 6 个静默 `yield break`。

**设计层面问题（本文件主体，五轮 hotfix 的共同来源）**
四个缺陷 + 六层双轨。单点修复无法收敛，必须按 P0→P4 分层处理。

**第三方 / 环境，不该由本 mod 修**
`HasTagNullSafetyPatch`（替 WeaponMod 未调 `SetTags()` 擦屁股）、两份 `CUCoreLib.dll`、
`SyncInfo(..., res: trashbag)` 资源标识错配、AED `serverdeny`、
`Client receiver: SetBlock`、`Wearable.CreateSprites`、`MovementCourse_Start` patch 失败。

> 注意：`MinigameMPManager` 的 `KeyNotFound` 与 `RequestUseItem` 的 `Stats.usable` DENY
> 虽发生在第三方，**但本 mod 通过走官方 minigame 入口 / 正确注册 usable 即可绕开**，
> 应归为「没用对平台机制」，不是纯第三方问题。

---

## 六、其他地方同类问题（全库清单）

| 类别 | 位置 |
|---|---|
| 自己猜目标 Body | `SkillEffectHelper.cs:277,295,338,369`；`OrganFunctionState.cs:163,234-246`；`OrganMoodleIndicator.cs:44`；`NightmareSystem.cs:84`；`GunHotkeysPatch.cs:24`；`CmsKitItemSystem.cs:142` / `MultiToolItemSystem.cs:146`（静默换腹部）；`OrganRepairMinigame.cs:802,862,894,1463` 与 `SurgeryMenuMinigame.cs:338`（`PlayerCamera.main?.body ?? limb.body` 把 healer/target 混淆）；10+ `ItemSystem` 的 `limb.body` |
| 自己拼同步 payload | `LimbSurgery.cs:103-109`、`OrganDoseSync.cs:32-38`、`OrganRepairSync.cs:22-28,52-54`、`ProsthesisInstallSync.cs:34-39`；`OrganRepairSync.cs:26-27` 把操刀者 INT 塞进 payload 由服务器校验（可伪造） |
| 自己切 minigame | 裸 `StartMinigame`：`AI2ItemSystem.cs:129`、`AfakKitItemSystem.cs:97`、`GrizzlyKitItemSystem.cs:101`、`IfakKitItemSystem.cs:96`、`SalewaKitItemSystem.cs:111`；`ProsthesisInstallMinigame.cs:488` / `SurgeryHandScale.cs:93,100` 同模式变体 |
| 自建状态容器 | `ImmunityReductionManager.cs:32,114,210,332`；`StimBuffIndicator.cs:19-20`；`MedicalAuthorityService.cs:20`；`NightmareSystem.cs:46-78`；`TunnelVisionOverlay.cs:25-40` |
| 自建图标 / Moodle | 43 文件 `File.ReadAllBytes`（`Sprite.Create` 117 处）、13 文件 `GetField("icons")`、19 处 `GetMethod("TryLoadIcon").Invoke` 反射自己类 |
| 定义双轨 / 第二份清单 | `MedicalFramework.cs:147-164` `LegacyDefaults`；`MedicalItemSpec.cs:53` 残留 `IconScale`；`OrganSupportItems.cs:11-12` 第二套器官 ID；`NightmareSystem.cs:423-469` 第二套选项 |
| 重复 patch-on-patch | `MoodleManager.UpdateMoodles` 挂 3 个（本 mod 2 + CUCoreLib 1）、`WaterContainerItem.AddLiquid` 挂 2 个、`Body.HandlePeriodicChecks` 挂 4 个 |
| 可强类型却反射 | `ConsoleSpawnPatch.cs:210`、`HasTagNullSafetyPatch.cs:23`、`OrganFunctionState.cs:428,488`、`ThreeBTGItemSystem.cs:440-441`、`InjectorBoxItemSystem.cs:202` |

---

## 七、一句话

> v0.5 只把「注册」迁到了官方 API，**状态、显示、minigame、图标、存档、掉落**六层仍在自建轨道上；
> 这六层与 Together / CUCoreLib 的语义边界，就是过去五轮日志里所有 hotfix 的共同来源。
> 要停止打补丁，就从 P0（零风险清障）开始按 0→1→2→3→4 收敛，
> 而不是继续修 `SurgeryMenuMinigame` 里的某一个判断。

### P0 执行后的两处更正

1. 原计划「先把 `MedicalInjectionBridge.cs:646` 的 `WorldGeneration.Start` patch 迁到独立小文件」——
   实做时全库核实发现 `MedicalSpawnHooks` 的字段与 `ResetRunState` **无任何读取方**
   （只设置一个没人读的 bool），整文件可删，不必迁移。
2. **`MedicalFramework.cs` 里藏着一个活类型 `MedicalGrantRequest`**（约 88 处引用）。
   删除死文件前必须先把活类型迁到独立文件，否则编译失败。已迁到
   `Framework/MedicalGrantRequest.cs`，并由 P0 结构性断言守住。
   → 教训：删除「看似死代码」的文件前，要按**类型**而非按文件名核实引用。

**当前状态**：P0 已落地（修订记录 F），构建 `0 Error / 0 Warning`、测试 `44 passed / 0 failed`。
**P1 状态收敛尚未开始**，需先拿到新 DLL 的双端日志作为基线，并确认两端 `sha256:` 一致。
