using ApiCargo.Models;
using ApiCargo.Services;

namespace ApiCargo.Tests;

public class AlertServiceTests
{
    [Fact]
    public void FireRateLimit_UsesInjectedSettingsProvider_WhenAlertEnabled()
    {
        var settings = new AppSettings
        {
            AlertWebhookUrl = "https://example.test/webhook",
            AlertOnRateLimit = true
        };
        (string url, string eventType, string providerId, string providerName, string message)? captured = null;

        var service = new AlertService(
            () => settings,
            (url, eventType, providerId, providerName, message) =>
            {
                captured = (url, eventType, providerId, providerName, message);
            });

        service.FireRateLimit("provider-a", "Provider A");

        var dispatched = Assert.IsType<(string url, string eventType, string providerId, string providerName, string message)>(captured);
        Assert.Equal("https://example.test/webhook", dispatched.url);
        Assert.Equal("rate_limit", dispatched.eventType);
        Assert.Equal("provider-a", dispatched.providerId);
        Assert.Equal("Provider A", dispatched.providerName);
        Assert.Equal("Provider 返回 429 或限流", dispatched.message);
    }

    [Fact]
    public void FireCooldown_DoesNotDispatch_WhenCooldownAlertDisabled()
    {
        var service = new AlertService(
            () => new AppSettings
            {
                AlertWebhookUrl = "https://example.test/webhook",
                AlertOnCooldown = false
            },
            (_, _, _, _, _) => throw new InvalidOperationException("dispatch should not be called"));

        service.FireCooldown("provider-a", "Provider A");
    }
}
