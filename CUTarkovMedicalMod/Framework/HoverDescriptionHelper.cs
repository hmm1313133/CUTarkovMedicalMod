using System;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 悬停描述辅助方法（Shift 展开已禁用，物品效果直接显示）。
/// </summary>
public static class HoverDescriptionHelper
{
    /// <summary>
    /// 此方法保留用于向后兼容旧 HoverPatch 调用，但不再执行任何操作。
    /// </summary>
    public static void StripEffectsWhenNotExpanded(ref (string, string) result)
    {
        // Shift 展开效果已取消，物品效果直接显示
    }
}
