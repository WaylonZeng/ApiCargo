using System.Net.Http;
using System.Text;
using System.Text.Json;
using ApiCargo.Models;

namespace ApiCargo.Services;

/// <summary>
/// 告警：向 Webhook 发送 POST（429、冷却等），fire-and-forget 不阻塞请求
/// </summary>
public class AlertService
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly Func<AppSettings> _loadSettings;
    private readonly Action<string, string, string, string, string> _dispatch;

    public AlertService(Func<AppSettings> loadSettings)
        : this(loadSettings, Fire)
    {
    }

    internal AlertService(
        Func<AppSettings> loadSettings,
        Action<string, string, string, string, string> dispatch)
    {
        _loadSettings = loadSettings ?? throw new ArgumentNullException(nameof(loadSettings));
        _dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
    }

    public void FireRateLimit(string providerId, string? providerName = null)
    {
        var settings = _loadSettings();
        if (string.IsNullOrWhiteSpace(settings.AlertWebhookUrl) || !settings.AlertOnRateLimit) return;
        _dispatch(settings.AlertWebhookUrl, "rate_limit", providerId, providerName ?? providerId, "Provider 返回 429 或限流");
    }

    public void FireCooldown(string providerId, string? providerName = null)
    {
        var settings = _loadSettings();
        if (string.IsNullOrWhiteSpace(settings.AlertWebhookUrl) || !settings.AlertOnCooldown) return;
        _dispatch(settings.AlertWebhookUrl, "cooldown", providerId, providerName ?? providerId, "Provider 触发冷却，已暂时跳过");
    }

    private static void Fire(string url, string eventType, string providerId, string providerName, string message)
    {
        var payload = new
        {
            @event = eventType,
            providerId,
            providerName,
            message,
            time = DateTime.UtcNow.ToString("O")
        };
        var json = JsonSerializer.Serialize(payload);
        _ = Task.Run(async () =>
        {
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                await HttpClient.PostAsync(url, content).ConfigureAwait(false);
            }
            catch { /* 静默忽略，不影响主流程 */ }
        });
    }
}
