namespace ApiCargo.Configuration;

/// <summary>
/// 管理 API 配置（端口、是否启用等）
/// </summary>
public class ManagementApiOptions
{
    /// <summary>监听端口，默认 8082</summary>
    public int Port { get; set; } = 8082;

    /// <summary>是否启用管理 API</summary>
    public bool Enabled { get; set; } = true;
}
