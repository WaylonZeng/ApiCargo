namespace ApiCargo.Models;

/// <summary>设置页「记忆库嵌入 / 调度员」下拉项：绑定 ProviderModels 主键。</summary>
public sealed class MemoryBankModelPickItem
{
    public string ProviderModelId { get; init; } = "";
    public string Display { get; init; } = "";
}
