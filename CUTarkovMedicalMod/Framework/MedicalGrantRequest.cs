namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 物品发放请求：ConsoleSpawnPatch / WorldContainerLootSpawner / MedcrateStimSpawner
/// 与 30+ 个 ItemSystem.ConfigureSpawnedItem 之间的数据契约。
/// P0：从死代码 MedicalFramework.cs 中迁出为独立文件 —— 该文件其余 640 行无人调用，
/// 但本类仍被全库约 88 处引用，属于活代码，不能随死文件一起删除。
/// </summary>
public sealed class MedicalGrantRequest
{
    public MedicalGrantRequest(string itemKey, string displayName, int count, string source, string? gameItemId = null)
    {
        ItemKey = itemKey;
        DisplayName = displayName;
        Count = count;
        Source = source;
        GameItemId = gameItemId;
    }

    public string ItemKey { get; }
    public string DisplayName { get; }
    public int Count { get; }
    public string Source { get; }
    public string? GameItemId { get; }

    public string SpawnItemId => string.IsNullOrWhiteSpace(GameItemId) ? ItemKey : GameItemId!;

    public override string ToString()
    {
        return string.IsNullOrWhiteSpace(GameItemId)
            ? $"{DisplayName} x{Count} [{Source}]"
            : $"{DisplayName} x{Count} [{Source}]#{GameItemId}";
    }
}
