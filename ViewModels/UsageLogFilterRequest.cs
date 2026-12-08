namespace ApiCargo.ViewModels;

public class UsageLogFilterRequest
{
    public string? ProviderId { get; set; }
    public string? ProviderName { get; set; }
    public string? SubKeyId { get; set; }
    public string? SubKeyName { get; set; }
    public string? SearchText { get; set; }
}
