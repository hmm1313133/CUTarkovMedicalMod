using System;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 掉落频率的纯计算。刻意不引用 Unity / CUCoreLib / 游戏程序集，
/// 便于 tests/ 下的本地测试项目直接 Link 编译。
/// </summary>
public static class MedicalLootMath
{
    /// <summary>
    /// 生成传给 ItemRegistry.Register(id, info, icon, float spawnFrequency) 的频率。
    /// 必须保留 0.35 / 0.5 / 0.6 这类小数（官方 float 重载会写入
    /// FractionalSpawnFrequency 并按小数部分做概率 roll）；旧写法 Round 到 int
    /// 会把它们全部压成 0，导致 DropPool 只注入 4 个物品。
    /// CUCoreLib ValidateSpawnFrequency 拒绝 NaN / Infinity，这里统一收敛为 0。
    /// </summary>
    public static float ResolveSpawnFrequency(float baseFrequency, float multiplier)
    {
        float value = baseFrequency * multiplier;
        if (float.IsNaN(value) || float.IsInfinity(value)) return 0f;
        return Math.Max(0f, value);
    }
}
