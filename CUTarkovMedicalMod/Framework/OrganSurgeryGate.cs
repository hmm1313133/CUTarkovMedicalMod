namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 器官衰竭修复的智力门槛：只有操刀者智力 &gt; <see cref="MinIntellect"/> 才能做。
/// 多人时以本地操刀者（<see cref="PlayerCamera.main"/>）为准。
/// </summary>
internal static class OrganSurgeryGate
{
    internal const int MinIntellect = 5;

    internal static bool CanOperate(out int intellect)
    {
        intellect = 0;
        var body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        if (body == null) return false;
        var skills = body.skills;
        if (skills == null) return false;
        intellect = skills.INT;
        return intellect > MinIntellect;
    }
}
