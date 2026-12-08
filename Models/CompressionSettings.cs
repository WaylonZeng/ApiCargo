namespace ApiCargo.Models;

/// <summary>
/// 提示词压缩相关设置（GUI 可配置，持久化到 CompressionSettings 表）
/// </summary>
public class CompressionSettings
{
    /// <summary>是否启用提示词压缩</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>触发阈值：提示词超过此 token 数才考虑压缩</summary>
    public int Threshold { get; set; } = 5000;

    /// <summary>最小重复块大小（tokens），小于此值的重复内容不替换（实际检测使用 20）</summary>
    public int MinBlockSize { get; set; } = 20;

    /// <summary>最小节省（tokens），净节省少于此值则不应用压缩（与 Proxy 使用压缩的 >100 一致）</summary>
    public int MinSavings { get; set; } = 100;

    /// <summary>使用短引用格式 {1}、{2}（否则为 [ref:R1] 等）</summary>
    public bool UseShortRef { get; set; } = true;

    /// <summary>安全边界：触发阈值 500~100 万、最小块 20~1 万、最小节省 0~100 万，避免极端值导致性能或逻辑问题。</summary>
    public const int MinThreshold = 500;
    public const int MaxThreshold = 1_000_000;
    public const int MinBlockSizeLimit = 20;
    public const int MaxBlockSizeLimit = 10_000;
    public const int MinSavingsLimit = 0;
    public const int MaxSavingsLimit = 1_000_000;

    /// <summary>返回套用安全边界后的副本，供压缩逻辑使用（即使用户或 DB 存了极端值也不会伤及性能）。</summary>
    public CompressionSettings ClampToSafeBounds()
    {
        return new CompressionSettings
        {
            Enabled = Enabled,
            Threshold = Math.Clamp(Threshold, MinThreshold, MaxThreshold),
            MinBlockSize = Math.Clamp(MinBlockSize, MinBlockSizeLimit, MaxBlockSizeLimit),
            MinSavings = Math.Clamp(MinSavings, MinSavingsLimit, MaxSavingsLimit),
            UseShortRef = UseShortRef
        };
    }
}
