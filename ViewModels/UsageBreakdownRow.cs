namespace ApiCargo.ViewModels;

public class UsageBreakdownRow
{
    public int Rank { get; set; }
    public string TargetId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public int RequestCountValue { get; set; }
    public long TokenValue { get; set; }
    public decimal CostValue { get; set; }
    public double ShareValue { get; set; }
    public string ShareDisplay { get; set; } = string.Empty;
    public string RequestCountDisplay { get; set; } = string.Empty;
    public string TokenDisplay { get; set; } = string.Empty;
    public string CostDisplay { get; set; } = string.Empty;
}
