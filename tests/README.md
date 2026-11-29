# 本地回归测试用例库

一套**不依赖 Unity / 游戏 / CUCoreLib 程序集、不需要 NuGet 还原**的 net8.0 测试，
在任意装了 dotnet 8 的机器上都能离线跑。它的目的是把 v0.5 重构与实机日志里修过的坑
固化成可重复执行的回归规则，并把设计复盘里的分期验收条件变成**结构性断言**，
方便后续继续扩充用例库。

## 为什么是这个形态

主项目 [CUTarkovMedicalMod.csproj](../CUTarkovMedicalMod/CUTarkovMedicalMod.csproj) 是
`net48`，且通过 `HintPath` 引用真实游戏目录下的 `Assembly-CSharp` / `UnityEngine.*` /
`BepInEx` / `CUCoreLib.dll`。测试工程既不能 `ProjectReference`，也不应该把游戏 DLL 拷进来。
因此采用两层策略：

1. **纯逻辑层**：把不依赖引擎的计算抽到主项目 `Core/` 下的独立文件，测试工程用
   `<Compile Include="..." Link="Shared/..." />` **直接编译同一份源码**。
   测的是真实生产实现，不是复制品，也不存在「常量漂移」问题。
2. **源码静态规则层**：`SourceIndex` 一次性读入 `CUTarkovMedicalMod/**/*.cs`
   （排除 `obj/bin`），用例用「必须包含 / 禁止包含 / 正则 / 文件是否存在」断言架构不变量。
   断言前统一用 `SourceIndex.CodeOnly()` 去掉 `//` 注释，避免历史说明文字误伤。
   `SourceIndex.Exists()` 用于 P0 的「死文件确实不存在」这类结构性断言。

自实现的 `TestRunner` / `Check` 取代 xunit，零 `PackageReference` → restore 只解析
SDK 自带 ref pack。**退出码 0 = 全绿，1 = 有用例失败**，可直接挂到提交前检查或 CI。

## 运行

```powershell
# 常规
dotnet run --project tests/CUTarkovMedicalMod.Tests/CUTarkovMedicalMod.Tests.csproj -c Release

# 本机 dotnet 不在 PATH 时（本仓库 .devtools/env.ps1 被执行策略挡住，用这个）
$d = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$env:DOTNET_ROOT = $d
$env:PATH = "$d;$env:PATH"
& (Join-Path $d 'dotnet.exe') run --project .\tests\CUTarkovMedicalMod.Tests\CUTarkovMedicalMod.Tests.csproj -c Release
```

仓库根目录由 `RepoLayout.FindRoot()` 从 `AppContext.BaseDirectory` 向上查找
`CUTarkovMedicalMod/CUTarkovMedicalMod.csproj` 得到，不依赖当前工作目录、不硬编码绝对路径。

## 目录

```
tests/
  README.md                                  本文件
  CUTarkovMedicalMod.Tests/
    CUTarkovMedicalMod.Tests.csproj          net8.0 Exe，零 NuGet 包
    Program.cs                               注册用例、退出码
    TestRunner.cs                            极简断言框架 + RepoLayout + SourceIndex
    PureLogicTests.cs                        直接调用生产纯逻辑的单元测试
    SourceRules.cs                           源码静态规则（防回归 + 防设计退化）
    Shared/ (Link)                          主项目 Core/MedicalIconSizing.cs、MedicalLootMath.cs
```

## 当前用例（44 条，全绿）

| 类别 | 条数 | 覆盖 |
|------|------|------|
| PNG IHDR / PPU | 5 | 16×16→8 PPU、64×64→32、59×22→29.5、32×16→16；非 PNG / 短头 / 错误标记 / 零尺寸回退；所有尺寸归一到 2 世界单位 |
| 掉落频率 | 4 | 0.35 / 0.5 / 0.6 小数保留（防 `Math.Round` 归零）、倍率、负值 clamp、NaN/Infinity 收敛为 0、任意输入有限非负 |
| 架构不变量 | 7 | `ver=3` 通道、`ClientAuthoritative=false`、`PatchAllIsolated`、无已删除兼容类型、无空 catch、无 `asm.GetType("Together.` |
| 物品放大 / 掉落 | 6 | PPU 归一化接在 `GetIcon`、共享纯函数、`SpriteScale=1f`、float 频率重载、小数定义仍在 |
| 跨体 / 权威（修订记录 C） | 9 | `view.body`、命中目标 body、手术包无 `localHealer`、假肢无守卫、pid 与 limbIndex 同源、器官剂量不丢弃队友、手术/肢体处置统一 `IsAuthority` |
| buff 显示归属（修订记录 D） | 3 | 右下角只渲染本地玩家、`ContextBody` 有赋值点、控制器与 useAction 都注入 body 上下文 |
| 器官手术 / 部署（修订记录 E） | 5 | 手术药 `usable=true` 不再被 Together DENY、客户端跳过不可信器官状态、minigame 切换有等待窗口与退出日志、启动日志可确认补丁类部署、radial 异常保留堆栈 |
| **P0 结构性断言（修订记录 F）** | **5** | 7 个死文件不存在、活类型 `MedicalGrantRequest` 迁出并保留、全库空门面符号为 0、每帧死状态 tick 移除、启动日志带 DLL SHA256 指纹 |

修订记录 C 的用例先以**红灯**（10 FAIL）记录待修项、修完转绿；D/E 的规则在对应修复落地后补齐。
**P0 起新增的是结构性断言**（防设计退化），不是「防某个具体 bug 回归」——
它们对应 [设计复盘](../docs/DESIGN_REVIEW_2026-11-29.md) 的分期验收条件：
后续每期都应先把验收条件写成断言，再动生产代码。
完整盘查结论见 [docs/AUDIT_2026-11-28.md](../docs/AUDIT_2026-11-28.md)。

## 如何新增用例

- **纯逻辑**：把生产代码里不依赖引擎的计算抽到 `CUTarkovMedicalMod/Core/` 的独立文件，
  在 csproj 加一条 `<Compile Include="../../CUTarkovMedicalMod/Core/Xxx.cs" Link="Shared/Xxx.cs" />`，
  然后在 `PureLogicTests.Register` 里 `runner.Add("名称", () => { ... })`。
  抽出来的文件只能 `using System`，不能用 `UnityEngine` / `Math.Clamp` 等 net48 不可用的 API
  （主项目和测试项目会同时编译它）。
- **静态规则**：在 `SourceRules.Register` 里加 `runner.Add(...)`，用 `Check.Contains` /
  `DoesNotContain` / `Matches` / `DoesNotMatch` / `Close` / `Equal` / `True` / `False`；
  断言文件存不存在用 `src.Exists(...)`。
  禁止类断言请用 `SourceIndex.CodeOnly(src.Read(...))` 或
  `string.Join("\n", src.All.Select(kv => SourceIndex.CodeOnly(kv.Value)))`。
- **建议流程**：设计复盘确定一期 → 先把该期验收条件写成会失败的结构性断言（红灯）→
  按方案收敛生产代码 → 转绿 → 提交。
  避免「日志报一个 bug、补一条断言、打一个 fix」的循环。
  请在注释里写明这条规则防的是哪一类退化。

## 测试边界（重要）

这套测试**不能**验证：

- Unity 运行时行为、Harmony 补丁的实际安装与执行顺序；
- 联机双端触发时序、phantom 重放、网络去重、StatusRegistry 快照一致性；
- UI 展示（健康面板、状态栏、右下角 moodle）的实际观感。

例如修订记录 D 的修复依赖 `MedicalEffectContextPatch` 的 `TargetMethods()` patch 在运行时
真的生效；修订记录 E 的双端日志里 `Harmony patches: 93 installed` 与源码 95 个 patch 类
不符，怀疑部署的是旧 DLL。为此 `MedicalDiagnostics.ReportPatches` 新增了
`context patches: N (...)`，修订记录 F 又加了 DLL 的 SHA256 指纹，下一轮日志可直接确认部署版本。
静态规则只能保证「代码里存在注入与过滤」，不能保证「补丁已安装 / DLL 已更新」。

测试库负责的是「**已修过的坑不要被改回去**」「**不依赖引擎的纯计算必须正确**」以及
「**架构不会退回自建双轨**」；架构级风险清单见审计报告与设计复盘。
