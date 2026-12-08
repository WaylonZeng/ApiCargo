using System.Reflection;
using System.Text.Json;
using ApiCargo.Models;
using ApiCargo.Services;
using Microsoft.AspNetCore.Http;
using System.Net.Security;

namespace ApiCargo.Tests;

public class ProxyServiceTests
{
    [Fact]
    public void AppendLocalModelsForProvider_UsesInjectedProviderModelLookup()
    {
        var proxy = new ProxyService(
            getProviderModelsByProviderId: providerId =>
            {
                Assert.Equal("provider-1", providerId);
                return
                [
                    new ProviderModel { ProviderId = providerId, ModelName = "repo-model-b", IsEnabled = true, Priority = 2 },
                    new ProviderModel { ProviderId = providerId, ModelName = "repo-model-a", IsEnabled = true, Priority = 1 }
                ];
            });

        var allModels = new List<object>();
        var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var provider = new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ModelsRaw = "fallback-model"
        };

        typeof(ProxyService)
            .GetMethod("AppendLocalModelsForProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [allModels, seenModels, provider]);

        var serialized = allModels.Select(model => JsonSerializer.Serialize(model)).ToArray();
        Assert.Equal(2, serialized.Length);
        Assert.Contains(serialized, item => item.Contains("\"id\":\"repo-model-a\"", StringComparison.Ordinal));
        Assert.Contains(serialized, item => item.Contains("\"id\":\"repo-model-b\"", StringComparison.Ordinal));
        Assert.DoesNotContain(serialized, item => item.Contains("fallback-model", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ForwardToProvider_UsesInjectedSettingsLoaderForWhitelistCheck()
    {
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings
            {
                WhitelistEnabled = true
            });

        var provider = new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ApiBase = "https://disallowed.example"
        };
        var request = new DefaultHttpContext().Request;
        request.Path = "/v1/chat/completions";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InvokePrivateTaskAsync<(HttpResponseMessage? response, Provider? used)>(
                proxy,
                "ForwardToProvider",
                provider,
                request,
                null,
                TimeSpan.FromSeconds(1),
                false,
                null));

        Assert.Contains("白名单", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwardToProvider_UsesInjectedApiKeyResolver()
    {
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings(),
            resolveProviderApiKey: provider =>
            {
                Assert.Equal("provider-1", provider.Id);
                return "resolved-api-key";
            });

        var handler = new CaptureHandler();
        SetPrivateField(proxy, "_httpClient", new HttpClient(handler));

        var provider = new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ApiBase = "https://api.openai.com"
        };
        var request = new DefaultHttpContext().Request;
        request.Path = "/v1/chat/completions";
        request.Headers.Accept = "application/json";

        var result = await InvokePrivateTaskAsync<(HttpResponseMessage? response, Provider? used)>(
            proxy,
            "ForwardToProvider",
            provider,
            request,
            "{}",
            TimeSpan.FromSeconds(1),
            false,
            null);

        Assert.Equal("resolved-api-key", handler.AuthorizationParameter);
        Assert.NotNull(result.response);
        Assert.Same(provider, result.used);
    }

    [Fact]
    public void GetEnabledProvidersForModels_UsesInjectedProviderCatalogAndSettings()
    {
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings { WhitelistEnabled = true },
            getAllProviders: () =>
            [
                new Provider { Id = "provider-2", Name = "Disabled", ApiBase = "https://api.openai.com", IsEnabled = false, Priority = 1 },
                new Provider { Id = "provider-3", Name = "Blocked", ApiBase = "https://disallowed.example", IsEnabled = true, Priority = 2 },
                new Provider { Id = "provider-1", Name = "Allowed", ApiBase = "https://api.openai.com", IsEnabled = true, Priority = 3 }
            ]);

        var providers = (IReadOnlyList<Provider>)typeof(ProxyService)
            .GetMethod("GetEnabledProvidersForModels", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [])!;

        Assert.Single(providers);
        Assert.Equal("provider-1", providers[0].Id);
    }

    [Fact]
    public void GetAllowedProvidersForSubKey_UsesInjectedProviderCatalog()
    {
        var proxy = new ProxyService(
            getAllProviders: () =>
            [
                new Provider { Id = "provider-2", Name = "Blocked", ApiBase = "https://api.openai.com", IsEnabled = true, Priority = 1 },
                new Provider { Id = "provider-1", Name = "Allowed Late", ApiBase = "https://api.openai.com", IsEnabled = true, Priority = 3 },
                new Provider { Id = "provider-3", Name = "Allowed Early", ApiBase = "https://api.openai.com", IsEnabled = true, Priority = 2 },
                new Provider { Id = "provider-4", Name = "Disabled", ApiBase = "https://api.openai.com", IsEnabled = false, Priority = 0 }
            ]);

        var subKey = new SubKey
        {
            AllowedProvidersRaw = "provider-1,provider-3,provider-4"
        };

        var providers = (IReadOnlyList<Provider>)typeof(ProxyService)
            .GetMethod("GetAllowedProvidersForSubKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [subKey, false])!;

        Assert.Equal(["provider-3", "provider-1"], providers.Select(p => p.Id).ToArray());
    }

    [Fact]
    public void ResolveSubKeyFromRequest_UsesInjectedSubKeyLookupById_ForInternalLoopbackAuth()
    {
        var expectedSubKey = new SubKey { Id = "subkey-1", Name = "Internal" };
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings { ManagementApiToken = "expected-token" },
            getSubKeyById: subKeyId =>
            {
                Assert.Equal("subkey-1", subKeyId);
                return expectedSubKey;
            });

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        context.Request.Headers[ProxyService.InternalSubKeyIdHeader] = "subkey-1";
        context.Request.Headers[ProxyService.InternalTokenHeader] = "expected-token";

        var result = ((SubKey? SubKey, bool MissingCredentials))typeof(ProxyService)
            .GetMethod("ResolveSubKeyFromRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [context])!;

        Assert.Same(expectedSubKey, result.SubKey);
        Assert.False(result.MissingCredentials);
    }

    [Fact]
    public void ResolveSubKeyFromRequest_UsesInjectedSubKeyLookupByHash_ForBearerKey()
    {
        var expectedSubKey = new SubKey { Id = "subkey-2", Name = "Bearer" };
        var proxy = new ProxyService(
            getSubKeyByKeyHash: keyHash =>
            {
                Assert.Equal(SubKeyRepository.ComputeHash("raw-secret-key"), keyHash);
                return expectedSubKey;
            });

        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer raw-secret-key";

        var result = ((SubKey? SubKey, bool MissingCredentials))typeof(ProxyService)
            .GetMethod("ResolveSubKeyFromRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [context])!;

        Assert.Same(expectedSubKey, result.SubKey);
        Assert.False(result.MissingCredentials);
    }

    [Fact]
    public void CreateHttpClientHandler_UsesInjectedSettingsLoaderForSslBypass()
    {
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings { SkipSslCertificateValidation = true });

        var handler = (HttpClientHandler)typeof(ProxyService)
            .GetMethod("CreateHttpClientHandler", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [])!;

        var callback = handler.ServerCertificateCustomValidationCallback;
        Assert.NotNull(callback);
        var allowed = callback(
            null!,
            null,
            null,
            SslPolicyErrors.RemoteCertificateChainErrors);

        Assert.True(allowed);
    }

    [Fact]
    public void GetRoutingPreference_UsesInjectedSettingsLoader()
    {
        var proxy = new ProxyService(
            loadSettings: () => new AppSettings
            {
                DefaultRoutingStrategy = "Balanced",
                LoadBalance = true
            });

        var subKey = new SubKey();
        var preference = (RoutingPreference)typeof(ProxyService)
            .GetMethod("GetRoutingPreference", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [subKey])!;

        Assert.Equal(BalanceStrategy.LeastBusy, preference.Strategy);
    }

    [Fact]
    public void AddUsageFailureLog_UsesInjectedUsageLogWriter()
    {
        UsageLog? captured = null;
        var proxy = new ProxyService(
            addUsageLog: log => captured = log);

        typeof(ProxyService)
            .GetMethod("AddUsageFailureLog", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["sub-1", "provider-1", "model-a", "timeout", 321L]);

        Assert.NotNull(captured);
        Assert.Equal("sub-1", captured!.SubKeyId);
        Assert.Equal("provider-1", captured.ProviderId);
        Assert.Equal("model-a", captured.Model);
        Assert.Equal("timeout", captured.Status);
        Assert.Equal(321L, captured.DurationMs);
    }

    [Fact]
    public void RecordCompressionLog_UsesInjectedCompressionLogWriter()
    {
        CompressionLog? captured = null;
        var proxy = new ProxyService(
            hasCompressionLogWriter: () => true,
            addCompressionLog: log => captured = log);

        typeof(ProxyService)
            .GetMethod("RecordCompressionLog", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy,
            [
                "sub-1",
                "provider-1",
                "requested-model",
                "actual-model",
                new CompressionResult
                {
                    WasCompressed = true,
                    Decision = "Compressed",
                    ReferencesUsed = 2,
                    CompressedTokens = 90,
                    SavedTokens = 30
                },
                120,
                true,
                80,
                20,
                500L,
                true,
                "success",
                false
            ]);

        Assert.NotNull(captured);
        Assert.Equal("sub-1", captured!.SubKeyId);
        Assert.Equal("provider-1", captured.ProviderId);
        Assert.Equal("actual-model", captured.ActualModel);
        Assert.True(captured.WasCompressed);
        Assert.Equal(100, captured.ActualTotalTokens);
    }

    [Fact]
    public void AddRequestLog_UsesInjectedRequestLogWriter()
    {
        RequestLog? captured = null;
        var proxy = new ProxyService(
            addRequestLog: log => captured = log);

        typeof(ProxyService)
            .GetMethod("AddRequestLog", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["trace-1", "sub-1", "provider-1", "model-a", "success", 456L, 1.23m, "memory", "user", 2, true]);

        Assert.NotNull(captured);
        Assert.Equal("trace-1", captured!.TraceId);
        Assert.Equal("sub-1", captured.SubKeyId);
        Assert.Equal("provider-1", captured.ProviderId);
        Assert.Equal("success", captured.Status);
        Assert.Equal(2, captured.RetryCount);
        Assert.True(captured.FallbackUsed);
    }

    [Fact]
    public void SaveSubKey_UsesInjectedSubKeySaver()
    {
        SubKey? captured = null;
        var proxy = new ProxyService(
            saveSubKey: subKey => captured = subKey);
        var subKey = new SubKey { Id = "sub-1", Name = "Saver" };

        typeof(ProxyService)
            .GetMethod("SaveSubKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [subKey]);

        Assert.Same(subKey, captured);
    }

    [Fact]
    public void AddUsageLogEntry_UsesInjectedUsageLogWriter()
    {
        UsageLog? captured = null;
        var proxy = new ProxyService(
            addUsageLog: log => captured = log);

        typeof(ProxyService)
            .GetMethod("AddUsageLogEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["sub-1", "provider-1", "model-a", 11, 22, 3.5m, "success", "memory", "user", 456L]);

        Assert.NotNull(captured);
        Assert.Equal("sub-1", captured!.SubKeyId);
        Assert.Equal("provider-1", captured.ProviderId);
        Assert.Equal("model-a", captured.Model);
        Assert.Equal(11, captured.InputTokens);
        Assert.Equal(22, captured.OutputTokens);
        Assert.Equal(3.5m, captured.Cost);
        Assert.Equal("memory", captured.CacheSource);
        Assert.Equal("user", captured.CacheScope);
        Assert.Equal(456L, captured.DurationMs);
    }

    [Fact]
    public void AddRoutingLog_UsesInjectedRoutingLogWriter()
    {
        RoutingLog? captured = null;
        var proxy = new ProxyService(
            addRoutingLog: log => captured = log);

        typeof(ProxyService)
            .GetMethod("AddRoutingLog", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["trace-1", "sub-1", "summary", "coding", "provider-1", "[]", 789, true]);

        Assert.NotNull(captured);
        Assert.Equal("trace-1", captured!.TraceId);
        Assert.Equal("sub-1", captured.SubKeyId);
        Assert.Equal("summary", captured.RequestSummary);
        Assert.Equal("coding", captured.ClassifiedType);
        Assert.Equal("provider-1", captured.SelectedProviderId);
        Assert.Equal("[]", captured.CandidatesJson);
        Assert.Equal(789, captured.LatencyMs);
        Assert.True(captured.Success);
    }

    [Fact]
    public async Task InjectMemoryBankIntoChatJsonAsync_UsesInjectedMemoryBankInjector()
    {
        var settings = new AppSettings();
        var cts = new CancellationTokenSource();
        var proxy = new ProxyService(
            injectMemoryBankIntoChatJsonAsync: (body, subKeyId, clientZone, modelName, injectedSettings, cancellationToken) =>
            {
                Assert.Equal("{\"messages\":[]}", body);
                Assert.Equal("sub-1", subKeyId);
                Assert.Equal("zone-a", clientZone);
                Assert.Equal("model-a", modelName);
                Assert.Same(settings, injectedSettings);
                Assert.Equal(cts.Token, cancellationToken);
                return Task.FromResult<string?>("{\"messages\":[{\"role\":\"system\",\"content\":\"memory\"}]}");
            });

        var result = await InvokePrivateTaskAsync<string?>(
            proxy,
            "InjectMemoryBankIntoChatJsonAsync",
            "{\"messages\":[]}",
            "sub-1",
            "zone-a",
            "model-a",
            settings,
            cts.Token);

        Assert.Equal("{\"messages\":[{\"role\":\"system\",\"content\":\"memory\"}]}", result);
    }

    [Fact]
    public void RecordMemoryBankExchange_UsesInjectedRecorder()
    {
        var settings = new AppSettings();
        var proxy = new ProxyService(
            recordMemoryBankExchange: (subKeyId, clientZone, traceId, modelName, requestBody, responseBody, injectedSettings) =>
            {
                Assert.Equal("sub-1", subKeyId);
                Assert.Equal("zone-a", clientZone);
                Assert.Equal("trace-1", traceId);
                Assert.Equal("model-a", modelName);
                Assert.Equal("request", requestBody);
                Assert.Equal("response", responseBody);
                Assert.Same(settings, injectedSettings);
            });

        typeof(ProxyService)
            .GetMethod("RecordMemoryBankExchange", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["sub-1", "zone-a", "trace-1", "model-a", "request", "response", settings]);
    }

    [Fact]
    public void GetUsageStatsByProviderForCurrentMonth_UsesInjectedUsageStatsLookup()
    {
        var expected = (IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>)
        [
            ("provider-1", 10L, 20L, 1.5m)
        ];
        var proxy = new ProxyService(
            getUsageStatsByProviderForCurrentMonth: subKeyId =>
            {
                Assert.Equal("sub-1", subKeyId);
                return expected;
            });

        var result = (IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>)typeof(ProxyService)
            .GetMethod("GetUsageStatsByProviderForCurrentMonth", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["sub-1"])!;

        Assert.Same(expected, result);
    }

    [Fact]
    public void GetDailyTokenUsageForProvider_UsesInjectedDailyTokenLookup()
    {
        var proxy = new ProxyService(
            getDailyTokenUsageByProvider: (subKeyId, providerId) =>
            {
                Assert.Equal("sub-1", subKeyId);
                Assert.Equal("provider-1", providerId);
                return 123L;
            });

        var result = (long)typeof(ProxyService)
            .GetMethod("GetDailyTokenUsageForProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, ["sub-1", "provider-1"])!;

        Assert.Equal(123L, result);
    }

    [Fact]
    public void GetCompressionSettings_UsesInjectedCompressionSettingsLoader()
    {
        var proxy = new ProxyService(
            loadCompressionSettings: () => new CompressionSettings
            {
                Threshold = 100,
                MinBlockSize = 1,
                MinSavings = -1
            });

        var result = (CompressionSettings)typeof(ProxyService)
            .GetMethod("GetCompressionSettings", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [])!;

        Assert.Equal(CompressionSettings.MinThreshold, result.Threshold);
        Assert.Equal(CompressionSettings.MinBlockSizeLimit, result.MinBlockSize);
        Assert.Equal(CompressionSettings.MinSavingsLimit, result.MinSavings);
    }

    [Fact]
    public void GetRoutableModels_UsesInjectedModelCatalogAndSettings()
    {
        var proxy = new ProxyService(
            getAllModels: () =>
            [
                new ProviderModel { Id = "model-1", ProviderId = "provider-1", ModelName = "model-a", IsEnabled = true, Priority = 1 }
            ],
            loadSettings: () => new AppSettings());

        var allProviders = new Dictionary<string, Provider>
        {
            ["provider-1"] = new Provider { Id = "provider-1", Name = "Provider One", IsEnabled = true, Priority = 1 }
        };

        var result = (IReadOnlyList<ProviderModel>)typeof(ProxyService)
            .GetMethod("GetRoutableModels", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(proxy, [allProviders])!;

        Assert.Single(result);
        Assert.Equal("model-a", result[0].ModelName);
    }

    private static async Task<T> InvokePrivateTaskAsync<T>(object target, string methodName, params object?[] args)
    {
        var task = (Task<T>)target.GetType()
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(target, args)!;

        return await task;
    }

    private static void SetPrivateField(object target, string fieldName, object? value)
    {
        target.GetType()
            .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(target, value);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? AuthorizationParameter { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}")
            });
        }
    }
}
