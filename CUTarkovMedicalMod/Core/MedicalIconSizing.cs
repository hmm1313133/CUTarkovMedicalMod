using System;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 图标像素尺寸 → PPU 的纯计算。刻意不引用 Unity / CUCoreLib / 游戏程序集，
/// 使同一份源码既能被主项目（net48）编译，也能被 tests/ 下的本地测试项目
/// 直接 Link 编译，作为测试用例库的第一批真实生产逻辑被测对象。
/// </summary>
public static class MedicalIconSizing
{
    /// <summary>CUCoreLib AssetLoader.PPU_WORLD。</summary>
    public const float WorldPpu = 8f;

    /// <summary>基准图标边长：16px / 8 PPU = 2 世界单位。</summary>
    public const float ReferencePixels = 16f;

    /// <summary>
    /// 解析 PNG 头前 24 字节（8B signature + 4B length + 4B "IHDR" + 4B width + 4B height）。
    /// 非 PNG、头不足或尺寸非法时返回 false。
    /// </summary>
    public static bool TryReadPngSize(byte[]? header, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (header == null || header.Length < 24) return false;
        if (header[0] != 0x89 || header[1] != 0x50 || header[2] != 0x4E || header[3] != 0x47)
            return false;
        if (header[12] != (byte)'I' || header[13] != (byte)'H' ||
            header[14] != (byte)'D' || header[15] != (byte)'R')
            return false;

        width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
        height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
        return width > 0 && height > 0;
    }

    /// <summary>按最大边长反算 PPU，让不同分辨率的图标在世界里保持同一尺寸。</summary>
    public static float ComputePpu(int width, int height)
    {
        int maxDim = Math.Max(width, height);
        if (maxDim <= 0) return WorldPpu;
        return WorldPpu * maxDim / ReferencePixels;
    }

    /// <summary>
    /// 让图标在世界里与原版底图一样大（v0.5 CreateSpriteMatchingBaseSize 的公式）：
    /// PPU = 底图 PPU × max(1, 图标宽 / 底图宽, 图标高 / 底图高)。底图尺寸非法时返回 NaN，调用方回退。
    /// </summary>
    public static float MatchBasePpu(int iconWidth, int iconHeight, float baseWidth, float baseHeight, float basePpu)
    {
        if (iconWidth <= 0 || iconHeight <= 0 || baseWidth <= 0f || baseHeight <= 0f) return float.NaN;
        if (basePpu <= 0f) basePpu = 32f;
        float scale = Math.Max(1f, Math.Max(iconWidth / baseWidth, iconHeight / baseHeight));
        return basePpu * scale;
    }

    /// <summary>PNG 头 → PPU；非 PNG / 读取失败时回退到官方默认 8 PPU。</summary>
    public static float ResolvePpu(byte[]? header)
    {
        if (header != null && TryReadPngSize(header, out var w, out var h))
            return ComputePpu(w, h);
        return WorldPpu;
    }
}
