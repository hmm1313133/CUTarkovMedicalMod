# CUTarkovMedicalMod v0.4.6 - 补丁安装健壮性修复（状态栏 buff 图标丢失）

**发布日期**: 2026-09-22

---

## 修复

### 状态栏不显示针剂 buff 图标与详情（严重）
- **现象**：注射针剂后，状态栏（Moodle）不显示针剂图标，鼠标悬停也没有效果名称与详情；
  部分玩家反馈"针剂效果明明生效了，但状态栏完全看不到"
- **根因**（根据玩家 `Player.log` 定位）：
  1. 玩家的 `Body.HandlePeriodicChecks` IL 与模组编译时不一致，
     `MuleEncumberancePatch.Transpiler` 找不到 `stfld maxEncumberance` 锚点，
     因 `.ThrowIfInvalid(...)` 抛出 `InvalidOperationException`
  2. HarmonyX 的 `harmony.PatchAll()` 内部是无 try/catch 的 `foreach`，
     一个补丁类抛异常会**中断整个补丁类遍历**
  3. 实测 v0.4.5 Release DLL 中 `MuleEncumberancePatch` 位于类型表第 111 位，
     其后 **36 个补丁类**全部未安装，包括：
     - `StimBuffPatch_UpdateMoodles` / `StimBuffPatch_MoodleManagerAwake`（状态栏 buff 图标与悬停详情）
     - `StimStatusPatch`（"兴奋"状态）
     - Nightmare 噩梦系统全部补丁
     - `WorldContainerLootSpawner` / `CorpseLootSpawner`（战利品刷新）
     - `AquapepsRecipePatch` / `AquapepsConditionZeroPatch`（净水片配方）
     - 一大批物品的 `ItemHoverDescription` 悬浮描述补丁
- **修复**：
  - `Plugin` 改为**逐类安装补丁**（`harmony.CreateClassProcessor(type).Patch()` + 每类独立 try/catch），
    单个补丁类失败不再影响其它补丁
  - 启动日志新增安装汇总：`[PatchAll] 已安装 N 个补丁类，失败 M 个。`；
    有失败时额外输出失败补丁类名单，便于远程排查
  - `MuleEncumberancePatch.Transpiler` 不再使用 `ThrowIfInvalid`：
    改为按**字段名**匹配 `stfld maxEncumberance`，找不到锚点时记录警告并原样返回，
    只跳过自身（负重加成失效），绝不拖垮其它补丁

## 兼容性说明

- 若玩家游戏版本中 `Body.HandlePeriodicChecks` 的 IL 与模组编译时不同，
  M.U.L.E. / 2A2-(b-TG) / Obdolbos 2 的负重加成、以及免疫加成/减幅会在日志中记录警告但**不生效**
  （其余功能不受影响）。如需适配，请提供该玩家的
  `CasualtiesUnknown_Data\Managed\Assembly-CSharp.dll` 以便重新定位 IL 锚点。
- 从 v0.4.6 起，启动日志可用 `[PatchAll]` 行快速确认补丁安装数量。

## 文档与版本
- `Plugin.ModVersion`、`.csproj` 与 README 版本号更新为 **v0.4.6**

---

**完整发布包**: `CUTarkovMedicalMod_v0.4.6.zip`
