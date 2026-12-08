using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ApiCargo.Services;

/// <summary>
/// 本地代理 HTTP 服务，负责请求鉴权、模型路由、故障转移、日志记录与响应回写。
/// </summary>
public class ProxyService(
    RoutingEngine? routingEngine = null,
    ProviderCooldownService? cooldown = null,
    CircuitBreakerService? circuitBreaker = null,
    ProviderLoadTracker? loadTracker = null,
    ProviderRpmTracker? rpmTracker = null,
    ResponseCacheService? smartCache = null,
    AlertService? alertService = null,
    ProviderPerformanceTracker? perfTracker = null,
    TokenMonitorService? tokenMonitor = null,
    TokenRateLimitService? tokenRateLimit = null,
    RetryPolicyService? retryPolicy = null,
    PromptCompressionService? promptCompression = null,
    RequestContextAnalyzer? requestContextAnalyzer = null,
    DatabaseService? database = null,
    SettingsService? settingsService = null,
    ProviderRepository? providerRepo = null,
    ProviderModelRepository? providerModelRepo = null,
    SubKeyRepository? subKeyRepo = null,
    UsageLogRepository? usageLogRepo = null,
    CompressionLogRepository? compressionLogRepo = null,
    RequestLogRepository? requestLogRepo = null,
    RoutingLogRepository? routingLogRepo = null,
    CompressionSettingsRepository? compressionSettingsRepo = null,
    ProxyMemoryBankService? proxyMemoryBankService = null,
    Func<AppSettings>? loadSettings = null,
    Func<CompressionSettings>? loadCompressionSettings = null,
    Func<IReadOnlyList<Provider>>? getAllProviders = null,
    Func<IReadOnlyList<ProviderModel>>? getAllModels = null,
    Func<Provider, string>? resolveProviderApiKey = null,
    Func<string, IReadOnlyList<ProviderModel>>? getProviderModelsByProviderId = null,
    Func<string, SubKey?>? getSubKeyById = null,
    Func<string, SubKey?>? getSubKeyByKeyHash = null,
    Action<SubKey>? saveSubKey = null,
    Action<UsageLog>? addUsageLog = null,
    Action<RoutingLog>? addRoutingLog = null,
    Func<bool>? hasCompressionLogWriter = null,
    Action<CompressionLog>? addCompressionLog = null,
    Action<RequestLog>? addRequestLog = null,
    Func<string?, string, string, string, AppSettings, CancellationToken, Task<string?>>? injectMemoryBankIntoChatJsonAsync = null,
    Action<string, string, string, string, string?, string?, AppSettings>? recordMemoryBankExchange = null,
    Func<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>>? getUsageStatsByProviderForCurrentMonth = null,
    Func<string, string, long>? getDailyTokenUsageByProvider = null)
{
    public const string InternalSubKeyIdHeader = "X-ApiCargo-Internal-SubKeyId";
    public const string InternalTokenHeader = "X-ApiCargo-Internal-Token";
    private readonly RoutingEngine? _routingEngine = routingEngine;
    private readonly ProviderCooldownService? _cooldown = cooldown;
    private readonly CircuitBreakerService? _circuitBreaker = circuitBreaker;
    private readonly ProviderLoadTracker? _loadTracker = loadTracker;
    private readonly ProviderRpmTracker? _rpmTracker = rpmTracker;
    private readonly ResponseCacheService? _smartCache = smartCache;
    private readonly AlertService? _alertService = alertService;
    private readonly ProviderPerformanceTracker? _perfTracker = perfTracker;
    private readonly TokenMonitorService? _tokenMonitor = tokenMonitor ?? new TokenMonitorService();
    private readonly TokenRateLimitService? _tokenRateLimit = tokenRateLimit;
    private readonly RetryPolicyService _retryPolicy = retryPolicy ?? new RetryPolicyService();
    private readonly PromptCompressionService? _promptCompression = promptCompression ?? new PromptCompressionService();
    private readonly RequestContextAnalyzer _requestContextAnalyzer = requestContextAnalyzer ?? new RequestContextAnalyzer();
    private readonly DatabaseService? _database = database;
    private readonly Func<AppSettings> _loadSettings = loadSettings ?? (() => (settingsService ?? throw new InvalidOperationException("ProxyService settings are not configured.")).Load());
    private readonly Func<CompressionSettings> _loadCompressionSettings = loadCompressionSettings ?? (() => compressionSettingsRepo?.Get().ClampToSafeBounds() ?? new CompressionSettings().ClampToSafeBounds());
    private readonly Func<IReadOnlyList<Provider>> _getAllProviders = getAllProviders ?? (() => (providerRepo ?? throw new InvalidOperationException("ProxyService provider repository is not configured.")).GetAll());
    private readonly Func<IReadOnlyList<ProviderModel>> _getAllModels = getAllModels ?? (() => (providerModelRepo ?? throw new InvalidOperationException("ProxyService provider model repository is not configured.")).GetAll());
    private readonly Func<Provider, string> _resolveProviderApiKey = resolveProviderApiKey ?? (provider => (providerRepo ?? throw new InvalidOperationException("ProxyService provider repository is not configured.")).DecryptApiKey(provider));
    private readonly Func<string, IReadOnlyList<ProviderModel>> _getProviderModelsByProviderId = getProviderModelsByProviderId ?? (providerId => (providerModelRepo ?? throw new InvalidOperationException("ProxyService provider model repository is not configured.")).GetByProviderId(providerId));
    private readonly Func<string, SubKey?> _getSubKeyById = getSubKeyById ?? (subKeyId => (subKeyRepo ?? throw new InvalidOperationException("ProxyService subkey repository is not configured.")).GetById(subKeyId));
    private readonly Func<string, SubKey?> _getSubKeyByKeyHash = getSubKeyByKeyHash ?? (keyHash => (subKeyRepo ?? throw new InvalidOperationException("ProxyService subkey repository is not configured.")).GetByKeyHash(keyHash));
    private readonly Action<SubKey> _saveSubKey = saveSubKey ?? (subKey => (subKeyRepo ?? throw new InvalidOperationException("ProxyService subkey repository is not configured.")).Save(subKey));
    private readonly Action<UsageLog> _addUsageLog = addUsageLog ?? (log => (usageLogRepo ?? throw new InvalidOperationException("ProxyService usage log repository is not configured.")).Add(log));
    private readonly Action<RoutingLog> _addRoutingLog = addRoutingLog ?? (log => (routingLogRepo ?? throw new InvalidOperationException("ProxyService routing log repository is not configured.")).Add(log));
    private readonly Func<bool> _hasCompressionLogWriter = hasCompressionLogWriter ?? (() => compressionLogRepo != null);
    private readonly Action<CompressionLog> _addCompressionLog = addCompressionLog ?? (log => (compressionLogRepo ?? throw new InvalidOperationException("ProxyService compression log repository is not configured.")).Add(log));
    private readonly Action<RequestLog> _addRequestLog = addRequestLog ?? (log => (requestLogRepo ?? throw new InvalidOperationException("ProxyService request log repository is not configured.")).Add(log));
    private readonly Func<string?, string, string, string, AppSettings, CancellationToken, Task<string?>> _injectMemoryBankIntoChatJsonAsync =
        injectMemoryBankIntoChatJsonAsync ?? ((body, subKeyId, clientZone, modelName, settings, cancellationToken) =>
            (proxyMemoryBankService ?? throw new InvalidOperationException("ProxyService memory bank service is not configured.")).TryInjectIntoChatJsonAsync(body, subKeyId, clientZone, modelName, settings, cancellationToken));
    private readonly Action<string, string, string, string, string?, string?, AppSettings> _recordMemoryBankExchange =
        recordMemoryBankExchange ?? ((subKeyId, clientZone, traceId, modelName, requestBody, responseBody, settings) =>
            (proxyMemoryBankService ?? throw new InvalidOperationException("ProxyService memory bank service is not configured.")).TryRecordExchange(subKeyId, clientZone, traceId, modelName, requestBody, responseBody, settings));
    private readonly Func<string, IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)>> _getUsageStatsByProviderForCurrentMonth =
        getUsageStatsByProviderForCurrentMonth ?? (subKeyId => (usageLogRepo ?? throw new InvalidOperationException("ProxyService usage log repository is not configured.")).GetStatsBySubKeyAndProviderForCurrentMonth(subKeyId));
    private readonly Func<string, string, long> _getDailyTokenUsageByProvider =
        getDailyTokenUsageByProvider ?? ((subKeyId, providerId) => (usageLogRepo ?? throw new InvalidOperationException("ProxyService usage log repository is not configured.")).GetDailyTokenUsageBySubKeyAndProvider(subKeyId, providerId));
    private static readonly ConcurrentDictionary<string, int> ObservedContextWindowLimits = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, FailureGate> GlobalBlockedProviders = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, FailureGate> GlobalBlockedModels = new(StringComparer.OrdinalIgnoreCase);
    private WebApplication? _app;
    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private int _port;
    /// <summary>代理到上游模型服务的共享 HttpClient；关闭自动解压，由本服务统一处理响应流。</summary>
    private HttpClient? _httpClient;

    public bool IsRunning => _runTask != null && !_runTask.IsCompleted;

    public void Start(int port)
    {
        if (IsRunning) return;
        _port = port;
        var handler = CreateHttpClientHandler();
        // 关闭 HttpClient 自带超时，统一由外层 CancellationToken 控制请求生命周期。
        _httpClient = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _cts = new CancellationTokenSource();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = Array.Empty<string>()
        });
        builder.WebHost.ConfigureKestrel(opt => opt.ListenLocalhost(_port));
        builder.Services.AddSingleton(_ => _database ?? throw new InvalidOperationException("ProxyService database is not configured."));
        _app = builder.Build();

        _app.MapGet("/health", () => Results.Ok()); // 本地健康检查，供桌面端与外部探针快速确认代理可用。
        _app.MapPost("/v1/chat/completions", (Func<HttpContext, Task<IResult>>)HandleChatCompletions);
        _app.MapGet("/v1/models", (Func<HttpContext, Task<IResult>>)HandleModels);
        _app.Map("{**path}", (Func<HttpContext, Task<IResult>>)HandleProxy);

        _runTask = _app.RunAsync(_cts.Token);
        _runTask.ContinueWith(_ => OnStateChanged?.Invoke(false), TaskContinuationOptions.None);
        OnStateChanged?.Invoke(true);
    }

    public event Action<bool>? OnStateChanged;

    public async Task StopAsync()
    {
        if (_cts == null) return;
        await _cts.CancelAsync();
        _cts.Dispose();
        _cts = null;
        _httpClient?.Dispose();
        _httpClient = null;
        if (_app != null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
        _runTask = null;
        OnStateChanged?.Invoke(false);
    }

    /// <summary>创建上游请求使用的 HttpClientHandler，统一处理 SSL 校验策略和底层连接选项。</summary>
    private HttpClientHandler CreateHttpClientHandler()
    {
        var handler = new HttpClientHandler();
        // Disable automatic decompression - we'll handle it manually to avoid double-decompression issues
        handler.AutomaticDecompression = System.Net.DecompressionMethods.None;
        handler.ServerCertificateCustomValidationCallback = (_, __, ___, sslPolicyErrors) =>
        {
            if (_loadSettings().SkipSslCertificateValidation) return true;
            return sslPolicyErrors == SslPolicyErrors.None;
        };
        return handler;
    }

    /// <summary>判断该状态码是否应触发 provider 冷却，覆盖限流、鉴权失败、超时与上游故障等场景。</summary>
    private static bool IsCooldownStatusCode(System.Net.HttpStatusCode statusCode) =>
        statusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.RequestTimeout
            or System.Net.HttpStatusCode.InternalServerError or System.Net.HttpStatusCode.BadGateway
            or System.Net.HttpStatusCode.ServiceUnavailable;

    private RoutingPreference GetRoutingPreference(SubKey subKey)
    {
        var settings = _loadSettings();
        var strategy = ParseStrategy(settings.DefaultRoutingStrategy, BalanceStrategy.Balanced);
        if (!string.IsNullOrWhiteSpace(subKey.RoutingStrategyRaw))
            strategy = ParseStrategy(subKey.RoutingStrategyRaw, strategy);
        if (settings.LoadBalance && strategy == BalanceStrategy.Balanced)
            strategy = BalanceStrategy.LeastBusy;
        return new RoutingPreference { Strategy = strategy };
    }

    private static BalanceStrategy ParseStrategy(string? raw, BalanceStrategy fallback = BalanceStrategy.Balanced)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        return raw.Trim() switch
        {
            "CostFirst" => BalanceStrategy.CostFirst,
            "QualityFirst" => BalanceStrategy.QualityFirst,
            "SpeedFirst" => BalanceStrategy.SpeedFirst,
            "Value" => BalanceStrategy.Value,
            "BestMatch" => BalanceStrategy.BestMatch,
            "Shuffle" => BalanceStrategy.Shuffle,
            "LeastBusy" => BalanceStrategy.LeastBusy,
            "RateLimitAware" => BalanceStrategy.RateLimitAware,
            _ => fallback
        };
    }

    private IReadOnlyList<ProviderModel> GetRoutableModels(IReadOnlyDictionary<string, Provider> allProviders)
    {
        var merged = RoutingEngine.GetAllModelsWithLegacyFallback(allProviders.Values, _getAllModels());
        return ProxyMemoryBankService.ExcludeDispatcherFromRouting(merged, _loadSettings());
    }

    private double GetLoadBalancePressure(string providerId, int rpmLimit)
    {
        var load = _loadTracker?.GetCurrentLoad(providerId) ?? 0;
        if (rpmLimit <= 0 || _rpmTracker == null)
            return load;

        var rpmUsed = _rpmTracker.GetCountInLastMinute(providerId);
        return load + ((double)rpmUsed / Math.Max(1, rpmLimit));
    }

    private List<(Provider Provider, ProviderModel Model)> OrderModelsForFallback(
        IEnumerable<ProviderModel> models,
        IReadOnlyDictionary<string, Provider> allProviders,
        bool loadBalanceEnabled)
    {
        var candidates = models
            .Where(model => allProviders.ContainsKey(model.ProviderId))
            .Select(model => (Provider: allProviders[model.ProviderId], Model: model));

        if (!loadBalanceEnabled)
            return candidates
                .OrderBy(item => item.Model.Priority)
                .ThenBy(item => item.Provider.Priority)
                .ToList();

        return candidates
            .OrderBy(item => GetLoadBalancePressure(item.Provider.Id, item.Model.RpmLimit))
            .ThenBy(item => item.Provider.Priority)
            .ThenBy(item => item.Model.Priority)
            .ToList();
    }

    private List<Provider> OrderProvidersForFallback(IEnumerable<Provider> providers, bool loadBalanceEnabled)
    {
        if (!loadBalanceEnabled)
            return providers.OrderBy(provider => provider.Priority).ToList();

        return providers
            .OrderBy(provider => GetLoadBalancePressure(provider.Id, provider.RpmLimit))
            .ThenBy(provider => provider.Priority)
            .ToList();
    }

    private IReadOnlyList<RoutingCandidateDiagnostic> BuildOrderedModelDiagnostics(IEnumerable<(Provider Provider, ProviderModel Model)> orderedModels, string? requestedModel = null)
    {
        return orderedModels
            .Select((item, index) =>
            {
                var perfSnapshot = _perfTracker?.GetScopedPerformanceSnapshot(item.Provider.Id, item.Model.ModelName)
                    ?? new ProviderPerformanceTracker.ScopedPerformanceSnapshot(new ProviderPerformanceTracker.PerformanceSnapshot(1000, 0.95, 0), "default");
                var perf = perfSnapshot.Snapshot;
                return new RoutingCandidateDiagnostic
                {
                    Rank = index + 1,
                    ProviderId = item.Provider.Id,
                    ProviderName = item.Provider.Name,
                    ModelId = item.Model.Id,
                    ModelName = item.Model.ModelName,
                    LegacyDerived = item.Model.Id.StartsWith("legacy::", StringComparison.OrdinalIgnoreCase),
                    Score = 0,
                    MatchCount = 0,
                    ModelMatch = GetRequestedModelMatch(item.Provider, item.Model, requestedModel),
                    RpmHeadroom = item.Model.RpmLimit > 0 && _rpmTracker != null
                        ? Math.Max(0, item.Model.RpmLimit - _rpmTracker.GetCountInLastMinute(item.Provider.Id))
                        : int.MaxValue,
                    RequestCount = perf.RequestCount,
                    SuccessRate = perf.SuccessRate,
                    EwmaLatencyMs = perf.EwmaLatencyMs,
                    TaskFit = 0,
                    Quality = 0,
                    Reliability = perf.SuccessRate,
                    Delivery = 0,
                    CostEfficiency = 0,
                    ContextFit = 0,
                    LoadScore = 0,
                    RpmScore = 0,
                    RequestedModelBonus = GetRequestedModelBonus(item.Provider, item.Model, requestedModel),
                    PerformanceScope = perfSnapshot.Scope
                };
            })
            .ToList();
    }

    private IReadOnlyList<RoutingCandidateDiagnostic> AlignRoutingDiagnostics(
        IReadOnlyList<RoutingCandidateDiagnostic> diagnostics,
        IReadOnlyList<(Provider Provider, ProviderModel Model)> orderedModels,
        string? requestedModel = null)
    {
        if (orderedModels.Count == 0)
            return Array.Empty<RoutingCandidateDiagnostic>();

        if (diagnostics.Count == 0)
            return BuildOrderedModelDiagnostics(orderedModels, requestedModel);

        var lookup = diagnostics.ToDictionary(
            d => $"{d.ProviderId}::{d.ModelId}",
            d => d,
            StringComparer.OrdinalIgnoreCase);

        return orderedModels
            .Select((item, index) =>
            {
                var key = $"{item.Provider.Id}::{item.Model.Id}";
                if (lookup.TryGetValue(key, out var diagnostic))
                {
                    return CloneDiagnostic(diagnostic, index + 1);
                }

                return CloneDiagnostic(BuildOrderedModelDiagnostics([item], requestedModel)[0], index + 1);
            })
            .ToList();
    }

    private static RoutingCandidateDiagnostic CloneDiagnostic(RoutingCandidateDiagnostic diagnostic, int rank) => new()
    {
        Rank = rank,
        ProviderId = diagnostic.ProviderId,
        ProviderName = diagnostic.ProviderName,
        ModelId = diagnostic.ModelId,
        ModelName = diagnostic.ModelName,
        LegacyDerived = diagnostic.LegacyDerived,
        Score = diagnostic.Score,
        ModelMatch = diagnostic.ModelMatch,
        MatchCount = diagnostic.MatchCount,
        RpmHeadroom = diagnostic.RpmHeadroom,
        RequestCount = diagnostic.RequestCount,
        SuccessRate = diagnostic.SuccessRate,
        EwmaLatencyMs = diagnostic.EwmaLatencyMs,
        TaskFit = diagnostic.TaskFit,
        Quality = diagnostic.Quality,
        Reliability = diagnostic.Reliability,
        Delivery = diagnostic.Delivery,
        CostEfficiency = diagnostic.CostEfficiency,
        ContextFit = diagnostic.ContextFit,
        LoadScore = diagnostic.LoadScore,
        RpmScore = diagnostic.RpmScore,
        RequestedModelBonus = diagnostic.RequestedModelBonus,
        PerformanceScope = diagnostic.PerformanceScope
    };

    private static List<(Provider Provider, ProviderModel Model)> ApplyRequestedModelConstraint(
        IReadOnlyList<(Provider Provider, ProviderModel Model)> orderedModels,
        string? requestedModel,
        bool enforceRequestedModel)
    {
        if (orderedModels.Count == 0 || !HasExplicitRequestedModel(requestedModel, enforceRequestedModel))
        {
            return orderedModels.ToList();
        }

        var exactMatches = orderedModels
            .Where(item => GetRequestedModelMatch(item.Provider, item.Model, requestedModel) == 2)
            .ToList();
        if (exactMatches.Count > 0)
        {
            return exactMatches;
        }

        var fuzzyMatches = orderedModels
            .Where(item => GetRequestedModelMatch(item.Provider, item.Model, requestedModel) == 1)
            .ToList();
        if (fuzzyMatches.Count > 0)
        {
            return fuzzyMatches;
        }

        return [];
    }

    private static int GetRequestedModelMatch(Provider provider, ProviderModel model, string? requestedModel)
    {
        if (string.IsNullOrWhiteSpace(requestedModel))
            return 0;

        var want = requestedModel.Trim();
        if (string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (GetRequestedModelMatchCore(model.ModelName, want) is var directMatch && directMatch > 0)
            return directMatch;

        if (GetActualModelIdForProvider(want, provider) is { } providerResolved &&
            !string.IsNullOrWhiteSpace(providerResolved) &&
            !string.Equals(providerResolved, want, StringComparison.OrdinalIgnoreCase))
        {
            return GetRequestedModelMatchCore(model.ModelName, providerResolved);
        }

        return 0;
    }

    private static int GetRequestedModelMatchCore(string modelName, string requestedModel)
    {
        if (string.Equals(modelName, requestedModel, StringComparison.OrdinalIgnoreCase))
            return 2;

        var modelSlug = ExtractModelSlug(modelName);
        var requestedSlug = ExtractModelSlug(requestedModel);
        if (string.Equals(modelSlug, requestedSlug, StringComparison.OrdinalIgnoreCase))
            return 2;

        var normalizedModel = NormalizeModelIdentifier(modelName);
        var normalizedRequested = NormalizeModelIdentifier(requestedModel);
        if (!string.IsNullOrEmpty(normalizedModel) &&
            string.Equals(normalizedModel, normalizedRequested, StringComparison.Ordinal))
        {
            return 2;
        }

        if (modelName.Contains(requestedModel, StringComparison.OrdinalIgnoreCase) ||
            requestedModel.Contains(modelName, StringComparison.OrdinalIgnoreCase) ||
            modelSlug.Contains(requestedSlug, StringComparison.OrdinalIgnoreCase) ||
            requestedSlug.Contains(modelSlug, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (!string.IsNullOrEmpty(normalizedModel) &&
            !string.IsNullOrEmpty(normalizedRequested) &&
            (normalizedModel.Contains(normalizedRequested, StringComparison.Ordinal) ||
             normalizedRequested.Contains(normalizedModel, StringComparison.Ordinal)))
        {
            return 1;
        }

        return 0;
    }

    private static double GetRequestedModelBonus(Provider provider, ProviderModel model, string? requestedModel)
        => GetRequestedModelMatch(provider, model, requestedModel) switch
        {
            2 => 0.10,
            1 => 0.04,
            _ => 0
        };

    private static bool HasExplicitRequestedModel(string? requestedModel, bool enforceRequestedModel)
        => enforceRequestedModel &&
           !string.IsNullOrWhiteSpace(requestedModel) &&
           !string.Equals(requestedModel, "auto", StringComparison.OrdinalIgnoreCase);

    private static string GetRequestedModelMode(
        string? requestedModel,
        bool routingOverridesClientModel,
        RequestRoutingContext? requestContext)
    {
        if (string.IsNullOrWhiteSpace(requestedModel) ||
            string.Equals(requestedModel, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return "auto";
        }

        if (routingOverridesClientModel)
            return "override";

        if (string.Equals(requestContext?.ProfileId, RequestContextAnalyzer.OpenClawProfileId, StringComparison.OrdinalIgnoreCase))
            return "hint";

        return "strict";
    }

    private static string GetRoutingClassifiedType(TaskProfile? profile, bool simpleRouting, bool intelligentRouting)
    {
        if (profile != null)
            return profile.Type.ToString();

        if (simpleRouting)
            return "SimpleRouting";

        return intelligentRouting ? "PriorityFallback" : "PriorityRouting";
    }

    private static string BuildRoutingRequestSummary(
        TaskProfile? profile,
        string traceId,
        string? requestedModel,
        string requestedModelMode,
        BalanceStrategy strategy,
        bool isStreaming,
        int estimatedTokens,
        bool compressed,
        RequestRoutingContext? requestContext = null)
    {
        var payload = new
        {
            traceId,
            type = profile?.Type.ToString() ?? "Unknown",
            complexity = profile?.Complexity.ToString() ?? "Unknown",
            requestedModel,
            requestedModelMode,
            strategy = strategy.ToString(),
            isStreaming,
            estimatedTokens,
            compressed,
            sessionMode = requestContext?.Mode ?? "standard",
            profileId = requestContext?.ProfileId ?? "standard",
            capabilityLock = requestContext?.CapabilityLockActive ?? false,
            lockReason = requestContext?.LockReason ?? "none",
            stickyPolicy = requestContext?.StickyPolicy ?? "none",
            stickyPolicyBase = requestContext?.StickyPolicyBase ?? "none",
            stickyBreakReason = requestContext?.StickyBreakReason ?? "none",
            strongSignal = requestContext?.StrongSignal ?? false,
            fallbackFingerprint = requestContext?.UsedFallbackFingerprint ?? false,
            sessionKeyPresent = !string.IsNullOrWhiteSpace(requestContext?.SessionKey),
            requiredCapabilities = requestContext?.RequiredCapabilities ?? Array.Empty<string>(),
            preferredCapabilities = requestContext?.PreferredCapabilities ?? Array.Empty<string>(),
            signals = requestContext?.Signals ?? Array.Empty<string>(),
            blockedProviderIds = requestContext?.BlockedProviderIds ?? Array.Empty<string>(),
            blockedModelKeys = requestContext?.BlockedModelKeys ?? Array.Empty<string>(),
            stickyProviderId = requestContext?.StickyProviderId,
            stickyModelName = requestContext?.StickyModelName
        };
        return JsonSerializer.Serialize(payload);
    }

    private static string CreateTraceId() => Guid.NewGuid().ToString("N")[..16];

    private static bool ShouldCaptureSseTrace(RequestRoutingContext? requestContext, HttpRequest request, bool isStreaming)
    {
        if (!isStreaming)
            return false;

        if (string.Equals(requestContext?.ProfileId, RequestContextAnalyzer.OpenClawProfileId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (requestContext?.CapabilityLockActive == true ||
            string.Equals(requestContext?.Mode, "desktop-agent", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requestContext?.Mode, "tool-agent", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var userAgent = request.Headers.UserAgent.ToString();
        if (!string.IsNullOrWhiteSpace(userAgent) &&
            userAgent.Contains("openclaw", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return request.Headers.ContainsKey("openclaw-session-id") ||
               request.Headers.ContainsKey("openclaw-conversation-id") ||
               request.Headers.ContainsKey("x-session-id") ||
               request.Headers.ContainsKey("x-conversation-id");
    }

    private static void WriteSseTraceStart(
        StreamTraceCollector traceCollector,
        RequestRoutingContext requestContext,
        HttpRequest request,
        string requestPath,
        string? requestedModel,
        Provider? provider,
        ProviderModel? model,
        string? contentType,
        bool isSseStream)
    {
        var payload = JsonSerializer.Serialize(new
        {
            trace = traceCollector.TraceId,
            phase = "start",
            mode = requestContext.Mode,
            profileId = requestContext.ProfileId,
            lockReason = requestContext.LockReason,
            capabilityLock = requestContext.CapabilityLockActive,
            strongSignal = requestContext.StrongSignal,
            stickyPolicy = requestContext.StickyPolicy,
            sessionKey = TruncateForLog(requestContext.SessionKey, 48),
            requestPath,
            requestedModel,
            provider = provider?.Name,
            providerId = provider?.Id,
            model = model?.ModelName,
            contentType,
            isSseStream,
            accept = TruncateForLog(request.Headers.Accept.ToString(), 120),
            userAgent = TruncateForLog(request.Headers.UserAgent.ToString(), 120),
            requiredCapabilities = requestContext.RequiredCapabilities,
            preferredCapabilities = requestContext.PreferredCapabilities,
            signals = requestContext.Signals
        });
        DiagnosticLog.Write("SSETrace", payload);
    }

    private static void WriteSseTraceEnd(
        StreamTraceCollector traceCollector,
        RequestRoutingContext requestContext,
        Provider? provider,
        ProviderModel? model,
        string outcome,
        long durationMs,
        string? streamTail,
        string? errorMessage)
    {
        var tailModel = "";
        var tailInputTokens = 0;
        var tailOutputTokens = 0;
        var tailCost = 0m;
        var tailTotalTokens = 0;
        if (!string.IsNullOrWhiteSpace(streamTail))
        {
            TryParseUsageFromStreamTail(streamTail, out tailModel, out tailInputTokens, out tailOutputTokens, out tailCost, out tailTotalTokens);
        }

        var payload = JsonSerializer.Serialize(new
        {
            trace = traceCollector.TraceId,
            phase = "end",
            outcome,
            mode = requestContext.Mode,
            provider = provider?.Name,
            providerId = provider?.Id,
            model = model?.ModelName,
            durationMs,
            dataEvents = traceCollector.DataEventCount,
            keepAliveCount = traceCollector.KeepAliveCount,
            textChars = traceCollector.TextCharsObserved,
            sawDone = traceCollector.SawDone,
            sawToolCalls = traceCollector.SawToolCalls,
            sawUsage = traceCollector.SawUsage,
            finishReason = traceCollector.FinishReason,
            lastChunkType = traceCollector.LastChunkType,
            lastModel = traceCollector.LastModel,
            tailModel,
            tailInputTokens,
            tailOutputTokens,
            tailTotalTokens,
            head = traceCollector.HeadEvents,
            tail = traceCollector.TailEvents,
            error = TruncateForLog(errorMessage, 240)
        });
        DiagnosticLog.Write("SSETrace", payload);
    }

    private static string CompactWhitespaceForLog(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        return string.Join(" ", value
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static string TruncateForLog(string? value, int maxLength = 120)
    {
        var compact = CompactWhitespaceForLog(value);
        if (compact.Length <= maxLength)
            return compact;

        return compact[..maxLength] + "...";
    }

    private static string? TryExtractFinishReason(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var name in new[] { "finish_reason", "finishReason", "stop_reason", "stopReason" })
        {
            if (root.TryGetProperty(name, out var direct) && direct.ValueKind == JsonValueKind.String)
            {
                var value = direct.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }

        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
        {
            foreach (var choice in choices.EnumerateArray())
            {
                var nested = TryExtractFinishReason(choice);
                if (!string.IsNullOrWhiteSpace(nested))
                    return nested;
            }
        }

        foreach (var key in new[] { "response", "data", "result", "body", "output" })
        {
            if (root.TryGetProperty(key, out var nested))
            {
                var value = TryExtractFinishReason(nested);
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }
        }

        return null;
    }

    private static bool ContainsToolCallMarker(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name.Equals("tool_calls", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Equals("function_call", StringComparison.OrdinalIgnoreCase) ||
                        property.Name.Equals("tool_call_id", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (property.Name.Equals("type", StringComparison.OrdinalIgnoreCase) &&
                        property.Value.ValueKind == JsonValueKind.String)
                    {
                        var type = property.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(type) &&
                            (type.Contains("tool", StringComparison.OrdinalIgnoreCase) ||
                             type.Contains("function", StringComparison.OrdinalIgnoreCase)))
                        {
                            return true;
                        }
                    }

                    if (ContainsToolCallMarker(property.Value))
                        return true;
                }

                return false;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (ContainsToolCallMarker(item))
                        return true;
                }

                return false;

            default:
                return false;
        }
    }

    private static List<(Provider Provider, ProviderModel Model)> ApplyRoutingContextGuards(
        IReadOnlyList<(Provider Provider, ProviderModel Model)> orderedModels,
        RequestRoutingContext requestContext)
    {
        if (orderedModels.Count == 0 || !requestContext.CapabilityLockActive)
        {
            return orderedModels.ToList();
        }

        var guarded = orderedModels.ToList();
        PruneGlobalFailureMemory();

        if (requestContext.RequiredCapabilities.Count > 0)
        {
            var filtered = guarded
                .Where(item => ModelCapabilityHelper.SupportsAll(
                    item.Model,
                    item.Provider,
                    requestContext.RequiredCapabilities))
                .ToList();

            if (filtered.Count > 0)
            {
                guarded = filtered;
            }
        }

        var globallyFiltered = guarded
            .Where(item =>
                !GlobalBlockedProviders.ContainsKey(item.Provider.Id) &&
                !GlobalBlockedModels.ContainsKey(RequestContextAnalyzer.BuildScopedModelKey(item.Provider.Id, item.Model.ModelName)))
            .ToList();

        if (globallyFiltered.Count > 0)
        {
            guarded = globallyFiltered;
        }

        var blockedProviderIds = requestContext.BlockedProviderIds.Count == 0
            ? null
            : new HashSet<string>(requestContext.BlockedProviderIds, StringComparer.OrdinalIgnoreCase);
        var blockedModelKeys = requestContext.BlockedModelKeys.Count == 0
            ? null
            : new HashSet<string>(requestContext.BlockedModelKeys, StringComparer.OrdinalIgnoreCase);

        if ((blockedProviderIds?.Count ?? 0) > 0 || (blockedModelKeys?.Count ?? 0) > 0)
        {
            var filtered = guarded
                .Where(item =>
                    !(blockedProviderIds?.Contains(item.Provider.Id) ?? false) &&
                    !(blockedModelKeys?.Contains(RequestContextAnalyzer.BuildScopedModelKey(item.Provider.Id, item.Model.ModelName)) ?? false))
                .ToList();

            if (filtered.Count > 0)
            {
                guarded = filtered;
            }
        }

        var ranked = guarded
            .Select((item, index) => new
            {
                item.Provider,
                item.Model,
                Index = index,
                GloballyBlockedProvider = GlobalBlockedProviders.ContainsKey(item.Provider.Id),
                GloballyBlockedModel = GlobalBlockedModels.ContainsKey(RequestContextAnalyzer.BuildScopedModelKey(item.Provider.Id, item.Model.ModelName)),
                BlockedProvider = blockedProviderIds?.Contains(item.Provider.Id) ?? false,
                BlockedModel = blockedModelKeys?.Contains(RequestContextAnalyzer.BuildScopedModelKey(item.Provider.Id, item.Model.ModelName)) ?? false,
                Sticky = AllowsExactModelStickiness(requestContext.StickyPolicy) &&
                    ModelCapabilityHelper.IsStickyMatch(
                        item.Model,
                        item.Provider,
                        requestContext.StickyProviderId,
                        requestContext.StickyModelName),
                SameProvider = AllowsProviderFamilyStickiness(requestContext.StickyPolicy) &&
                    !string.IsNullOrWhiteSpace(requestContext.StickyProviderId) &&
                    string.Equals(item.Provider.Id, requestContext.StickyProviderId, StringComparison.OrdinalIgnoreCase),
                PreferredMatchCount = ModelCapabilityHelper.CountMatchingCapabilities(
                    item.Model,
                    item.Provider,
                    requestContext.PreferredCapabilities),
                ContextAffinity = GetRoutingContextAffinity(item.Provider, item.Model, requestContext),
                RiskyFrontAgent = string.Equals(requestContext.ProfileId, RequestContextAnalyzer.OpenClawProfileId, StringComparison.OrdinalIgnoreCase) &&
                    ModelCapabilityHelper.IsPureCoderWithoutExplicitAgentSupport(item.Model, item.Provider)
            })
            .ToList();

        if (string.Equals(requestContext.ProfileId, RequestContextAnalyzer.OpenClawProfileId, StringComparison.OrdinalIgnoreCase))
        {
            var safer = ranked.Where(item => !item.RiskyFrontAgent).ToList();
            if (safer.Count > 0)
            {
                ranked = safer;
            }
        }

        return ranked
            .OrderBy(item => item.GloballyBlockedProvider || item.GloballyBlockedModel || item.BlockedProvider || item.BlockedModel)
            .ThenByDescending(item => item.Sticky)
            .ThenByDescending(item => item.SameProvider)
            .ThenByDescending(item => item.ContextAffinity)
            .ThenByDescending(item => item.PreferredMatchCount)
            .ThenBy(item => item.Index)
            .Select(item => (item.Provider, item.Model))
            .ToList();
    }

    private static int GetRoutingContextAffinity(Provider provider, ProviderModel model, RequestRoutingContext requestContext)
    {
        var score = 0;

        if (HasSignal(requestContext, "tool-schema") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.ToolCalls))
        {
            score += 25;
        }

        if (HasSignal(requestContext, "browser-tools") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.BrowserLoop))
        {
            score += 120;
        }

        if (HasSignal(requestContext, "shell-tools") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.ShellLoop))
        {
            score += 70;
        }

        if (HasSignal(requestContext, "vision-input") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Vision))
        {
            score += 60;
        }

        if (HasSignal(requestContext, "desktop-markers") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.ComputerUse))
        {
            score += 40;
        }

        if (string.Equals(requestContext.ProfileId, RequestContextAnalyzer.OpenClawProfileId, StringComparison.OrdinalIgnoreCase))
        {
            if (HasSignal(requestContext, "openclaw-tools"))
            {
                score += 20;
            }

            if (HasSignal(requestContext, "snapshot-markers") && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.BrowserLoop))
            {
                score += 25;
            }
        }

        score += ModelCapabilityHelper.CountMatchingCapabilities(model, provider, requestContext.PreferredCapabilities) * 12;
        return score;
    }

    private static bool HasSignal(RequestRoutingContext requestContext, string signal)
        => requestContext.Signals.Any(value => string.Equals(value, signal, StringComparison.OrdinalIgnoreCase));

    private static bool AllowsExactModelStickiness(string stickyPolicy)
        => stickyPolicy.Contains("exact-model", StringComparison.OrdinalIgnoreCase);

    private static bool AllowsProviderFamilyStickiness(string stickyPolicy)
        => stickyPolicy.Contains("provider-family", StringComparison.OrdinalIgnoreCase);

    private static string? SerializeRoutingCandidates(IReadOnlyList<RoutingCandidateDiagnostic> diagnostics, Provider? selectedProvider, ProviderModel? selectedModel, string? actualModel)
    {
        if (diagnostics.Count == 0)
            return null;

        var payload = new
        {
            selectedProviderId = selectedProvider?.Id,
            selectedModel = selectedModel?.ModelName,
            actualModel,
            candidates = diagnostics.Select(d => new
            {
                d.Rank,
                d.ProviderId,
                d.ProviderName,
                d.ModelId,
                d.ModelName,
                d.LegacyDerived,
                d.Score,
                d.ModelMatch,
                d.MatchCount,
                d.RpmHeadroom,
                d.RequestCount,
                d.SuccessRate,
                d.EwmaLatencyMs,
                d.TaskFit,
                d.Quality,
                d.Reliability,
                d.Delivery,
                d.CostEfficiency,
                d.ContextFit,
                d.LoadScore,
                d.RpmScore,
                d.RequestedModelBonus,
                d.PerformanceScope,
                selected = selectedProvider != null
                    && selectedModel != null
                    && string.Equals(d.ProviderId, selectedProvider.Id, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(d.ModelName, selectedModel.ModelName, StringComparison.OrdinalIgnoreCase)
            })
        };

        return JsonSerializer.Serialize(payload);
    }

    private static bool ShouldRecordCompressionLog(CompressionSettings settings, int originalEstimatedTokens)
        => settings.Enabled && originalEstimatedTokens >= settings.Threshold;

    private static string ResolveCompressionDecision(CompressionResult? compressionResult, bool usedCompressedRequest, bool success)
    {
        if (compressionResult == null)
            return "NotAttempted";

        if (compressionResult.WasCompressed && usedCompressedRequest)
            return "Applied";

        if (compressionResult.WasCompressed && !usedCompressedRequest)
            return success ? "FallbackToOriginal" : "PreparedButFailed";

        return compressionResult.Decision;
    }

    private void AddUsageFailureLog(
        string subKeyId,
        string? providerId,
        string? model,
        string status,
        long durationMs)
    {
        _addUsageLog(new UsageLog
        {
            SubKeyId = subKeyId,
            ProviderId = providerId ?? "unknown",
            Model = model ?? string.Empty,
            InputTokens = 0,
            OutputTokens = 0,
            Cost = 0,
            Status = status,
            DurationMs = durationMs
        });
    }

    private void SaveSubKey(SubKey subKey) => _saveSubKey(subKey);

    private void AddUsageLogEntry(
        string subKeyId,
        string providerId,
        string? model,
        int inputTokens,
        int outputTokens,
        decimal cost,
        string status,
        string? cacheSource,
        string? cacheScope,
        long durationMs)
    {
        _addUsageLog(new UsageLog
        {
            SubKeyId = subKeyId,
            ProviderId = providerId,
            Model = model ?? string.Empty,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            Cost = cost,
            Status = status,
            CacheSource = cacheSource ?? string.Empty,
            CacheScope = cacheScope ?? string.Empty,
            DurationMs = durationMs
        });
    }

    private void AddRoutingLog(
        string traceId,
        string subKeyId,
        string? requestSummary,
        string classifiedType,
        string selectedProviderId,
        string? candidatesJson,
        int? latencyMs,
        bool success)
    {
        _addRoutingLog(new RoutingLog
        {
            TraceId = traceId,
            SubKeyId = subKeyId,
            RequestSummary = requestSummary,
            ClassifiedType = classifiedType,
            SelectedProviderId = selectedProviderId,
            CandidatesJson = candidatesJson,
            LatencyMs = latencyMs,
            Success = success
        });
    }

    private Task<string?> InjectMemoryBankIntoChatJsonAsync(
        string? body,
        string subKeyId,
        string clientZone,
        string modelName,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        return _injectMemoryBankIntoChatJsonAsync(body, subKeyId, clientZone, modelName, settings, cancellationToken);
    }

    private void RecordMemoryBankExchange(
        string subKeyId,
        string clientZone,
        string traceId,
        string modelName,
        string? requestBody,
        string? responseBody,
        AppSettings settings)
    {
        _recordMemoryBankExchange(subKeyId, clientZone, traceId, modelName, requestBody, responseBody, settings);
    }

    private IReadOnlyList<(string ProviderId, long InputTokens, long OutputTokens, decimal Cost)> GetUsageStatsByProviderForCurrentMonth(string subKeyId)
    {
        return _getUsageStatsByProviderForCurrentMonth(subKeyId);
    }

    private long GetDailyTokenUsageForProvider(string subKeyId, string providerId)
    {
        return _getDailyTokenUsageByProvider(subKeyId, providerId);
    }

    private CompressionSettings GetCompressionSettings() => _loadCompressionSettings().ClampToSafeBounds();

    private void RecordCompressionLog(
        string subKeyId,
        string providerId,
        string? requestedModel,
        string? actualModel,
        CompressionResult? compressionResult,
        int originalEstimatedTokens,
        bool usedCompressedRequest,
        int? actualPromptTokens,
        int? actualCompletionTokens,
        long durationMs,
        bool success,
        string status,
        bool isStreaming)
    {
        if (!_hasCompressionLogWriter())
            return;

        int? actualTotalTokens = actualPromptTokens.HasValue || actualCompletionTokens.HasValue
            ? (actualPromptTokens ?? 0) + (actualCompletionTokens ?? 0)
            : null;
        var sentEstimatedTokens = usedCompressedRequest
            ? compressionResult?.CompressedTokens ?? originalEstimatedTokens
            : originalEstimatedTokens;
        int? estimationDrift = actualPromptTokens.HasValue ? sentEstimatedTokens - actualPromptTokens.Value : null;
        int? actualSavedTokens = usedCompressedRequest && actualPromptTokens.HasValue
            ? Math.Max(0, originalEstimatedTokens - actualPromptTokens.Value)
            : null;

        _addCompressionLog(new CompressionLog
        {
            SubKeyId = subKeyId,
            ProviderId = providerId,
            RequestedModel = requestedModel ?? "",
            ActualModel = actualModel ?? "",
            Decision = ResolveCompressionDecision(compressionResult, usedCompressedRequest, success),
            WasCompressed = usedCompressedRequest,
            IsStreaming = isStreaming,
            ReferencesUsed = compressionResult?.WasCompressed == true ? compressionResult.ReferencesUsed : 0,
            OriginalEstimatedTokens = originalEstimatedTokens,
            CompressedEstimatedTokens = compressionResult?.WasCompressed == true ? compressionResult.CompressedTokens : null,
            ActualPromptTokens = actualPromptTokens,
            ActualCompletionTokens = actualCompletionTokens,
            ActualTotalTokens = actualTotalTokens,
            EstimatedSavedTokens = compressionResult?.WasCompressed == true ? compressionResult.SavedTokens : null,
            ActualSavedTokens = actualSavedTokens,
            EstimationDriftTokens = estimationDrift,
            DurationMs = durationMs,
            Success = success,
            Status = status
        });
    }

    private static string? GetSubKeyFromRequest(HttpRequest request)
    {
        if (request.Headers.Authorization.FirstOrDefault() is { } auth && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return auth["Bearer ".Length..].Trim();
        if (request.Headers["X-API-Key"].FirstOrDefault() is { } key)
            return key.Trim();
        return null;
    }

    private (SubKey? SubKey, bool MissingCredentials) ResolveSubKeyFromRequest(HttpContext ctx)
    {
        var internalSubKeyId = ctx.Request.Headers[InternalSubKeyIdHeader].FirstOrDefault()?.Trim();
        var internalToken = ctx.Request.Headers[InternalTokenHeader].FirstOrDefault()?.Trim();
        if (!string.IsNullOrWhiteSpace(internalSubKeyId) || !string.IsNullOrWhiteSpace(internalToken))
        {
            var remoteIp = ctx.Connection.RemoteIpAddress;
            var isLoopback = remoteIp != null && System.Net.IPAddress.IsLoopback(remoteIp);
            var expectedToken = _loadSettings().ManagementApiToken ?? "";
            if (!string.IsNullOrWhiteSpace(internalSubKeyId) &&
                !string.IsNullOrWhiteSpace(internalToken) &&
                isLoopback &&
                string.Equals(internalToken, expectedToken, StringComparison.Ordinal))
            {
                return (_getSubKeyById(internalSubKeyId), false);
            }

            return (null, false);
        }

        var rawKey = GetSubKeyFromRequest(ctx.Request);
        if (string.IsNullOrWhiteSpace(rawKey))
            return (null, true);

        var keyHash = SubKeyRepository.ComputeHash(rawKey);
        return (_getSubKeyByKeyHash(keyHash), false);
    }

    private static readonly HashSet<string> AllowedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.openai.com",
        "api.anthropic.com",
        "api.deepseek.com",
        "api.groq.com",
        "api.cohere.com",
        "api.mistral.ai",
        "generativelanguage.googleapis.com",
        "api.x.ai",
        "api.kimi.com",
        "api.moonshot.cn",
        "moonshot.cn",
        "dashscope.aliyuncs.com",
        "api.minimax.chat",
        "open.bigmodel.cn",
        "ark.cn-beijing.volces.com"
    };

    private static bool IsAllowedUrl(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return false;
        if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || !uri.IsAbsoluteUri)
            return false;
        var host = uri.Host;
        if (string.IsNullOrEmpty(host)) return false;
        if (host.StartsWith("192.168.", StringComparison.OrdinalIgnoreCase) ||
            host.StartsWith("10.", StringComparison.OrdinalIgnoreCase) ||
            host.StartsWith("172.", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host == "127.0.0.1")
            return false;
        return AllowedDomains.Contains(host) || AllowedDomains.Any(d => host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>结合路径和请求体内容识别 API 格式，例如 OpenAI 兼容格式或 Anthropic messages。</summary>
    private static string DetectApiFormat(HttpRequest request)
    {
        var path = request.Path.Value?.TrimStart('/') ?? "";
        return DetectApiFormatFromPathAndBody(path, null);
    }

    /// <summary>根据路径和请求体内容识别 API 格式，供协议适配与请求改写流程复用。</summary>
    private static string DetectApiFormatFromPathAndBody(string path, string? body)
    {
        if (path.Contains("chat/completions", StringComparison.OrdinalIgnoreCase))
            return "openai";
        if (path.Contains("messages", StringComparison.OrdinalIgnoreCase))
            return "anthropic";
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                if (root.TryGetProperty("anthropic_version", out _))
                    return "anthropic";
                if (root.TryGetProperty("input", out _) && root.TryGetProperty("model", out _))
                    return "openai";
                    return "openai";
            }
            catch { /* ignore malformed JSON and fall back to "unknown" */ }
        }
        return "unknown";
    }

    /// <summary>从请求体中读取 stream 标记，兼容布尔值和字符串形式。</summary>
    private static bool ParseStreamFromRequestBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("stream", out var streamEl))
            {
                if (streamEl.ValueKind == JsonValueKind.True) return true;
                if (streamEl.ValueKind == JsonValueKind.String && string.Equals(streamEl.GetString(), "true", StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { /* ignore malformed JSON and treat as non-streaming */ }
        return false;
    }

    private static bool IsStreamingResponse(HttpResponseMessage response)
    {
        var contentType = response.Content?.Headers.ContentType?.MediaType ?? "";
        return contentType.Contains("event-stream", StringComparison.OrdinalIgnoreCase) ||
               contentType.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IResult> HandleChatCompletions(HttpContext ctx)
    {
        var traceId = CreateTraceId();
        ctx.Response.Headers["X-Trace-Id"] = traceId;
        var subKeyResolution = ResolveSubKeyFromRequest(ctx);
        if (subKeyResolution.MissingCredentials)
            return Results.Json(new { error = new { message = "缺少子 Key，请通过 Authorization 或 X-API-Key 传入。" } }, statusCode: 401);
        var subKey = subKeyResolution.SubKey;
        if (subKey == null)
            return Results.Json(new { error = new { message = "无效的子 Key。" } }, statusCode: 401);
        if (!subKey.IsActive)
            return Results.Json(new { error = new { message = "子 Key 已被禁用。" } }, statusCode: 403);

        var now = DateTime.Now;
        var currentMonth = now.ToString("yyyy-MM");
        var currentDay = now.ToString("yyyy-MM-dd");
        var monthChanged = subKey.UsageMonth != currentMonth;
        var dayChanged = subKey.UsageDay != currentDay;
        var needSaveAfterReset = monthChanged || dayChanged;

        if (monthChanged)
        {
            subKey.MonthlyUsage = 0;
            subKey.MonthlyTokenUsage = 0;
            subKey.UsageMonth = currentMonth;
        }

        if (dayChanged)
        {
            subKey.UsageDay = currentDay;
            if (subKey.DailyTokenQuota > 0)
                subKey.DailyTokenUsage = 0;
        }

        if (needSaveAfterReset)
            SaveSubKey(subKey);
        if (subKey.MonthlyQuota > 0 && subKey.MonthlyUsage >= subKey.MonthlyQuota)
            return Results.Json(new { error = new { message = "已超出本月额度。" } }, statusCode: 429);
        if (subKey.DailyTokenQuota > 0 && subKey.DailyTokenUsage >= subKey.DailyTokenQuota)
            return Results.Json(new { error = new { message = "已超出今日 Token 配额。" } }, statusCode: 429);
        if (subKey.MonthlyTokenQuota > 0 && subKey.MonthlyTokenUsage >= subKey.MonthlyTokenQuota)
            return Results.Json(new { error = new { message = "已超出本月 Token 配额。" } }, statusCode: 429);

        string? body = null;
        using (var reader = new StreamReader(ctx.Request.Body)) body = await reader.ReadToEndAsync();
        body = NormalizeRequestBodyForCompatibility(body);

        var settings = _loadSettings();
        var requestContext = _requestContextAnalyzer.Analyze(ctx.Request, body, subKey);
        var memoryBankClientZone = ProxyMemoryBankService.ResolveClientZone(ctx.Request, requestContext);
        var requestedModel = ParseModelFromBody(body);
        var originalTokenCount = TokenizerHelper.EstimateRequestTokens(body);
        var tokenRateLimitLease = TokenRateLimitLease.None;
        
        // 满足阈值时先尝试做提示词压缩，后续路由会优先使用压缩版本，并在失败时回退到原始请求。
        CompressionResult? compressionResult = null;
        string? compressedBody = null;
        int? savedTokens = null;
        var compressionSettings = GetCompressionSettings();
        var shouldLogCompression = ShouldRecordCompressionLog(compressionSettings, originalTokenCount);
        if (_promptCompression != null && originalTokenCount >= compressionSettings.Threshold)
        {
            compressionResult = _promptCompression.Compress(body ?? "");
            if (compressionResult.WasCompressed)
            {
                compressedBody = compressionResult.CompressedBody;
                savedTokens = compressionResult.SavedTokens;
                DiagnosticLog.Write("ProxyService", $"Prompt compression saved {savedTokens} tokens, references={compressionResult.ReferencesUsed}");
            }
        }

        var rateLimitEstimatedTokens = compressionResult?.WasCompressed == true
            ? compressionResult.CompressedTokens
            : originalTokenCount;
        var rateLimitScopeKey = $"subkey:{subKey.Id}";
        if (_tokenRateLimit != null &&
            !_tokenRateLimit.TryAcquire(rateLimitScopeKey, rateLimitEstimatedTokens, out tokenRateLimitLease, out var rateLimitDecision))
        {
            var limitMessage = BuildTokenRateLimitMessage(rateLimitDecision, subKey);
            DiagnosticLog.Write("TokenRateLimit", $"Rejected {rateLimitScopeKey}: reason={rateLimitDecision.Reason}, retryAfter={rateLimitDecision.RetryAfterSeconds}s");
            _tokenMonitor?.LogError(limitMessage, requestedModel ?? "none", 429);
            if (rateLimitDecision.RetryAfterSeconds > 0)
                ctx.Response.Headers["Retry-After"] = rateLimitDecision.RetryAfterSeconds.ToString();
            return Results.Json(new { error = new { message = limitMessage } }, statusCode: 429);
        }

        // 提前识别是否为流式请求，后续用于超时、缓存和响应复制策略。
        var isStreaming = ParseStreamFromRequestBody(body);
        var requestPath = ctx.Request.Path.Value ?? "/v1/chat/completions";
        DiagnosticLog.Write("Proxy", $"开始处理代理请求: isStreaming={isStreaming}, SmartCache={_smartCache != null}");
        var cacheScopeDisplay = ResponseCacheService.BuildScopeDisplay(requestPath, isStreaming);

        var routingPref = GetRoutingPreference(subKey);
        var requestedModelMode = GetRequestedModelMode(requestedModel, settings.RoutingOverridesClientModel, requestContext);
        var enforceRequestedModel = string.Equals(requestedModelMode, "strict", StringComparison.OrdinalIgnoreCase);
        var routingRequestSummary = BuildRoutingRequestSummary(null, traceId, requestedModel, requestedModelMode, routingPref.Strategy, isStreaming, originalTokenCount, compressedBody != null, requestContext);
        var fallbackModels = string.Equals(requestedModelMode, "hint", StringComparison.OrdinalIgnoreCase)
            ? new List<string>()
            : GetFallbackModels(requestedModel, settings.ModelFallbackChain);
        var bodiesToTry = new List<string?> { compressedBody ?? body, body }; // 优先尝试压缩后的请求体，失败时自动回退到原始请求体。
        foreach (var fm in fallbackModels)
        {
            var replaced = ReplaceModelInBody(body, fm);
            if (!string.IsNullOrEmpty(replaced)) bodiesToTry.Add(replaced);
        }
        var bodyAttempts = BuildBodyAttempts(bodiesToTry, requestedModel, compressedBody);

        // Token monitor: record request start
        _tokenMonitor?.LogRequest(body ?? "", "pending", requestedModel, compressionResult?.WasCompressed == true ? compressionResult.CompressedTokens : null);

        // Streaming requests may take longer before the first chunk arrives.
        var timeout = !settings.TimeoutEnabled
            ? TimeSpan.FromMinutes(10)
            : isStreaming
                ? TimeSpan.FromSeconds(Math.Max(settings.TimeoutSeconds, 60))
                : TimeSpan.FromSeconds(settings.TimeoutSeconds);
        Exception? lastEx = null;
        HttpResponseMessage? lastResponse = null;
        Provider? usedProvider = null;
        Provider? lastAttemptedProvider = null;
        ProviderModel? usedModel = null;
        ProviderModel? lastAttemptedModel = null;
        TaskProfile? routedProfile = null;
        IReadOnlyList<RoutingCandidateDiagnostic> routingDiagnostics = Array.Empty<RoutingCandidateDiagnostic>();
        var finalRequestUsedCompressedPrompt = false;
        string? cacheRequestBody = null;
        string cacheProviderId = string.Empty;
        string cacheModelName = string.Empty;
        var unavailableRequestedModels = new List<string>();
        var failureReasonCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var countedGlobalFailureKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sw = Stopwatch.StartNew();
        var retryCount = 0;

        foreach (var bodyAttempt in bodyAttempts)
        {
            var bodyToTry = bodyAttempt.Body;
            var attemptRequestedModel = bodyAttempt.RequestedModel ?? requestedModel;
            var bodyUsesCompressedCandidate = bodyAttempt.UsesCompressedBody;
            // 每轮 body 尝试都重新抓取 provider 与模型快照，避免运行中配置变更导致使用过期路由结果。
            var allProviders = _getAllProviders().ToDictionary(p => p.Id, p => p);
            var allModels = GetRoutableModels(allProviders);
            var modelProviders = allModels
                .Where(m => m.IsEnabled && subKey.AllowedProviders.Contains(m.ProviderId))
                .Where(m => allProviders.TryGetValue(m.ProviderId, out var p) && p.IsEnabled)
                .ToList();
            if (modelProviders.Count == 0) continue;

            List<(Provider Provider, ProviderModel Model)> orderedModels;

            if (settings.SimpleRouting)
            {
                // 简单路由模式按回退顺序和负载均衡规则排序，不走智能路由引擎。
                orderedModels = OrderModelsForFallback(modelProviders, allProviders, settings.LoadBalance);
                routingDiagnostics = BuildOrderedModelDiagnostics(orderedModels, attemptRequestedModel);
            }
            else if (subKey.UseIntelligentRouting && _routingEngine != null)
            {
                try
                {
                    // 若启用了路由接管客户端模型名，这里先将请求改写为 auto，让路由引擎按上下文自主挑选。
                    var bodyForRouting = (settings.RoutingOverridesClientModel && !string.IsNullOrEmpty(bodyToTry) && ReplaceModelInBody(bodyToTry, "auto") is { } withAuto)
                        ? withAuto
                        : (bodyToTry ?? "");
                    var (ordered, profile, diagnostics) = _routingEngine.SelectOrderedModelsDetailedWithProfile(
                        bodyForRouting,
                        routingPref,
                        subKey.AllowedProviders.ToArray(),
                        settings.UsePriorityWithRouting,
                        settings.StableRouting,
                        ctx.Request.ContentType,
                        requestContext.PreferredCapabilities);
                    routedProfile = profile;
                    routingRequestSummary = BuildRoutingRequestSummary(routedProfile, traceId, requestedModel, requestedModelMode, routingPref.Strategy, isStreaming, originalTokenCount, compressedBody != null, requestContext);
                    orderedModels = ordered.ToList();
                    routingDiagnostics = diagnostics;
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Write("Routing", "Intelligent routing failed, falling back to ordered providers", ex);
                    orderedModels = OrderModelsForFallback(modelProviders, allProviders, settings.LoadBalance);
                    routingDiagnostics = BuildOrderedModelDiagnostics(orderedModels, attemptRequestedModel);
                }
            }
            else
            {
                orderedModels = OrderModelsForFallback(modelProviders, allProviders, settings.LoadBalance);
                routingDiagnostics = BuildOrderedModelDiagnostics(orderedModels, attemptRequestedModel);
            }

            // 显式请求 kimi-for-coding/k2p5 时，只保留 Kimi Coding 专用 provider。
            if (!string.IsNullOrEmpty(bodyToTry) && bodyToTry.Contains("kimi-for-coding/k2p5", StringComparison.OrdinalIgnoreCase))
            {
                var kimiOnly = orderedModels.Where(x => x.Provider.ApiBase.Contains("kimi.com/coding", StringComparison.OrdinalIgnoreCase)).ToList();
                if (kimiOnly.Count > 0) orderedModels = kimiOnly;
            }

            RecordGlobalBlockReasons(orderedModels, failureReasonCounts, countedGlobalFailureKeys);
            orderedModels = ApplyRoutingContextGuards(orderedModels, requestContext);
            orderedModels = ApplyRequestedModelConstraint(orderedModels, attemptRequestedModel, enforceRequestedModel);
            routingDiagnostics = AlignRoutingDiagnostics(routingDiagnostics, orderedModels, attemptRequestedModel);

            if (orderedModels.Count == 0)
            {
                if (HasExplicitRequestedModel(attemptRequestedModel, enforceRequestedModel))
                    unavailableRequestedModels.Add(attemptRequestedModel!);
                continue;
            }

            foreach (var (provider, selectedModel) in orderedModels)
            {
                var bodyForForward = bodyToTry;
                if (ParseModelFromBody(bodyToTry) is { } modelStr && !string.IsNullOrEmpty(selectedModel.ModelName)
                    && (string.Equals(modelStr, "auto", StringComparison.OrdinalIgnoreCase) ||
                        settings.RoutingOverridesClientModel ||
                        string.Equals(requestedModelMode, "hint", StringComparison.OrdinalIgnoreCase)))
                    bodyForForward = ReplaceModelInBody(bodyToTry, selectedModel.ModelName);

                var cacheBudgetPreparation = PrepareBodyForModelBudget(bodyForForward, provider, selectedModel);
                if (cacheBudgetPreparation.SkipCandidate)
                {
                    DiagnosticLog.Write("Proxy", $"Skip cache candidate {provider.Id}/{selectedModel.ModelName}: required context exceeds model window. input={cacheBudgetPreparation.InputTokens}, requestedOutput={cacheBudgetPreparation.RequestedOutputTokens}, available={cacheBudgetPreparation.AvailableOutputTokens}, window={selectedModel.ContextWindow}");
                    continue;
                }

                bodyForForward = cacheBudgetPreparation.Body;

                if (_smartCache is { Enabled: true } && !string.IsNullOrEmpty(bodyForForward) && !isStreaming)
                {
                    var cached = _smartCache.Get(bodyForForward, requestPath, subKey.Id, isStreaming, provider.Id, selectedModel.ModelName);
                    if (cached.HasValue)
                    {
                        DiagnosticLog.Write("Proxy", $"Cache hit for {provider.Id}/{selectedModel.ModelName}");
                        usedProvider = provider;
                        usedModel = selectedModel;
                        finalRequestUsedCompressedPrompt = bodyUsesCompressedCandidate;
                        _requestContextAnalyzer.RecordSuccessfulSelection(requestContext, provider, selectedModel);

                        if (settings.EnableRoutingLogs)
                        {
                            AddRoutingLog(
                                traceId,
                                subKey.Id,
                                routingRequestSummary,
                                GetRoutingClassifiedType(routedProfile, settings.SimpleRouting, subKey.UseIntelligentRouting),
                                provider.Id,
                                SerializeRoutingCandidates(routingDiagnostics, provider, selectedModel, selectedModel.ModelName),
                                0,
                                true);
                        }

                        AddUsageLogEntry(
                            subKey.Id,
                            provider.Id,
                            selectedModel.ModelName,
                            0,
                            0,
                            0m,
                            "cache-hit",
                            string.IsNullOrWhiteSpace(selectedModel.ModelName) ? provider.Name : $"{provider.Name} / {selectedModel.ModelName}",
                            cacheScopeDisplay,
                            0);
                        AddRequestLog(
                            traceId,
                            subKey.Id,
                            provider.Id,
                            selectedModel.ModelName,
                            "cache-hit",
                            0,
                            0m,
                            string.IsNullOrWhiteSpace(selectedModel.ModelName) ? provider.Name : $"{provider.Name} / {selectedModel.ModelName}",
                            cacheScopeDisplay,
                            retryCount,
                            false);
                        _tokenRateLimit?.Complete(tokenRateLimitLease, 0);
                        _tokenMonitor?.LogComplete(body ?? "", null, provider.Id, selectedModel.ModelName, 0, true, savedTokens, 0, 0);
                        return Results.Content(cached.Value.Body, cached.Value.ContentType ?? "application/json");
                    }
                }
            }

            if (_cooldown != null)
            {
                var available = orderedModels.Where(x => !_cooldown.IsInCooldown(x.Provider.Id)).ToList();
                if (available.Count > 0) orderedModels = available;
            }

            routingDiagnostics = AlignRoutingDiagnostics(routingDiagnostics, orderedModels, attemptRequestedModel);

            var keyStatsByProvider = GetUsageStatsByProviderForCurrentMonth(subKey.Id);
            var keyStatsLookup = keyStatsByProvider.ToDictionary(x => x.Item1, x => (x.Item2, x.Item3, x.Item4), StringComparer.OrdinalIgnoreCase);

            var candidateAttemptNumber = 0;
            foreach (var (provider, selectedModel) in orderedModels)
            {
                candidateAttemptNumber++;
                lastAttemptedProvider = provider;
                lastAttemptedModel = selectedModel;
                var (limitUsd, limitDailyT, limitMonthlyT) = subKey.GetEffectiveLimitsForProvider(provider.Id);
                if (limitUsd > 0 || limitDailyT > 0 || limitMonthlyT > 0)
                {
                    var (usedIn, usedOut, usedCost) = keyStatsLookup.TryGetValue(provider.Id, out var u) ? u : (0L, 0L, 0m);
                    var usedMonthlyT = usedIn + usedOut;
                    var usedDailyT = GetDailyTokenUsageForProvider(subKey.Id, provider.Id);
                    if (limitUsd > 0 && usedCost >= limitUsd) continue;
                    if (limitDailyT > 0 && usedDailyT >= limitDailyT) continue;
                    if (limitMonthlyT > 0 && usedMonthlyT >= limitMonthlyT) continue;
                }
                if (_circuitBreaker?.IsOpen(provider.Id, selectedModel.ModelName) == true)
                {
                    _requestContextAnalyzer.RecordCandidateFailure(requestContext, provider, selectedModel, "circuit-open");
                    RecordFailureReason(failureReasonCounts, "circuit-open");
                    continue;
                }
                _loadTracker?.Increment(provider.Id);
                _rpmTracker?.Record(provider.Id);
                var attemptSw = Stopwatch.StartNew();
                try
                {
                    var bodyForForward = bodyToTry;
                    if (ParseModelFromBody(bodyToTry) is { } modelStr && !string.IsNullOrEmpty(selectedModel.ModelName)
                        && (string.Equals(modelStr, "auto", StringComparison.OrdinalIgnoreCase) ||
                            settings.RoutingOverridesClientModel ||
                            string.Equals(requestedModelMode, "hint", StringComparison.OrdinalIgnoreCase)))
                        bodyForForward = ReplaceModelInBody(bodyToTry, selectedModel.ModelName);
                    var budgetPreparation = PrepareBodyForModelBudget(bodyForForward, provider, selectedModel);
                    if (budgetPreparation.SkipCandidate)
                    {
                        DiagnosticLog.Write("Proxy", $"Skip provider {provider.Id}/{selectedModel.ModelName}: required context exceeds model window. input={budgetPreparation.InputTokens}, requestedOutput={budgetPreparation.RequestedOutputTokens}, available={budgetPreparation.AvailableOutputTokens}, window={selectedModel.ContextWindow}");
                        _requestContextAnalyzer.RecordCandidateFailure(requestContext, provider, selectedModel, "context-window");
                        RecordFailureReason(failureReasonCounts, "context-window");
                        RecordGlobalCandidateFailure(provider, selectedModel, "context-window");
                        continue;
                    }

                    bodyForForward = budgetPreparation.Body;
                    if (budgetPreparation.OutputClamped)
                    {
                        DiagnosticLog.Write("Proxy", $"Clamp output budget for {provider.Id}/{selectedModel.ModelName}: input={budgetPreparation.InputTokens}, requestedOutput={budgetPreparation.RequestedOutputTokens}, forwardedOutput={budgetPreparation.AvailableOutputTokens}, window={selectedModel.ContextWindow}");
                    }

                    var withMemory = await InjectMemoryBankIntoChatJsonAsync(
                        bodyForForward,
                        subKey.Id,
                        memoryBankClientZone,
                        selectedModel.ModelName,
                        settings,
                        ctx.RequestAborted).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(withMemory))
                        bodyForForward = withMemory;

                    var (response, used) = await ForwardToProvider(provider, ctx.Request, bodyForForward, timeout, isStreaming, settings);
                    attemptSw.Stop();
                    _perfTracker?.RecordResult(provider.Id, selectedModel.ModelName, response?.IsSuccessStatusCode == true, attemptSw.Elapsed.TotalMilliseconds);
                    if (response?.IsSuccessStatusCode == true)
                    {
                        _cooldown?.RecordSuccess(provider.Id);
                        _circuitBreaker?.RecordSuccess(provider.Id, selectedModel.ModelName);
                        usedProvider = used;
                        usedModel = selectedModel;
                        if (used != null)
                        {
                            _requestContextAnalyzer.RecordSuccessfulSelection(requestContext, used, selectedModel);
                        }
                        cacheRequestBody = bodyForForward;
                        cacheProviderId = provider.Id;
                        cacheModelName = selectedModel.ModelName;
                        finalRequestUsedCompressedPrompt = bodyUsesCompressedCandidate;
                        lastResponse = response;
                        break;
                    }
                    if (response != null && IsCooldownStatusCode(response.StatusCode))
                    {
                        _cooldown?.RecordFailure(provider.Id);
                        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                            _alertService?.FireRateLimit(provider.Id, provider.Name);
                    }

                    if (response != null)
                    {
                        var failureReason = response.StatusCode switch
                        {
                            System.Net.HttpStatusCode.TooManyRequests => "rate-limit",
                            System.Net.HttpStatusCode.ServiceUnavailable => "service-unavailable",
                            System.Net.HttpStatusCode.GatewayTimeout or System.Net.HttpStatusCode.RequestTimeout => "timeout",
                            _ => "upstream-error"
                        };
                        _circuitBreaker?.RecordFailure(provider.Id, selectedModel.ModelName, failureReason, (int)response.StatusCode);
                    }

                    var retryDecision = await ShouldContinueToNextCandidateAsync(response, candidateAttemptNumber);
                    if (retryDecision.ShouldContinue)
                    {
                        retryCount++;
                        if (string.Equals(retryDecision.Reason, "context-window", StringComparison.OrdinalIgnoreCase))
                        {
                            LearnObservedContextWindow(provider, selectedModel, retryDecision.ContextWindowLimit);
                        }

                        DiagnosticLog.Write("Proxy", $"Candidate {provider.Id}/{selectedModel.ModelName} failed with {retryDecision.Reason}; trying next candidate.");
                        await DelayRetryIfNeededAsync(retryDecision, ctx.RequestAborted);
                        _requestContextAnalyzer.RecordCandidateFailure(requestContext, provider, selectedModel, retryDecision.Reason);
                        RecordFailureReason(failureReasonCounts, retryDecision.Reason);
                        RecordGlobalCandidateFailure(provider, selectedModel, retryDecision.Reason);
                        if (!ReferenceEquals(lastResponse, response))
                            lastResponse?.Dispose();
                        lastResponse = response;
                        continue;
                    }

                    if (!ReferenceEquals(lastResponse, response))
                        lastResponse?.Dispose();
                    lastResponse = response;
                    if (settings.AutoFailover && response?.StatusCode is System.Net.HttpStatusCode.TooManyRequests or System.Net.HttpStatusCode.ServiceUnavailable)
                    {
                        retryCount++;
                        continue;
                    }
                    break;
                }
                catch (Exception ex)
                {
                    attemptSw.Stop();
                    lastEx = ex;
                    _cooldown?.RecordFailure(provider.Id);
                    _circuitBreaker?.RecordFailure(provider.Id, selectedModel.ModelName, "exception");
                    _perfTracker?.RecordResult(provider.Id, selectedModel.ModelName, false, attemptSw.Elapsed.TotalMilliseconds);
                    var safeMessage = LogSanitizer.Sanitize(ex.Message);
                    DiagnosticLog.Write("Proxy", "上游请求失败：" + safeMessage, null);
                    // SSL、网络波动或上游连接失败都会走这里，后续再由自动故障转移策略决定是否重试。
                    var retryDecision = _retryPolicy.EvaluateException(ex, candidateAttemptNumber, settings.AutoFailover, settings.TimeoutRetry);
                    if (retryDecision.ShouldContinue)
                    {
                        retryCount++;
                        DiagnosticLog.Write("RetryPolicy", $"Retry candidate after exception. provider={provider.Id}, model={selectedModel.ModelName}, reason={retryDecision.Reason}, delayMs={retryDecision.DelayMs}");
                        await DelayRetryIfNeededAsync(retryDecision, ctx.RequestAborted);
                        continue;
                    }
                    break;
                }
                finally
                {
                    _loadTracker?.Decrement(provider.Id);
                }
            }
            if (usedProvider != null && lastResponse?.IsSuccessStatusCode == true)
                break;
        }

        if (usedProvider == null && lastResponse == null && lastEx == null)
        {
            var distinctUnavailableModels = unavailableRequestedModels
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (distinctUnavailableModels.Count > 0)
            {
                var unavailableMessage = distinctUnavailableModels.Count == 1
                    ? $"Requested model '{distinctUnavailableModels[0]}' is not available for this request"
                    : $"Requested model fallback chain is unavailable for this request: {string.Join(", ", distinctUnavailableModels)}";

                if (requestContext?.RequiredCapabilities is { Count: > 0 } requiredCaps)
                {
                    unavailableMessage += $". Current request profile '{requestContext.ProfileId}' requires capabilities: {string.Join(", ", requiredCaps)}";
                }

                if (shouldLogCompression || compressionResult?.WasCompressed == true)
                {
                    RecordCompressionLog(
                        subKey.Id,
                        "none",
                        requestedModel,
                        requestedModel,
                        compressionResult,
                        originalTokenCount,
                        false,
                        null,
                        null,
                        0,
                        false,
                        "requested-model-unavailable",
                        isStreaming);
                }

                _tokenMonitor?.LogError(unavailableMessage, requestedModel ?? "none", 404);
                _tokenRateLimit?.Release(tokenRateLimitLease);
                return Results.Json(new { error = new { message = unavailableMessage } }, statusCode: 404);
            }

            if (shouldLogCompression || compressionResult?.WasCompressed == true)
            {
                RecordCompressionLog(
                    subKey.Id,
                    "none",
                    requestedModel,
                    requestedModel,
                    compressionResult,
                    originalTokenCount,
                    false,
                    null,
                    null,
                    0,
                    false,
                    "no-available-provider",
                    isStreaming);
            }
            var (statusCode, noProviderMessage) = BuildNoProviderAvailableResult(failureReasonCounts, requestContext);
            _tokenMonitor?.LogError(noProviderMessage, "none", statusCode);
            _tokenRateLimit?.Release(tokenRateLimitLease);
            return Results.Json(new { error = new { message = noProviderMessage } }, statusCode: statusCode);
        }

        sw.Stop();
        var model = "";
        var inputTokens = 0;
        var outputTokens = 0;
        var cost = 0m;
        var status = "success";
        var fallbackUsed = retryCount > 0 || !string.IsNullOrWhiteSpace(cacheModelName) && !string.Equals(cacheModelName, requestedModel, StringComparison.OrdinalIgnoreCase);

        if (lastResponse?.IsSuccessStatusCode == true && lastResponse.Content != null)
        {
            var contentType = lastResponse.Content.Headers.ContentType?.ToString() ?? "application/json";
            
            // 非流式成功响应直接解析 usage 与 token 统计，再补齐日志、缓存和计费。
            // 流式成功响应改走边转发边统计的分支，这里只处理一次性返回完整响应体的情况。
            if (isStreaming && IsStreamingResponse(lastResponse))
            {
                var responseToStream = lastResponse;
                var requestAborted = ctx.RequestAborted;
                var subKeyForStream = subKey;
                var usedProviderForStream = usedProvider;
                var usedModelForStream = usedModel;
                var swStream = sw;
                var savedTokensForStream = savedTokens;
                var streamBaseDurationMs = sw.ElapsedMilliseconds;
                var routingRequestSummaryForStream = routingRequestSummary;
                var classifiedTypeForStream = GetRoutingClassifiedType(routedProfile, settings.SimpleRouting, subKey.UseIntelligentRouting);
                var candidatesJsonForStream = SerializeRoutingCandidates(routingDiagnostics, usedProvider, usedModel, usedModel?.ModelName);
                var isSseStream = IsSseContentType(contentType);
                var streamIdleTimeout = settings.TimeoutEnabled
                    ? TimeSpan.FromSeconds(Math.Max(settings.TimeoutSeconds, 45))
                    : TimeSpan.FromMinutes(10);
                var streamHeartbeatInterval = TimeSpan.FromSeconds(Math.Min(15, Math.Max(5, (int)Math.Ceiling(streamIdleTimeout.TotalSeconds / 3d))));
                var streamTrace = ShouldCaptureSseTrace(requestContext, ctx.Request, isStreaming)
                    ? new StreamTraceCollector()
                    : null;
                if (streamTrace != null)
                {
                    WriteSseTraceStart(
                        streamTrace,
                        requestContext,
                        ctx.Request,
                        requestPath,
                        requestedModel,
                        usedProviderForStream,
                        usedModelForStream,
                        contentType,
                        isSseStream);
                }
                return Results.Stream(async (outputStream) =>
                {
                    var streamCopyStopwatch = Stopwatch.StartNew();
                    StreamCaptureResult? capture = null;
                    try
                    {
                        capture = await CopyStreamWithCapture(
                            responseToStream.Content,
                            outputStream,
                            requestAborted,
                            8192,
                            streamIdleTimeout,
                            streamHeartbeatInterval,
                            isSseStream,
                            streamTrace);
                        var totalDurationMs = streamBaseDurationMs + streamCopyStopwatch.ElapsedMilliseconds;
                        if (usedProviderForStream != null)
                        {
                            var sm = ""; var inT = 0; var outT = 0; var totalT = 0; var cst = 0m;
                            if (!string.IsNullOrEmpty(capture.Tail)) TryParseUsageFromStreamTail(capture.Tail, out sm, out inT, out outT, out cst, out totalT);
                            ApplyUsageFallback(
                                body ?? "",
                                capture.CapturedText,
                                usedModelForStream?.ModelName ?? requestedModel,
                                usedModelForStream?.CostPer1MInput ?? usedProviderForStream.CostPer1MInput,
                                usedModelForStream?.CostPer1MOutput ?? usedProviderForStream.CostPer1MOutput,
                                ref sm,
                                ref inT,
                                ref outT,
                                ref cst,
                                totalT);
                            subKeyForStream.MonthlyUsage += cst;
                            var tokens = inT + outT;
                            _tokenRateLimit?.Complete(tokenRateLimitLease, tokens);
                            subKeyForStream.DailyTokenUsage += tokens;
                            subKeyForStream.MonthlyTokenUsage += tokens;
                            SaveSubKey(subKeyForStream);
                            AddUsageLogEntry(
                                subKeyForStream.Id,
                                usedProviderForStream.Id,
                                sm,
                                inT,
                                outT,
                                cst,
                                "success",
                                null,
                                null,
                                totalDurationMs);
                            AddRequestLog(
                                traceId,
                                subKeyForStream.Id,
                                usedProviderForStream.Id,
                                sm,
                                "success",
                                totalDurationMs,
                                cst,
                                null,
                                null,
                                retryCount,
                                fallbackUsed);
                            // Token monitor: record completed streaming request
                            _tokenMonitor?.LogComplete(
                                body ?? "",
                                capture.CapturedText,
                                usedProviderForStream.Id,
                                sm,
                                totalDurationMs,
                                true,
                                savedTokensForStream,
                                inT > 0 ? inT : null,
                                outT > 0 ? outT : null);
                            RecordMemoryBankExchange(
                                subKeyForStream.Id,
                                memoryBankClientZone,
                                traceId,
                                sm,
                                body,
                                capture.CapturedText,
                                settings);
                            if (shouldLogCompression || compressionResult?.WasCompressed == true)
                            {
                                RecordCompressionLog(
                                    subKeyForStream.Id,
                                    usedProviderForStream.Id,
                                    requestedModel,
                                    sm,
                                    compressionResult,
                                    originalTokenCount,
                                    finalRequestUsedCompressedPrompt,
                                    inT > 0 ? inT : null,
                                    outT > 0 ? outT : null,
                                    totalDurationMs,
                                    true,
                                    "success",
                                    true);
                            }
                            if (settings.EnableRoutingLogs)
                            {
                                AddRoutingLog(
                                    traceId,
                                    subKeyForStream.Id,
                                    routingRequestSummaryForStream,
                                    classifiedTypeForStream,
                                    usedProviderForStream.Id,
                                    candidatesJsonForStream,
                                    (int)totalDurationMs,
                                    true);
                            }
                        }
                        if (streamTrace != null)
                        {
                            WriteSseTraceEnd(
                                streamTrace,
                                requestContext,
                                usedProviderForStream,
                                usedModelForStream,
                                "success",
                                totalDurationMs,
                                capture.Tail,
                                null);
                        }
                    }
                    catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
                    {
                        if (streamTrace != null)
                        {
                            var totalDurationMs = streamBaseDurationMs + streamCopyStopwatch.ElapsedMilliseconds;
                            WriteSseTraceEnd(
                                streamTrace,
                                requestContext,
                                usedProviderForStream,
                                usedModelForStream,
                                "client-abort",
                                totalDurationMs,
                                capture?.Tail,
                                "client aborted request");
                        }
                        throw;
                    }
                    catch (Exception ex)
                    {
                        var (message, code) = GetErrorMessageAndStatus(ex);
                        var totalDurationMs = streamBaseDurationMs + streamCopyStopwatch.ElapsedMilliseconds;
                        var failureStatus = code == 504 ? "timeout" : "error";
                        if (usedProviderForStream != null && settings.EnableRoutingLogs)
                        {
                            AddRoutingLog(
                                traceId,
                                subKeyForStream.Id,
                                routingRequestSummaryForStream,
                                classifiedTypeForStream,
                                usedProviderForStream.Id,
                                candidatesJsonForStream,
                                (int)totalDurationMs,
                                false);
                        }
                        AddUsageFailureLog(
                            subKeyForStream.Id,
                            usedProviderForStream?.Id,
                            usedModelForStream?.ModelName ?? requestedModel,
                            failureStatus,
                            totalDurationMs);
                        AddRequestLog(
                            traceId,
                            subKeyForStream.Id,
                            usedProviderForStream?.Id,
                            usedModelForStream?.ModelName ?? requestedModel,
                            failureStatus,
                            totalDurationMs,
                            0m,
                            null,
                            null,
                            retryCount,
                            fallbackUsed);
                        _tokenMonitor?.LogError(message, usedProviderForStream?.Id ?? "unknown", code);
                        if (shouldLogCompression || compressionResult?.WasCompressed == true)
                        {
                            RecordCompressionLog(
                                subKeyForStream.Id,
                                usedProviderForStream?.Id ?? "unknown",
                                requestedModel,
                                usedModelForStream?.ModelName ?? requestedModel,
                                compressionResult,
                                originalTokenCount,
                                finalRequestUsedCompressedPrompt,
                                    null,
                                    null,
                                    totalDurationMs,
                                    false,
                                    code == 504 ? "upstream-timeout" : "stream-error",
                                    true);
                        }
                        if (streamTrace != null)
                        {
                            WriteSseTraceEnd(
                                streamTrace,
                                requestContext,
                                usedProviderForStream,
                                usedModelForStream,
                                code == 504 ? "timeout" : "error",
                                totalDurationMs,
                                capture?.Tail,
                                message);
                        }
                        if (!requestAborted.IsCancellationRequested)
                        {
                            try
                            {
                                await WriteStreamingErrorAsync(outputStream, message, contentType, requestAborted).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (requestAborted.IsCancellationRequested)
                            {
                            }
                            catch
                            {
                            }
                        }
                    }
                    finally
                    {
                        responseToStream.Dispose();
                    }
                }, contentType);
            }
            var respBody = await ReadHttpContentAsTextSafeAsync(lastResponse.Content) ?? string.Empty;
            lastResponse.Dispose();
            TryParseUsage(respBody, out model, out inputTokens, out outputTokens, out cost, out var totalTokens);
            ApplyUsageFallback(
                body ?? "",
                respBody,
                usedModel?.ModelName ?? requestedModel,
                usedModel?.CostPer1MInput ?? usedProvider?.CostPer1MInput ?? 0m,
                usedModel?.CostPer1MOutput ?? usedProvider?.CostPer1MOutput ?? 0m,
                ref model,
                ref inputTokens,
                ref outputTokens,
                ref cost,
                totalTokens);
            _tokenRateLimit?.Complete(tokenRateLimitLease, inputTokens + outputTokens);
            
            // 成功响应统一上报 token monitor，便于和失败请求共享同一套可观测性口径。
            _tokenMonitor?.LogComplete(
                body ?? "",
                respBody,
                usedProvider?.Id ?? "unknown",
                model ?? requestedModel,
                sw.ElapsedMilliseconds,
                true,
                savedTokens,
                inputTokens > 0 ? inputTokens : null,
                outputTokens > 0 ? outputTokens : null);
            RecordMemoryBankExchange(
                subKey.Id,
                memoryBankClientZone,
                traceId,
                model ?? requestedModel ?? "",
                body,
                respBody,
                settings);
            if ((shouldLogCompression || compressionResult?.WasCompressed == true) && usedProvider != null)
            {
                RecordCompressionLog(
                    subKey.Id,
                    usedProvider.Id,
                    requestedModel,
                    model,
                    compressionResult,
                    originalTokenCount,
                    finalRequestUsedCompressedPrompt,
                    inputTokens > 0 ? inputTokens : null,
                    outputTokens > 0 ? outputTokens : null,
                    sw.ElapsedMilliseconds,
                    true,
                    status,
                    isStreaming);
            }
            
            // 仅在命中真实上游成功结果后写入智能缓存，避免把失败或中间态响应缓存下来。
            if (_smartCache is { Enabled: true } && !string.IsNullOrEmpty(cacheRequestBody))
                _smartCache.Set(cacheRequestBody, requestPath, subKey.Id, isStreaming, cacheProviderId, cacheModelName, respBody, contentType ?? "application/json", _smartCache.TtlMinutes);
            if (usedProvider != null)
            {
                subKey.MonthlyUsage += cost;
                var tokens = inputTokens + outputTokens;
                subKey.DailyTokenUsage += tokens;
                subKey.MonthlyTokenUsage += tokens;
                SaveSubKey(subKey);
                AddUsageLogEntry(
                    subKey.Id,
                    usedProvider.Id,
                    model,
                    inputTokens,
                    outputTokens,
                    cost,
                    status ?? "success",
                    null,
                    null,
                    sw.ElapsedMilliseconds);
                AddRequestLog(
                    traceId,
                    subKey.Id,
                    usedProvider.Id,
                    model ?? "",
                    status ?? "success",
                    sw.ElapsedMilliseconds,
                    cost,
                    null,
                    null,
                    retryCount,
                    fallbackUsed);
            }
            if (usedProvider != null && settings.EnableRoutingLogs)
            {
                AddRoutingLog(
                    traceId,
                    subKey.Id,
                    routingRequestSummary,
                    GetRoutingClassifiedType(routedProfile, settings.SimpleRouting, subKey.UseIntelligentRouting),
                    usedProvider.Id,
                    SerializeRoutingCandidates(routingDiagnostics, usedProvider, usedModel, model),
                    (int)sw.ElapsedMilliseconds,
                    true);
            }
            return Results.Content(respBody, contentType);
        }

        status = "error";
        
        // 请求最终失败时也要补一条完成事件，确保监控端能看到失败闭环。
        _tokenMonitor?.LogComplete(body ?? "", null, usedProvider?.Id ?? "unknown", requestedModel, 
            sw.ElapsedMilliseconds, false, savedTokens);
        
        if (settings.EnableRoutingLogs)
        {
            AddRoutingLog(
                traceId,
                subKey.Id,
                routingRequestSummary,
                GetRoutingClassifiedType(routedProfile, settings.SimpleRouting, subKey.UseIntelligentRouting),
                usedProvider?.Id ?? lastAttemptedProvider?.Id ?? "",
                SerializeRoutingCandidates(routingDiagnostics, usedProvider ?? lastAttemptedProvider, usedModel ?? lastAttemptedModel, null),
                (int)sw.ElapsedMilliseconds,
                false);
        }
        if (lastEx != null)
        {
            // 异常失败分支补齐失败日志、压缩统计和 token monitor，确保排障链路完整。
            var (msg, code) = GetErrorMessageAndStatus(lastEx);
            var failureStatus = code == 504 ? "timeout" : "error";
            AddUsageFailureLog(
                subKey.Id,
                usedProvider?.Id ?? lastAttemptedProvider?.Id,
                usedModel?.ModelName ?? lastAttemptedModel?.ModelName ?? requestedModel,
                failureStatus,
                sw.ElapsedMilliseconds);
            AddRequestLog(
                traceId,
                subKey.Id,
                usedProvider?.Id ?? lastAttemptedProvider?.Id,
                usedModel?.ModelName ?? lastAttemptedModel?.ModelName ?? requestedModel,
                failureStatus,
                sw.ElapsedMilliseconds,
                0m,
                null,
                null,
                retryCount,
                fallbackUsed);
            if (shouldLogCompression || compressionResult?.WasCompressed == true)
            {
                RecordCompressionLog(
                    subKey.Id,
                    usedProvider?.Id ?? lastAttemptedProvider?.Id ?? "unknown",
                    requestedModel,
                    requestedModel,
                    compressionResult,
                    originalTokenCount,
                    finalRequestUsedCompressedPrompt,
                    null,
                    null,
                    sw.ElapsedMilliseconds,
                    false,
                    $"exception-{code}",
                    isStreaming);
            }
            _tokenMonitor?.LogError(msg, usedProvider?.Id ?? "unknown", code);
            return Results.Json(new { error = new { message = msg } }, statusCode: code);
        }
        if (lastResponse != null)
        {
            var statusCode = (int)lastResponse.StatusCode;
            var reasonPhrase = lastResponse.ReasonPhrase;
            // HTTP 错误响应同样要补齐失败日志与压缩记录，便于区分协议错误和网络异常。
            var errBody = await ReadHttpContentAsTextSafeAsync(lastResponse.Content);
            var failureStatus = statusCode == 504 ? "timeout" : "error";
            AddUsageFailureLog(
                subKey.Id,
                usedProvider?.Id ?? lastAttemptedProvider?.Id,
                usedModel?.ModelName ?? lastAttemptedModel?.ModelName ?? requestedModel,
                failureStatus,
                sw.ElapsedMilliseconds);
            AddRequestLog(
                traceId,
                subKey.Id,
                usedProvider?.Id ?? lastAttemptedProvider?.Id,
                usedModel?.ModelName ?? lastAttemptedModel?.ModelName ?? requestedModel,
                failureStatus,
                sw.ElapsedMilliseconds,
                0m,
                null,
                null,
                retryCount,
                fallbackUsed);
            if (shouldLogCompression || compressionResult?.WasCompressed == true)
            {
                RecordCompressionLog(
                    subKey.Id,
                    usedProvider?.Id ?? lastAttemptedProvider?.Id ?? "unknown",
                    requestedModel,
                    requestedModel,
                    compressionResult,
                    originalTokenCount,
                    finalRequestUsedCompressedPrompt,
                    null,
                    null,
                    sw.ElapsedMilliseconds,
                    false,
                    $"http-{statusCode}",
                    isStreaming);
            }
            _tokenMonitor?.LogError(errBody ?? reasonPhrase ?? "Upstream error", usedProvider?.Id ?? "unknown", statusCode);
            lastResponse.Dispose();
            if (!string.IsNullOrWhiteSpace(errBody) && (errBody!.TrimStart().StartsWith("{") || errBody.TrimStart().StartsWith("[")))
                return Results.Content(errBody, contentType: "application/json", statusCode: statusCode);
            return Results.Json(new { error = new { message = errBody ?? reasonPhrase ?? "Upstream error" } }, statusCode: statusCode);
        }
        AddUsageFailureLog(subKey.Id, "none", requestedModel, "error", sw.ElapsedMilliseconds);
        AddRequestLog(traceId, subKey.Id, "none", requestedModel, "error", sw.ElapsedMilliseconds, 0m, null, null, retryCount, fallbackUsed);
        _tokenMonitor?.LogError("No available providers", "none", 503);
        _tokenRateLimit?.Release(tokenRateLimitLease);
        return Results.Json(new { error = new { message = "No available providers" } }, statusCode: 503);
    }

    private static string BuildTokenRateLimitMessage(TokenRateLimitDecision decision, SubKey subKey)
    {
        var scopeName = string.IsNullOrWhiteSpace(subKey.Name) ? subKey.KeyPrefix : subKey.Name;
        var retryHint = decision.RetryAfterSeconds > 0 ? $"，请约 {decision.RetryAfterSeconds} 秒后重试" : "";
        return decision.Reason switch
        {
            "requests-per-minute" => $"{scopeName} 已超出每分钟请求上限{retryHint}。",
            "input-tokens-per-minute" => $"{scopeName} 已超出每分钟输入 Token 上限{retryHint}。",
            "total-tokens-per-minute" => $"{scopeName} 已超出每分钟总 Token 上限{retryHint}。",
            _ => $"{scopeName} 已触发 Token 限流{retryHint}。"
        };
    }

    /// <summary>从响应 JSON 中提取模型标识，兼容常见嵌套结构与兼容层返回格式。</summary>
    private static string ParseModelFromResponse(JsonElement root)
    {
        if (root.TryGetProperty("model", out var m)) { var s = m.GetString(); if (!string.IsNullOrWhiteSpace(s)) return s!.Trim(); }
        if (root.TryGetProperty("id", out var id)) { var s = id.GetString(); if (!string.IsNullOrWhiteSpace(s)) return s!.Trim(); }
        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var first = choices[0];
            if (first.TryGetProperty("model", out var cm)) { var s = cm.GetString(); if (!string.IsNullOrWhiteSpace(s)) return s!.Trim(); }
        }
        foreach (var key in new[] { "body", "data", "result", "output", "response" })
        {
            if (!root.TryGetProperty(key, out var nested)) continue;
            var fromNested = ParseModelFromResponse(nested);
            if (!string.IsNullOrEmpty(fromNested)) return fromNested;
        }
        if (root.TryGetProperty("usage", out var usage) && usage.TryGetProperty("model", out var um))
        { var s = um.GetString(); if (!string.IsNullOrWhiteSpace(s)) return s!.Trim(); }
        return "";
    }

    /// <summary>尝试从响应 JSON 或其嵌套对象中读取 usage 字段。</summary>
    private static bool TryGetUsageFromResponse(JsonElement root, out JsonElement usage)
    {
        if (root.TryGetProperty("usage", out usage)) return true;
        foreach (var key in new[] { "data", "result", "body", "output", "response" })
        {
            if (root.TryGetProperty(key, out var nested) && nested.TryGetProperty("usage", out usage))
                return true;
        }
        usage = default;
        return false;
    }

    private static void TryParseUsage(string json, out string model, out int inputTokens, out int outputTokens, out decimal cost, out int totalTokens)
    {
        model = "";
        inputTokens = 0;
        outputTokens = 0;
        cost = 0m;
        totalTokens = 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            model = ParseModelFromResponse(root);
            if (TryGetUsageFromResponse(root, out var usage))
            {
                inputTokens = ReadIntProperty(usage, "prompt_tokens", "input_tokens", "promptTokens", "inputTokens");
                outputTokens = ReadIntProperty(usage, "completion_tokens", "output_tokens", "completionTokens", "outputTokens");
                totalTokens = ReadIntProperty(usage, "total_tokens", "totalTokens");
                if (totalTokens > 0 && inputTokens == 0 && outputTokens == 0)
                    outputTokens = totalTokens;
                cost = ReadDecimalProperty(usage, "total_cost", "cost", "totalCost");
            }
            if (cost == 0)
                cost = ReadDecimalProperty(root, "cost", "total_cost", "totalCost");
        }
        catch { }
    }

    /// <summary>从流式响应尾部解析 usage、模型名和 token 统计，兼容 SSE 末尾的 JSON 片段。</summary>
    private static void TryParseUsageFromStreamTail(string tail, out string model, out int inputTokens, out int outputTokens, out decimal cost, out int totalTokens)
    {
        model = "";
        inputTokens = 0;
        outputTokens = 0;
        cost = 0m;
        totalTokens = 0;
        if (string.IsNullOrWhiteSpace(tail)) return;
        try
        {
            var lines = tail.Split('\n');
            for (var i = lines.Length - 1; i >= 0; i--)
            {
                var line = lines[i].Trim();
                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                var json = line.Length > 5 ? line[5..].Trim() : "";
                if (string.IsNullOrEmpty(json) || json == "[DONE]") continue;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!TryGetUsageFromResponse(root, out var usage)) continue;
                model = ParseModelFromResponse(root);
                inputTokens = ReadIntProperty(usage, "prompt_tokens", "input_tokens", "promptTokens", "inputTokens");
                outputTokens = ReadIntProperty(usage, "completion_tokens", "output_tokens", "completionTokens", "outputTokens");
                totalTokens = ReadIntProperty(usage, "total_tokens", "totalTokens");
                if (totalTokens > 0 && inputTokens == 0 && outputTokens == 0)
                    outputTokens = totalTokens;
                cost = ReadDecimalProperty(usage, "total_cost", "cost", "totalCost");
                if (cost == 0)
                    cost = ReadDecimalProperty(root, "cost", "total_cost", "totalCost");
                return;
            }
        }
        catch { }
    }

    private static void ApplyUsageFallback(
        string? requestBody,
        string? responseBody,
        string? fallbackModel,
        decimal costPer1MInput,
        decimal costPer1MOutput,
        ref string model,
        ref int inputTokens,
        ref int outputTokens,
        ref decimal cost,
        int totalTokens = 0)
    {
        if (string.IsNullOrWhiteSpace(model) && !string.IsNullOrWhiteSpace(fallbackModel))
            model = fallbackModel!.Trim();

        var estimatedInput = TokenizerHelper.EstimateRequestTokens(requestBody);
        if (totalTokens > 0 && inputTokens <= 0 && outputTokens == totalTokens)
        {
            inputTokens = Math.Min(totalTokens, estimatedInput);
            outputTokens = Math.Max(0, totalTokens - inputTokens);
        }

        if (inputTokens <= 0)
            inputTokens = estimatedInput;

        if (outputTokens <= 0)
        {
            var extractedText = ExtractAssistantTextFromResponseJson(responseBody);
            outputTokens = TokenizerHelper.EstimateTokens(string.IsNullOrWhiteSpace(extractedText) ? responseBody : extractedText);
        }

        if (cost <= 0 && (costPer1MInput > 0 || costPer1MOutput > 0) && (inputTokens > 0 || outputTokens > 0))
        {
            cost = decimal.Round(
                ((inputTokens * costPer1MInput) + (outputTokens * costPer1MOutput)) / 1_000_000m,
                6,
                MidpointRounding.AwayFromZero);
        }
    }

    private static int ReadIntProperty(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value))
                continue;

            try
            {
                if (value.ValueKind == JsonValueKind.Number)
                {
                    if (value.TryGetInt32(out var number))
                        return number;
                    if (value.TryGetDouble(out var floating))
                        return (int)Math.Round(floating, MidpointRounding.AwayFromZero);
                }
                else if (value.ValueKind == JsonValueKind.String &&
                         int.TryParse(value.GetString(), out var parsed))
                {
                    return parsed;
                }
            }
            catch
            {
            }
        }

        return 0;
    }

    private static decimal ReadDecimalProperty(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value))
                continue;

            try
            {
                if (value.ValueKind == JsonValueKind.Number)
                {
                    if (value.TryGetDecimal(out var parsed))
                        return parsed;
                    if (value.TryGetDouble(out var floating))
                        return (decimal)floating;
                }
                else if (value.ValueKind == JsonValueKind.String &&
                         decimal.TryParse(value.GetString(), out var textParsed))
                {
                    return textParsed;
                }
            }
            catch
            {
            }
        }

        return 0m;
    }

    private static string? ExtractAssistantTextFromResponseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            return ExtractTextFromResponseElement(doc.RootElement);
        }
        catch
        {
            return json;
        }
    }

    private static string? ExtractTextFromResponseElement(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                return element.GetString();

            case JsonValueKind.Array:
            {
                var parts = new List<string>();
                foreach (var item in element.EnumerateArray())
                {
                    var text = ExtractTextFromResponseElement(item);
                    if (!string.IsNullOrWhiteSpace(text))
                        parts.Add(text);
                }

                return parts.Count > 0 ? string.Join("\n", parts) : null;
            }

            case JsonValueKind.Object:
            {
                if (element.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
                {
                    var text = ExtractTextFromResponseElement(choices);
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }

                foreach (var key in new[] { "message", "delta", "content", "output_text", "text", "output", "response", "data", "result", "body" })
                {
                    if (!element.TryGetProperty(key, out var nested))
                        continue;

                    var text = ExtractTextFromResponseElement(nested);
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }

                return null;
            }

            default:
                return null;
        }
    }

    /// <summary>收集一次流式复制过程中的 trace 片段、工具调用信号与截断后的响应样本。</summary>
    private sealed class StreamCaptureResult
    {
        public string? Tail { get; init; }
        public string CapturedText { get; init; } = string.Empty;
    }

    private sealed class StreamTraceCollector
    {
        private const int HeadLimit = 6;
        private const int TailLimit = 6;
        private readonly List<string> _headEvents = [];
        private readonly Queue<string> _tailEvents = new();

        public string TraceId { get; } = Guid.NewGuid().ToString("N")[..8];
        public int DataEventCount { get; private set; }
        public int KeepAliveCount { get; private set; }
        public int TextCharsObserved { get; private set; }
        public bool SawDone { get; private set; }
        public bool SawToolCalls { get; private set; }
        public bool SawUsage { get; private set; }
        public string? FinishReason { get; private set; }
        public string? LastChunkType { get; private set; }
        public string? LastModel { get; private set; }

        public IReadOnlyList<string> HeadEvents => _headEvents;
        public IReadOnlyCollection<string> TailEvents => _tailEvents;

        public void RecordProxyKeepAlive() => KeepAliveCount++;

        public void RecordSseLine(string rawLine)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
                return;

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return;

            var json = line.Length > 5 ? line[5..].Trim() : string.Empty;
            if (string.IsNullOrWhiteSpace(json))
                return;

            if (string.Equals(json, "[DONE]", StringComparison.Ordinal))
            {
                SawDone = true;
                RecordEvent("done");
                return;
            }

            DataEventCount++;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var parts = new List<string>();

                if (root.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String)
                {
                    var chunkType = typeValue.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(chunkType))
                    {
                        LastChunkType = chunkType;
                        parts.Add($"type={chunkType}");
                    }
                }

                var model = ProxyService.ParseModelFromResponse(root);
                if (!string.IsNullOrWhiteSpace(model))
                    LastModel = model;

                var finishReason = ProxyService.TryExtractFinishReason(root);
                if (!string.IsNullOrWhiteSpace(finishReason))
                {
                    FinishReason = finishReason;
                    parts.Add($"finish={finishReason}");
                }

                if (ProxyService.TryGetUsageFromResponse(root, out var usage))
                {
                    SawUsage = true;
                    var input = ProxyService.ReadIntProperty(usage, "prompt_tokens", "input_tokens", "promptTokens", "inputTokens");
                    var output = ProxyService.ReadIntProperty(usage, "completion_tokens", "output_tokens", "completionTokens", "outputTokens");
                    var total = ProxyService.ReadIntProperty(usage, "total_tokens", "totalTokens");
                    parts.Add($"usage={input}/{output}/{total}");
                }

                if (ProxyService.ContainsToolCallMarker(root))
                {
                    SawToolCalls = true;
                    parts.Add("tool-call");
                }

                var chunkText = ProxyService.ExtractStreamChunkText(root);
                if (!string.IsNullOrWhiteSpace(chunkText))
                {
                    TextCharsObserved += chunkText.Length;
                    parts.Add($"text={ProxyService.TruncateForLog(ProxyService.CompactWhitespaceForLog(chunkText), 72)}");
                }

                if (parts.Count == 0)
                    parts.Add("chunk");

                RecordEvent(string.Join(" | ", parts));
            }
            catch
            {
                RecordEvent($"invalid-json={ProxyService.TruncateForLog(ProxyService.CompactWhitespaceForLog(json), 72)}");
            }
        }

        private void RecordEvent(string value)
        {
            var compact = ProxyService.TruncateForLog(ProxyService.CompactWhitespaceForLog(value), 160);
            if (_headEvents.Count < HeadLimit)
                _headEvents.Add(compact);

            if (_tailEvents.Count == TailLimit)
                _tailEvents.Dequeue();
            _tailEvents.Enqueue(compact);
        }
    }

    private static bool IsSseContentType(string? contentType)
        => !string.IsNullOrWhiteSpace(contentType) &&
           contentType.Contains("event-stream", StringComparison.OrdinalIgnoreCase);

    private static async Task WriteStreamingKeepAliveAsync(Stream outputStream, CancellationToken cancellationToken)
    {
        var payload = Encoding.UTF8.GetBytes(": keep-alive\n\n");
        await outputStream.WriteAsync(payload.AsMemory(0, payload.Length), cancellationToken).ConfigureAwait(false);
        await outputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteStreamingErrorAsync(Stream outputStream, string message, string? contentType, CancellationToken cancellationToken)
    {
        if (IsSseContentType(contentType))
        {
            var errorJson = JsonSerializer.Serialize(new { error = new { message } });
            var payload = Encoding.UTF8.GetBytes($"data: {errorJson}\n\n");
            await outputStream.WriteAsync(payload.AsMemory(0, payload.Length), cancellationToken).ConfigureAwait(false);
            var done = Encoding.UTF8.GetBytes("data: [DONE]\n\n");
            await outputStream.WriteAsync(done.AsMemory(0, done.Length), cancellationToken).ConfigureAwait(false);
            await outputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var body = JsonSerializer.Serialize(new { error = new { message } });
        var buffer = Encoding.UTF8.GetBytes(body);
        await outputStream.WriteAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
        await outputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<StreamCaptureResult> CopyStreamWithCapture(
        HttpContent content,
        Stream outputStream,
        CancellationToken cancellationToken,
        int tailSize,
        TimeSpan idleTimeout,
        TimeSpan heartbeatInterval,
        bool emitKeepAlive,
        StreamTraceCollector? traceCollector = null)
    {
        await using var src = await OpenDecodedHttpContentStreamAsync(content, cancellationToken).ConfigureAwait(false);
        var tail = new byte[tailSize];
        var writeIndex = 0;
        var buf = new byte[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[8192];
        var lineBuffer = new StringBuilder();
        var capturedText = new StringBuilder();
        while (true)
        {
            int read;
            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                readCts.CancelAfter(idleTimeout);
                var readTask = src.ReadAsync(buf.AsMemory(0, buf.Length), readCts.Token).AsTask();
                while (!readTask.IsCompleted)
                {
                    if (!emitKeepAlive || heartbeatInterval <= TimeSpan.Zero)
                        break;

                    var delayTask = Task.Delay(heartbeatInterval, cancellationToken);
                    var completed = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);
                    if (completed == readTask)
                        break;

                    cancellationToken.ThrowIfCancellationRequested();
                    traceCollector?.RecordProxyKeepAlive();
                    await WriteStreamingKeepAliveAsync(outputStream, cancellationToken).ConfigureAwait(false);
                }

                try
                {
                    read = await readTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("Upstream stream timed out while waiting for data.");
                }
            }

            if (read <= 0)
                break;

            await outputStream.WriteAsync(buf.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            await outputStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < read; i++)
            {
                tail[writeIndex % tailSize] = buf[i];
                writeIndex++;
            }

            var charCount = decoder.GetChars(buf, 0, read, chars, 0, flush: false);
            if (charCount > 0)
            {
                lineBuffer.Append(chars, 0, charCount);
                DrainSseLines(lineBuffer, capturedText, traceCollector);
            }
        }
        var flushCount = decoder.GetChars(Array.Empty<byte>(), 0, 0, chars, 0, flush: true);
        if (flushCount > 0)
        {
            lineBuffer.Append(chars, 0, flushCount);
            DrainSseLines(lineBuffer, capturedText, traceCollector);
        }
        if (lineBuffer.Length > 0)
        {
            ProcessSseLine(lineBuffer.ToString(), capturedText, traceCollector);
        }

        var len = Math.Min(writeIndex, tailSize);
        if (len == 0)
        {
            return new StreamCaptureResult { CapturedText = capturedText.ToString() };
        }

        var start = writeIndex <= tailSize ? 0 : (writeIndex % tailSize);
        var last = new byte[len];
        for (var i = 0; i < len; i++)
            last[i] = tail[(start + i) % tailSize];
        return new StreamCaptureResult
        {
            Tail = Encoding.UTF8.GetString(last),
            CapturedText = capturedText.ToString()
        };
    }

    private static async Task<Stream> OpenDecodedHttpContentStreamAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var encodings = content.Headers.ContentEncoding
            .Select(value => value.Trim().ToLowerInvariant())
            .ToArray();

        if (encodings.Contains("br"))
            return new BrotliStream(stream, CompressionMode.Decompress, leaveOpen: false);
        if (encodings.Contains("gzip"))
            return new GZipStream(stream, CompressionMode.Decompress, leaveOpen: false);
        if (encodings.Contains("deflate"))
            return new DeflateStream(stream, CompressionMode.Decompress, leaveOpen: false);

        return stream;
    }

    private static void DrainSseLines(StringBuilder lineBuffer, StringBuilder capturedText, StreamTraceCollector? traceCollector)
    {
        var text = lineBuffer.ToString();
        var lastNewLineIndex = text.LastIndexOf('\n');
        if (lastNewLineIndex < 0)
            return;

        var complete = text[..(lastNewLineIndex + 1)];
        lineBuffer.Clear();
        lineBuffer.Append(text[(lastNewLineIndex + 1)..]);

        var lines = complete.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawLine in lines)
        {
            ProcessSseLine(rawLine, capturedText, traceCollector);
        }
    }

    private static void ProcessSseLine(string rawLine, StringBuilder capturedText, StreamTraceCollector? traceCollector)
    {
        traceCollector?.RecordSseLine(rawLine);
        var line = rawLine.Trim();
        if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return;

        var json = line.Length > 5 ? line[5..].Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json, "[DONE]", StringComparison.Ordinal))
            return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var chunkText = ExtractStreamChunkText(doc.RootElement);
            if (!string.IsNullOrWhiteSpace(chunkText))
                capturedText.Append(chunkText);
        }
        catch
        {
        }
    }

    private static string? ExtractStreamChunkText(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;

        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array)
        {
            foreach (var choice in choices.EnumerateArray())
            {
                var text = ExtractTextFromResponseElement(choice);
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
        }

        if (root.TryGetProperty("type", out var typeValue))
        {
            var type = typeValue.GetString();
            if (string.Equals(type, "response.output_text.delta", StringComparison.OrdinalIgnoreCase) &&
                root.TryGetProperty("delta", out var deltaValue) &&
                deltaValue.ValueKind == JsonValueKind.String)
            {
                return deltaValue.GetString();
            }
        }

        foreach (var key in new[] { "delta", "content", "message", "output", "text" })
        {
            if (!root.TryGetProperty(key, out var nested))
                continue;

            var text = ExtractTextFromResponseElement(nested);
            if (!string.IsNullOrWhiteSpace(text))
                return text;
        }

        return null;
    }

    private const int ContextSafetyReserveTokens = 128;
    private const int MinimumForwardOutputTokens = 64;

    private sealed record RequestBodyAttempt(string? Body, string? RequestedModel, bool UsesCompressedBody);
    private sealed record ModelBudgetPreparation(string? Body, bool SkipCandidate, bool OutputClamped, int InputTokens, int RequestedOutputTokens, int AvailableOutputTokens);
    private sealed record FailureGate(string Reason, DateTime ExpiresAtUtc);

    private static List<RequestBodyAttempt> BuildBodyAttempts(
        IReadOnlyList<string?> rawBodiesToTry,
        string? defaultRequestedModel,
        string? compressedBody)
    {
        var attempts = new List<RequestBodyAttempt>();
        var seenBodies = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in rawBodiesToTry)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !seenBodies.Add(candidate))
                continue;

            attempts.Add(new RequestBodyAttempt(
                candidate,
                ParseModelFromBody(candidate) ?? defaultRequestedModel,
                !string.IsNullOrEmpty(compressedBody) && string.Equals(candidate, compressedBody, StringComparison.Ordinal)));
        }

        return attempts;
    }

    private static ModelBudgetPreparation PrepareBodyForModelBudget(string? body, Provider provider, ProviderModel model)
    {
        var effectiveContextWindow = GetEffectiveContextWindow(provider, model);
        if (string.IsNullOrWhiteSpace(body) || effectiveContextWindow <= 0)
            return new ModelBudgetPreparation(body, false, false, 0, 0, 0);

        var inputTokens = TokenizerHelper.EstimateRequestTokens(body);
        var requestedOutputTokens = TokenizerHelper.EstimateRequestedOutputTokens(body);
        var availableOutputTokens = effectiveContextWindow - inputTokens - ContextSafetyReserveTokens;

        if (availableOutputTokens <= 0)
            return new ModelBudgetPreparation(body, true, false, inputTokens, requestedOutputTokens, availableOutputTokens);

        if (requestedOutputTokens <= availableOutputTokens)
            return new ModelBudgetPreparation(body, false, false, inputTokens, requestedOutputTokens, availableOutputTokens);

        if (availableOutputTokens < MinimumForwardOutputTokens)
            return new ModelBudgetPreparation(body, true, false, inputTokens, requestedOutputTokens, availableOutputTokens);

        var adjustedBody = ReplaceOutputTokenBudget(body, availableOutputTokens) ?? body;
        var outputClamped = !string.Equals(adjustedBody, body, StringComparison.Ordinal);
        return new ModelBudgetPreparation(adjustedBody, false, outputClamped, inputTokens, requestedOutputTokens, availableOutputTokens);
    }

    private static int GetEffectiveContextWindow(Provider provider, ProviderModel model)
    {
        var configured = model.ContextWindow;
        if (ObservedContextWindowLimits.TryGetValue(RequestContextAnalyzer.BuildScopedModelKey(provider.Id, model.ModelName), out var observed) && observed > 0)
        {
            return configured > 0 ? Math.Min(configured, observed) : observed;
        }

        return configured;
    }

    private static void LearnObservedContextWindow(Provider provider, ProviderModel model, int? observedLimit)
    {
        if (observedLimit is not > 0)
            return;

        var key = RequestContextAnalyzer.BuildScopedModelKey(provider.Id, model.ModelName);
        ObservedContextWindowLimits.AddOrUpdate(
            key,
            observedLimit.Value,
            (_, current) => current > 0 ? Math.Min(current, observedLimit.Value) : observedLimit.Value);
    }

    private static void RecordFailureReason(IDictionary<string, int> failureReasonCounts, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return;

        failureReasonCounts[reason] = failureReasonCounts.TryGetValue(reason, out var current) ? current + 1 : 1;
    }

    private static void RecordGlobalBlockReasons(
        IReadOnlyList<(Provider Provider, ProviderModel Model)> candidates,
        IDictionary<string, int> failureReasonCounts,
        ISet<string> countedKeys)
    {
        PruneGlobalFailureMemory();

        foreach (var (provider, model) in candidates)
        {
            var modelKey = RequestContextAnalyzer.BuildScopedModelKey(provider.Id, model.ModelName);
            if (GlobalBlockedModels.TryGetValue(modelKey, out var blockedModel))
            {
                if (countedKeys.Add($"model::{modelKey}"))
                {
                    RecordFailureReason(failureReasonCounts, blockedModel.Reason);
                }

                continue;
            }

            if (GlobalBlockedProviders.TryGetValue(provider.Id, out var blockedProvider))
            {
                if (countedKeys.Add($"provider::{provider.Id}"))
                {
                    RecordFailureReason(failureReasonCounts, blockedProvider.Reason);
                }
            }
        }
    }

    private static void RecordGlobalCandidateFailure(Provider provider, ProviderModel model, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return;

        var now = DateTime.UtcNow;
        var modelKey = RequestContextAnalyzer.BuildScopedModelKey(provider.Id, model.ModelName);
        switch (reason)
        {
            case "upstream-auth":
                GlobalBlockedProviders[provider.Id] = new FailureGate(reason, now.AddMinutes(20));
                GlobalBlockedModels[modelKey] = new FailureGate(reason, now.AddMinutes(20));
                break;
            case "rate-limit":
                GlobalBlockedModels[modelKey] = new FailureGate(reason, now.AddMinutes(5));
                break;
            case "service-unavailable":
            case "transient-upstream":
                GlobalBlockedProviders[provider.Id] = new FailureGate(reason, now.AddMinutes(2));
                GlobalBlockedModels[modelKey] = new FailureGate(reason, now.AddMinutes(2));
                break;
            case "upstream-model-or-endpoint-not-found":
            case "upstream-model-or-compatibility":
                GlobalBlockedModels[modelKey] = new FailureGate(reason, now.AddMinutes(30));
                break;
            case "context-window":
                GlobalBlockedModels[modelKey] = new FailureGate(reason, now.AddMinutes(15));
                break;
        }
    }

    private static void PruneGlobalFailureMemory()
    {
        var now = DateTime.UtcNow;
        RemoveExpiredFailureGates(GlobalBlockedProviders, now);
        RemoveExpiredFailureGates(GlobalBlockedModels, now);
    }

    private static void RemoveExpiredFailureGates(ConcurrentDictionary<string, FailureGate> gates, DateTime now)
    {
        foreach (var pair in gates)
        {
            if (pair.Value.ExpiresAtUtc <= now)
            {
                gates.TryRemove(pair.Key, out _);
            }
        }
    }

    private static (int StatusCode, string Message) BuildNoProviderAvailableResult(
        IReadOnlyDictionary<string, int> failureReasonCounts,
        RequestRoutingContext? requestContext)
    {
        var rateLimitCount = GetFailureCount(failureReasonCounts, "rate-limit");
        var authCount = GetFailureCount(failureReasonCounts, "upstream-auth");
        var contextWindowCount = GetFailureCount(failureReasonCounts, "context-window");
        var invalidModelCount = GetFailureCount(failureReasonCounts, "upstream-model-or-endpoint-not-found") +
                                GetFailureCount(failureReasonCounts, "upstream-model-or-compatibility");
        var transientCount = GetFailureCount(failureReasonCounts, "service-unavailable") +
                             GetFailureCount(failureReasonCounts, "transient-upstream");
        var circuitOpenCount = GetFailureCount(failureReasonCounts, "circuit-open");

        var reasonParts = new List<string>();
        if (rateLimitCount > 0) reasonParts.Add($"rate-limited={rateLimitCount}");
        if (contextWindowCount > 0) reasonParts.Add($"context-window={contextWindowCount}");
        if (invalidModelCount > 0) reasonParts.Add($"invalid-or-unavailable-model={invalidModelCount}");
        if (authCount > 0) reasonParts.Add($"auth={authCount}");
        if (transientCount > 0) reasonParts.Add($"transient={transientCount}");
        if (circuitOpenCount > 0) reasonParts.Add($"circuit-open={circuitOpenCount}");

        if (rateLimitCount > 0 && contextWindowCount == 0 && invalidModelCount == 0 && authCount == 0 && transientCount == 0)
        {
            return (429, "All matching providers are currently rate-limited");
        }

        if (contextWindowCount > 0 && rateLimitCount == 0 && invalidModelCount == 0 && authCount == 0 && transientCount == 0)
        {
            return (400, "No matching provider can fit the current context window");
        }

        var message = reasonParts.Count == 0
            ? "No provider is currently available for this request"
            : $"No provider is currently available for this request ({string.Join(", ", reasonParts)})";

        if (requestContext?.RequiredCapabilities is { Count: > 0 } requiredCapabilities)
        {
            message += $". Required capabilities: {string.Join(", ", requiredCapabilities)}";
        }

        var statusCode = rateLimitCount > 0 && reasonParts.Count == 1 ? 429 : 503;
        return (statusCode, message);
    }

    private static int GetFailureCount(IReadOnlyDictionary<string, int> failureReasonCounts, string reason)
        => failureReasonCounts.TryGetValue(reason, out var count) ? count : 0;

    private static string? ParseModelFromBody(string? body)
    {
        if (string.IsNullOrEmpty(body)) return null;
        try
        {
            var node = JsonNode.Parse(body);
            if (node is JsonObject obj && obj["model"]?.GetValue<string>() is { } m)
                return m;
        }
        catch { }
        return null;
    }

    private static string? ReplaceOutputTokenBudget(string? body, int outputBudget)
    {
        if (string.IsNullOrWhiteSpace(body) || outputBudget <= 0)
            return body;

        try
        {
            var node = JsonNode.Parse(body);
            if (node is not JsonObject obj)
                return body;

            var changed = false;
            var hasExplicitBudget = false;
            foreach (var key in new[] { "max_completion_tokens", "max_output_tokens", "max_tokens", "max_new_tokens" })
            {
                if (!obj.ContainsKey(key))
                    continue;

                obj[key] = outputBudget;
                hasExplicitBudget = true;
                changed = true;
            }

            if (!hasExplicitBudget)
            {
                var budgetKey = obj.ContainsKey("input") && !obj.ContainsKey("messages")
                    ? "max_output_tokens"
                    : "max_tokens";
                obj[budgetKey] = outputBudget;
                changed = true;
            }

            return changed ? obj.ToJsonString() : body;
        }
        catch
        {
            return body;
        }
    }

    private async Task<RetryDecision> ShouldContinueToNextCandidateAsync(HttpResponseMessage? response, int attemptNumber)
    {
        var decision = await _retryPolicy.EvaluateResponseAsync(response, attemptNumber);
        if (decision.ShouldContinue)
            DiagnosticLog.Write("RetryPolicy", $"Retry candidate after response. reason={decision.Reason}, delayMs={decision.DelayMs}, retryAfter={decision.RetryAfterSeconds}");
        return decision;
    }

    private static async Task<string?> ReadHttpContentAsTextSafeAsync(HttpContent? content)
    {
        if (content == null)
            return null;

        var bytes = await content.ReadAsByteArrayAsync();
        if (bytes.Length == 0)
            return string.Empty;

        try
        {
            var encodings = content.Headers.ContentEncoding
                .Select(value => value.Trim().ToLowerInvariant())
                .ToArray();

            if (encodings.Contains("br"))
                bytes = DecompressBytes(bytes, stream => new BrotliStream(stream, CompressionMode.Decompress));
            else if (encodings.Contains("gzip") || LooksLikeGzip(bytes))
                bytes = DecompressBytes(bytes, stream => new GZipStream(stream, CompressionMode.Decompress));
            else if (encodings.Contains("deflate"))
                bytes = DecompressBytes(bytes, stream => new DeflateStream(stream, CompressionMode.Decompress));
        }
        catch
        {
        }

        return DecodeBytesToText(bytes);
    }

    private static bool LooksLikeGzip(byte[] bytes)
        => bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;

    private static byte[] DecompressBytes(byte[] bytes, Func<Stream, Stream> streamFactory)
    {
        using var input = new MemoryStream(bytes);
        using var stream = streamFactory(input);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }

    private static string DecodeBytesToText(byte[] bytes)
    {
        if (bytes.Length == 0)
            return string.Empty;

        var utf8 = Encoding.UTF8.GetString(bytes);
        if (!utf8.Contains('\uFFFD'))
            return utf8;

        return Encoding.GetEncoding(28591).GetString(bytes);
    }

    private static async Task<(bool IsContextWindowError, int? ContextWindowLimit)> TryExtractContextWindowLimitAsync(HttpResponseMessage? response)
    {
        if (response?.Content == null)
            return (false, null);

        if (response.StatusCode is not System.Net.HttpStatusCode.BadRequest
            and not System.Net.HttpStatusCode.RequestEntityTooLarge
            and not System.Net.HttpStatusCode.UnprocessableEntity)
            return (false, null);

        var responseBody = await ReadHttpContentAsTextSafeAsync(response.Content);
        if (string.IsNullOrWhiteSpace(responseBody))
            return (false, null);

        var normalized = CompactWhitespaceForLog(responseBody).ToLowerInvariant();
        var isContextWindowError = normalized.Contains("maximum context length", StringComparison.Ordinal) ||
                                   normalized.Contains("context length", StringComparison.Ordinal) ||
                                   normalized.Contains("prompt is too long", StringComparison.Ordinal) ||
                                   normalized.Contains("too many tokens", StringComparison.Ordinal) ||
                                   normalized.Contains("input validation error", StringComparison.Ordinal) && normalized.Contains("tokens", StringComparison.Ordinal) ||
                                   normalized.Contains("max_new_tokens", StringComparison.Ordinal) && normalized.Contains("must be <=", StringComparison.Ordinal) ||
                                   normalized.Contains("inputs tokens", StringComparison.Ordinal) && normalized.Contains("max_new_tokens", StringComparison.Ordinal);
        if (!isContextWindowError)
            return (false, null);

        return (true, ExtractContextWindowLimit(normalized));
    }

    private static int? ExtractContextWindowLimit(string normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized))
            return null;

        foreach (var pattern in new[]
                 {
                     @"must be <=\s*(\d+)",
                     @"maximum context length(?:\s+is|\s+of)?\s*(\d+)",
                     @"context length(?:\s+is|\s+of)?\s*(\d+)",
                     @"up to\s*(\d+)\s*tokens"
                 })
        {
            var match = Regex.Match(normalized, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success &&
                int.TryParse(match.Groups[1].Value, out var parsed) &&
                parsed > 0)
            {
                return parsed;
            }
        }

        return null;
    }

    private static string ExtractModelSlug(string value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            return string.Empty;

        var slash = trimmed.LastIndexOf('/');
        return slash >= 0 && slash < trimmed.Length - 1
            ? trimmed[(slash + 1)..].Trim()
            : trimmed;
    }

    private static string NormalizeModelIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var chars = value
            .Trim()
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray();
        return chars.Length == 0 ? string.Empty : new string(chars);
    }

    private static string CanonicalizeBailianCompatibleModelId(string value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return string.Empty;

        return NormalizeModelIdentifier(trimmed) switch
        {
            "minimaxm25highspeed" => "MiniMax-M2.5-highspeed",
            "minimaxm25" => "MiniMax-M2.5",
            "minimaxm21" => "MiniMax-M2.1",
            "minimaxm2" => "MiniMax-M2",
            _ => trimmed
        };
    }

    private static string? NormalizeRequestBodyForCompatibility(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return body;

        try
        {
            var node = JsonNode.Parse(body);
            if (node is not JsonObject obj)
                return body;

            var changed = false;
            if (IsThinkingEnabledForCompatibility(obj) && obj["messages"] is JsonArray messages)
            {
                foreach (var messageNode in messages)
                {
                    if (messageNode is not JsonObject message)
                        continue;

                    var role = message["role"]?.GetValue<string>()?.Trim();
                    if (!string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase) ||
                        !HasAssistantToolCallHistory(message) ||
                        HasReasoningContent(message))
                    {
                        continue;
                    }

                    message["reasoning_content"] = ExtractFallbackReasoningContent(message);
                    changed = true;
                }
            }

            return changed ? node.ToJsonString() : body;
        }
        catch
        {
            return body;
        }
    }

    private static bool IsThinkingEnabledForCompatibility(JsonObject root)
        => IsTruthyCompatibilityFlag(root["thinking"]) ||
           IsTruthyCompatibilityFlag(root["enable_thinking"]) ||
           IsTruthyCompatibilityFlag(root["reasoning"]);

    private static bool IsTruthyCompatibilityFlag(JsonNode? node)
    {
        if (node == null)
            return false;

        if (node is JsonObject obj)
        {
            if (obj.TryGetPropertyValue("enabled", out var enabled))
                return IsTruthyCompatibilityFlag(enabled);
            return true;
        }

        if (node is JsonValue value)
        {
            try
            {
                return value.GetValue<bool>();
            }
            catch
            {
                try
                {
                    var text = value.GetValue<string>()?.Trim();
                    return !string.IsNullOrWhiteSpace(text) &&
                           !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(text, "off", StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(text, "0", StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return true;
                }
            }
        }

        return true;
    }

    private static bool HasAssistantToolCallHistory(JsonObject message)
        => message["tool_calls"] is JsonArray toolCalls && toolCalls.Count > 0 ||
           message["function_call"] != null;

    private static bool HasReasoningContent(JsonObject message)
    {
        if (message["reasoning_content"] is JsonValue value)
        {
            try
            {
                return value.GetValue<string>() != null;
            }
            catch
            {
                return true;
            }
        }

        return message["reasoning_content"] != null;
    }

    private static string ExtractFallbackReasoningContent(JsonObject message)
    {
        if (message["reasoning"] is JsonValue reasoningValue)
        {
            try
            {
                return reasoningValue.GetValue<string>() ?? string.Empty;
            }
            catch
            {
            }
        }

        if (message["content"] is JsonArray contentArray)
        {
            var parts = new List<string>();
            foreach (var item in contentArray)
            {
                if (item is not JsonObject contentObj)
                    continue;

                var type = contentObj["type"]?.GetValue<string>()?.Trim();
                if (!string.Equals(type, "reasoning", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(type, "reasoning_content", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var field in new[] { "text", "content", "reasoning_content", "reasoning" })
                {
                    if (contentObj[field] is not JsonValue fieldValue)
                        continue;

                    try
                    {
                        var text = fieldValue.GetValue<string>();
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            parts.Add(text);
                            break;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (parts.Count > 0)
                return string.Join("\n", parts);
        }

        return string.Empty;
    }

    private static List<string> GetFallbackModels(string? requestedModel, string? chain)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(chain) || string.IsNullOrEmpty(requestedModel)) return list;
        var parts = chain!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var idx = -1;
        for (var i = 0; i < parts.Length; i++)
        {
            if (string.Equals(parts[i], requestedModel, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }
        for (var i = idx + 1; i < parts.Length; i++)
            list.Add(parts[i]);
        return list;
    }

    private static string? ReplaceModelInBody(string? body, string newModel)
    {
        if (string.IsNullOrEmpty(body)) return null;
        try
        {
            var node = JsonNode.Parse(body);
            if (node is JsonObject obj)
            {
                obj["model"] = newModel;
                return node.ToJsonString();
            }
        }
        catch { }
        return null;
    }

    private static bool IsBailianCodingEndpoint(string? urlOrBase)
        => !string.IsNullOrWhiteSpace(urlOrBase) &&
           urlOrBase.Contains("coding.dashscope.aliyuncs.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsKimiCodingEndpoint(string? urlOrBase)
        => !string.IsNullOrWhiteSpace(urlOrBase) &&
           urlOrBase.Contains("kimi.com/coding", StringComparison.OrdinalIgnoreCase);

    private static bool IsTemperatureLockedKimiModel(string? modelName)
        => !string.IsNullOrWhiteSpace(modelName) &&
           (modelName.Contains("kimi-for-coding", StringComparison.OrdinalIgnoreCase) ||
            modelName.Contains("k2p5", StringComparison.OrdinalIgnoreCase) ||
            modelName.Contains("kimi-k2.5", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Kimi Coding（如 k2p5）上游要求 sampling temperature 必须为 1，否则会 400：invalid temperature。
    /// </summary>
    private static string ApplyKimiCodingTemperatureConstraint(string body, Provider provider, string? targetUrl)
    {
        var requestedModel = ParseModelFromBody(body);
        if (!IsKimiCodingEndpoint(targetUrl) &&
            !IsKimiCodingEndpoint(provider.ApiBase) &&
            !IsTemperatureLockedKimiModel(requestedModel))
            return body;

        try
        {
            var node = JsonNode.Parse(body);
            if (node is JsonObject obj)
            {
                obj["temperature"] = JsonValue.Create(1);
                return node.ToJsonString();
            }
        }
        catch
        {
            // 保持原 body
        }

        return body;
    }

    private static string? FinalizeOutgoingBodyForProvider(string? body, Provider provider, string? targetUrl = null)
    {
        if (string.IsNullOrWhiteSpace(body))
            return body;

        var isBailianCoding = IsBailianCodingEndpoint(targetUrl) || IsBailianCodingEndpoint(provider.ApiBase);
        var requestedModel = ParseModelFromBody(body);
        if (string.IsNullOrWhiteSpace(requestedModel))
            return ApplyKimiCodingTemperatureConstraint(body, provider, targetUrl);

        var resolvedModel = GetActualModelIdForProvider(requestedModel, provider) ?? requestedModel;
        if (isBailianCoding)
            resolvedModel = CanonicalizeBailianCompatibleModelId(resolvedModel);

        var finalizedBody = body;
        if (!string.Equals(resolvedModel, requestedModel, StringComparison.Ordinal))
            finalizedBody = ReplaceModelInBody(body, resolvedModel) ?? body;

        if (isBailianCoding &&
            ParseModelFromBody(finalizedBody) is { } outboundModel &&
            (!string.Equals(outboundModel, requestedModel, StringComparison.Ordinal) ||
             outboundModel.Contains("minimax", StringComparison.OrdinalIgnoreCase) ||
             outboundModel.Contains("MiniMax", StringComparison.OrdinalIgnoreCase)))
        {
            DiagnosticLog.Write(
                "Proxy",
                $"Bailian outbound model finalized. Provider={provider.Name} Id={provider.Id} Requested={requestedModel} Final={outboundModel} Url={targetUrl ?? provider.ApiBase}");
        }

        return ApplyKimiCodingTemperatureConstraint(finalizedBody, provider, targetUrl);
    }

    private void AddRequestLog(string traceId, string subKeyId, string? providerId, string? model, string status, long durationMs, decimal cost = 0m, string? cacheSource = null, string? cacheScope = null, int retryCount = 0, bool fallbackUsed = false)
    {
        _addRequestLog(new RequestLog
        {
            TraceId = traceId,
            SubKeyId = subKeyId,
            ProviderId = providerId ?? "unknown",
            Model = model ?? string.Empty,
            Status = status,
            RetryCount = retryCount,
            FallbackUsed = fallbackUsed,
            CacheSource = cacheSource ?? string.Empty,
            CacheScope = cacheScope ?? string.Empty,
            DurationMs = durationMs,
            Cost = cost
        });
    }

    /// <summary>移除 Gemini OpenAI 兼容接口不接受的参数，避免上游因不支持字段而返回 400。</summary>
    private static string FilterGeminiIncompatibleParams(string body)
    {
        if (string.IsNullOrEmpty(body)) return body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var filtered = new Dictionary<string, JsonElement>();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name.Equals("frequency_penalty", StringComparison.Ordinal) ||
                    prop.Name.Equals("presence_penalty", StringComparison.Ordinal))
                    continue;
                filtered[prop.Name] = prop.Value.Clone();
            }
            return JsonSerializer.Serialize(filtered);
        }
        catch
        {
            return body;
        }
    }

    /// <summary>根据 provider 类型将客户端模型名映射为真实上游模型 ID。</summary>
    private static string? GetActualModelIdForProvider(string? clientModel, Provider provider)
    {
        if (string.IsNullOrWhiteSpace(clientModel)) return null;
        var raw = clientModel!.Trim();
        var slug = raw.Contains('/') ? raw[(raw.LastIndexOf('/') + 1)..].Trim() : raw;
        var baseUrl = provider.ApiBase ?? "";

        // Kimi Coding 仅接受 k2p5 这类真实模型 ID，这里把兼容写法统一折算。
        if (baseUrl.Contains("kimi.com/coding", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(slug, "k2p5", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "kimi-k2.5", StringComparison.OrdinalIgnoreCase))
            {
                return "k2p5";
            }
            if (raw.Contains("k2p5", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("kimi-k2.5", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("kimi-coding", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("kimi-for-coding", StringComparison.OrdinalIgnoreCase))
                return "k2p5";
        }

        if (baseUrl.Contains("coding.dashscope.aliyuncs.com", StringComparison.OrdinalIgnoreCase))
        {
            raw = CanonicalizeBailianCompatibleModelId(raw);
            slug = ExtractModelSlug(raw);
        }

        if (baseUrl.Contains("moonshot", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(slug, "kimi-k2.5", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(slug, "k2p5", StringComparison.OrdinalIgnoreCase))
            {
                return "kimi-k2.5";
            }
            if (raw.Contains("kimi-k2.5", StringComparison.OrdinalIgnoreCase) ||
                raw.Contains("k2p5", StringComparison.OrdinalIgnoreCase))
            {
                return "kimi-k2.5";
            }
        }

        // 其余 provider 先精确匹配完整模型名，再匹配 slug，最后按归一化别名兜底。
        var models = provider.Models;
        foreach (var m in models)
            if (string.Equals(m.Trim(), raw, StringComparison.OrdinalIgnoreCase)) return m.Trim();
        foreach (var m in models)
            if (string.Equals(m.Trim(), slug, StringComparison.OrdinalIgnoreCase)) return m.Trim();
        var normalizedRaw = NormalizeModelIdentifier(raw);
        var normalizedSlug = NormalizeModelIdentifier(slug);
        foreach (var m in models)
        {
            var mm = m.Trim();
            var normalizedModel = NormalizeModelIdentifier(mm);
            if (!string.IsNullOrEmpty(normalizedModel) &&
                (string.Equals(normalizedModel, normalizedRaw, StringComparison.Ordinal) ||
                 string.Equals(normalizedModel, normalizedSlug, StringComparison.Ordinal)))
            {
                return mm;
            }
        }
        foreach (var m in models)
        {
            var mm = m.Trim();
            if (mm.Contains(slug, StringComparison.OrdinalIgnoreCase) || slug.Contains(mm, StringComparison.OrdinalIgnoreCase))
                return mm;
        }
        foreach (var m in models)
        {
            var mm = m.Trim();
            var normalizedModel = NormalizeModelIdentifier(mm);
            if (!string.IsNullOrEmpty(normalizedModel) &&
                !string.IsNullOrEmpty(normalizedSlug) &&
                (normalizedModel.Contains(normalizedSlug, StringComparison.Ordinal) ||
                 normalizedSlug.Contains(normalizedModel, StringComparison.Ordinal)))
            {
                return mm;
            }
        }
        // 读取保留字段时遇到异常就忽略，让协议转换尽量保持宽容并继续向下兼容。
        return raw;
    }

    /// <summary>将 OpenAI chat completions 请求改写为 Volces Responses API 所需的 input 结构。</summary>
    private static string? ConvertToVolcesResponsesBody(string? body)
    {
        if (string.IsNullOrEmpty(body)) return null;
        try
        {
            var node = JsonNode.Parse(body);
            if (node is not JsonObject obj) return null;
            var model = obj["model"]?.GetValue<string>() ?? "doubao-seed-2-0-mini-260215";
            var messages = obj["messages"]?.AsArray();
            if (messages == null || messages.Count == 0) return null;
            var inputList = new JsonArray();
            var systemParts = new List<string>();
            foreach (var m in messages)
            {
                if (m is not JsonObject msg) continue;
                var role = msg["role"]?.GetValue<string>() ?? "user";
                var content = ConvertMessageContentToResponsesContent(msg["content"], role);
                if (role == "system")
                {
                    var systemText = ExtractPlainTextFromResponsesContent(content);
                    if (!string.IsNullOrWhiteSpace(systemText))
                        systemParts.Add(systemText);
                    continue;
                }

                if (role == "tool")
                {
                    var callId = msg["tool_call_id"]?.GetValue<string>();
                    var output = ExtractPlainTextFromResponsesContent(content);
                    if (!string.IsNullOrWhiteSpace(callId))
                    {
                        inputList.Add(new JsonObject
                        {
                            ["type"] = "function_call_output",
                            ["call_id"] = callId,
                            ["output"] = output ?? string.Empty
                        });
                    }
                    continue;
                }

                if (role == "user" && systemParts.Count > 0)
                {
                    var mergedContent = content ?? new JsonArray();
                    if (mergedContent.Count == 0)
                    {
                        mergedContent.Add(new JsonObject
                        {
                            ["type"] = "input_text",
                            ["text"] = string.Join("\n\n", systemParts)
                        });
                    }
                    else
                    {
                        mergedContent.Insert(0, new JsonObject
                        {
                            ["type"] = "input_text",
                            ["text"] = string.Join("\n\n", systemParts)
                        });
                    }
                    content = mergedContent;
                    systemParts.Clear();
                }

                if (role is "user" or "assistant" && content is { Count: > 0 })
                {
                    inputList.Add(new JsonObject { ["role"] = role, ["content"] = content });
                }

                AppendAssistantToolCallsToResponsesInput(inputList, msg);
            }
            if (systemParts.Count > 0 && inputList.Count == 0)
                inputList.Add(new JsonObject { ["role"] = "user", ["content"] = new JsonArray { new JsonObject { ["type"] = "input_text", ["text"] = string.Join("\n\n", systemParts) } } });
            if (inputList.Count == 0) return null;

            var requestObj = new JsonObject
            {
                ["model"] = model,
                ["input"] = inputList
            };

            if (obj["tools"] is JsonArray tools)
                requestObj["tools"] = ConvertChatToolsToResponsesTools(tools);

            if (obj["tool_choice"] != null)
                requestObj["tool_choice"] = ConvertChatToolChoiceToResponsesToolChoice(obj["tool_choice"]);

            foreach (var field in new[] { "temperature", "top_p", "parallel_tool_calls", "metadata", "reasoning", "thinking" })
            {
                if (obj[field] != null)
                    requestObj[field] = obj[field]!.DeepClone();
            }

            var maxOutputTokens = ReadFirstIntNode(obj, "max_output_tokens", "max_completion_tokens", "max_tokens", "max_new_tokens");
            if (maxOutputTokens > 0)
                requestObj["max_output_tokens"] = maxOutputTokens;

            return requestObj.ToJsonString();
        }
        catch { return null; }
    }

    /// <summary>将 Volces Responses API 的 JSON 响应转换为 OpenAI chat completions 兼容结构。</summary>
    private static string? ConvertVolcesResponseToOpenAI(string? respBody)
    {
        if (string.IsNullOrEmpty(respBody)) return null;
        try
        {
            var node = JsonNode.Parse(respBody);
            if (node is not JsonObject root) return respBody;
            if (root["error"] != null) return respBody;
            var output = root["output"]?.AsArray();
            string? text = null;
            var toolCalls = new JsonArray();
            if (output != null)
                for (var i = output.Count - 1; i >= 0; i--)
                    if (output[i] is JsonObject item)
                    {
                        var itemType = item["type"]?.GetValue<string>();
                        if (string.Equals(itemType, "message", StringComparison.OrdinalIgnoreCase))
                        {
                            var candidate = ExtractPlainTextFromResponsesContent(item["content"]?.AsArray());
                            if (!string.IsNullOrWhiteSpace(candidate))
                                text ??= candidate;
                        }
                        else if (IsResponsesFunctionCallItem(item))
                        {
                            var toolCall = ConvertResponsesFunctionCallToOpenAiToolCall(item, toolCalls.Count);
                            if (toolCall != null)
                                toolCalls.Add(toolCall);
                        }
                    }
            if (text == null && root["output"] is JsonObject outObj)
                text = outObj["text"]?.GetValue<string>() ?? (outObj["output"] as JsonObject)?["text"]?.GetValue<string>();
            int promptTokens = 0, completionTokens = 0, totalTokens = 0;
            if (root["usage"] is JsonObject usageObj)
            {
                try { if (usageObj["input_tokens"] != null) promptTokens = usageObj["input_tokens"]!.GetValue<int>(); } catch { }
                try { if (usageObj["output_tokens"] != null) completionTokens = usageObj["output_tokens"]!.GetValue<int>(); } catch { }
                try { if (usageObj["total_tokens"] != null) totalTokens = usageObj["total_tokens"]!.GetValue<int>(); } catch { }
                if (totalTokens == 0 && (promptTokens > 0 || completionTokens > 0)) totalTokens = promptTokens + completionTokens;
            }
            if (text != null || toolCalls.Count > 0)
            {
                var message = new JsonObject
                {
                    ["role"] = "assistant"
                };
                if (text != null)
                    message["content"] = text;
                if (toolCalls.Count > 0)
                    message["tool_calls"] = toolCalls;

                var openAi = new JsonObject
                {
                    ["id"] = root["id"]?.GetValue<string>() ?? "chatcmpl-volces",
                    ["object"] = "chat.completion",
                    ["model"] = ParseModelFromResponse(ToJsonElement(root)) ?? "doubao",
                    ["choices"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["index"] = 0,
                            ["message"] = message,
                            ["finish_reason"] = toolCalls.Count > 0 ? "tool_calls" : "stop"
                        }
                    },
                    ["usage"] = new JsonObject
                    {
                        ["prompt_tokens"] = promptTokens,
                        ["completion_tokens"] = completionTokens,
                        ["total_tokens"] = totalTokens > 0 ? totalTokens : promptTokens + completionTokens
                    }
                };
                return openAi.ToJsonString();
            }
        }
        catch { }
        return respBody;
    }

    /// <summary>优先按标准 chat/completions 转发，失败后再回退到 Volces Responses API。</summary>
    private async Task<(HttpResponseMessage? response, Provider? used)> ForwardToProviderWithVolcesFallback(
        Provider provider, HttpRequest request, string? body, TimeSpan timeout, bool expectStreaming, string apiKey, string baseUrl, string path, string query)
    {
        var client = _httpClient;
        if (client == null) return (null, null);

        // 先尝试按标准 chat/completions 协议直连，兼容支持 OpenAI 格式的 Volces 接口。
        var standardUrl = baseUrl + path + query;
        var standardBody = NormalizeRequestBodyForCompatibility(body);
        if (standardBody != null && ParseModelFromBody(standardBody) is { } clientModel1 && 
            GetActualModelIdForProvider(clientModel1, provider) is { } actualModel1 && actualModel1 != clientModel1)
            standardBody = ReplaceModelInBody(standardBody, actualModel1) ?? standardBody;

        var (response1, success1) = await TrySendRequest(client, standardUrl, standardBody, apiKey, request, timeout, expectStreaming, false, provider);
        if (success1 && response1 != null)
            return (response1, provider);

        response1?.Dispose();

        if (path.StartsWith("chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            var responsesUrl = baseUrl + "responses" + query;
            var responsesBody = body != null ? (ConvertToVolcesResponsesBody(body) ?? body) : body;
            responsesBody = NormalizeRequestBodyForCompatibility(responsesBody);
            if (responsesBody != null && ParseModelFromBody(responsesBody) is { } clientModel2 && 
                GetActualModelIdForProvider(clientModel2, provider) is { } actualModel2 && actualModel2 != clientModel2)
                responsesBody = ReplaceModelInBody(responsesBody, actualModel2) ?? responsesBody;

            var (response2, success2) = await TrySendRequest(client, responsesUrl, responsesBody, apiKey, request, timeout, false, true, provider);
            if (success2 && response2 != null)
            {
                if (expectStreaming)
                {
                    var streamed = await ConvertOpenAiJsonResponseToSseResponse(response2);
                    response2.Dispose();
                    return (streamed, provider);
                }
                return (response2, provider);
            }
            
            response2?.Dispose();
        }

        // 如果前两条路径都失败，再退回一次标准请求结果，交由上层统一处理错误与故障转移。
        var finalResponse = await TrySendRequest(client, standardUrl, standardBody, apiKey, request, timeout, expectStreaming, false, provider);
        return (finalResponse.response, provider);
    }

    /// <summary>向指定上游发送一次请求，并返回是否可视为成功命中的结果。</summary>
    private async Task<(HttpResponseMessage? response, bool success)> TrySendRequest(
        HttpClient client, string url, string? body, string apiKey, HttpRequest originalRequest, 
        TimeSpan timeout, bool expectStreaming, bool isVolcesResponses, Provider provider)
    {
        body = FinalizeOutgoingBodyForProvider(body, provider, url);

        HttpContent? content = null;
        if (body != null)
        {
            content = new StringContent(body, Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        // Kimi Coding 接口要求使用固定 User-Agent，否则可能返回兼容性错误。
        if (url.Contains("kimi.com/coding", StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.Remove("User-Agent");
            req.Headers.TryAddWithoutValidation("User-Agent", "KimiCLI/1.3");
        }

        // DashScope Coding 与 Kimi Coding 共享同一套客户端约束，这里保持一致的 User-Agent。
        if (url.Contains("coding.dashscope.aliyuncs.com", StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.Remove("User-Agent");
            req.Headers.TryAddWithoutValidation("User-Agent", "KimiCLI/1.3");
        }

        var allowedHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Content-Type", "Accept", "Accept-Encoding", "Accept-Language" };
        foreach (var h in originalRequest.Headers)
        {
            if (string.Equals(h.Key, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Host", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Cookie", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Auth", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Api-", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Custom-", StringComparison.OrdinalIgnoreCase))
                continue;
            if (expectStreaming && string.Equals(h.Key, "Accept-Encoding", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!allowedHeaders.Contains(h.Key)) continue;
            if (req.Headers.TryAddWithoutValidation(h.Key, h.Value.ToArray())) continue;
            req.Content?.Headers.TryAddWithoutValidation(h.Key, h.Value.ToArray());
        }

        using var cts = new CancellationTokenSource();
        cts.CancelAfter(timeout);
        var completion = expectStreaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;

        try
        {
            var response = await client.SendAsync(req, completion, cts.Token);
            
            if (isVolcesResponses && response.IsSuccessStatusCode && response.Content != null && !expectStreaming)
            {
                var statusCode = response.StatusCode;
                var volcesBody = await ReadHttpContentAsTextSafeAsync(response.Content) ?? string.Empty;
                response.Dispose();
                var openAiBody = ConvertVolcesResponseToOpenAI(volcesBody) ?? volcesBody;
                var newResp = new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent(openAiBody, Encoding.UTF8, "application/json")
                };
                return (newResp, true);
            }

            return (response, response.IsSuccessStatusCode);
        }
        catch
        {
            return (null, false);
        }
    }

    private static async Task<HttpResponseMessage> ConvertOpenAiJsonResponseToSseResponse(HttpResponseMessage response)
    {
        var statusCode = response.StatusCode;
        var body = response.Content == null ? string.Empty : await response.Content.ReadAsStringAsync();
        var sseBody = ConvertOpenAiJsonToSse(body);
        var wrapped = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(sseBody, Encoding.UTF8, "text/event-stream")
        };
        return wrapped;
    }

    private static string ConvertOpenAiJsonToSse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "data: [DONE]\n\n";

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var model = ParseModelFromResponse(root);
            var text = ExtractAssistantTextFromResponseJson(body) ?? string.Empty;
            var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var id = "chatcmpl-apicargo";
            var toolCalls = ExtractOpenAiToolCalls(root);
            object? usage = null;
            if (TryGetUsageFromResponse(root, out var usageEl))
            {
                usage = new
                {
                    prompt_tokens = ReadIntProperty(usageEl, "prompt_tokens", "input_tokens", "promptTokens", "inputTokens"),
                    completion_tokens = ReadIntProperty(usageEl, "completion_tokens", "output_tokens", "completionTokens", "outputTokens"),
                    total_tokens = ReadIntProperty(usageEl, "total_tokens", "totalTokens")
                };
            }

            var chunks = new List<string>();
            if (!string.IsNullOrEmpty(text))
            {
                chunks.Add(JsonSerializer.Serialize(new
                {
                    id,
                    @object = "chat.completion.chunk",
                    created,
                    model,
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            delta = new { role = "assistant", content = text },
                            finish_reason = (string?)null
                        }
                    }
                }));
            }

            if (toolCalls.Count > 0)
            {
                chunks.Add(JsonSerializer.Serialize(new
                {
                    id,
                    @object = "chat.completion.chunk",
                    created,
                    model,
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            delta = new
                            {
                                role = string.IsNullOrEmpty(text) ? "assistant" : null,
                                tool_calls = toolCalls.Select((toolCall, index) => new
                                {
                                    index,
                                    id = toolCall.Id,
                                    type = "function",
                                    function = new
                                    {
                                        name = toolCall.Name,
                                        arguments = toolCall.Arguments
                                    }
                                }).ToArray()
                            },
                            finish_reason = (string?)null
                        }
                    }
                }));
            }

            if (chunks.Count == 0)
            {
                chunks.Add(JsonSerializer.Serialize(new
                {
                    id,
                    @object = "chat.completion.chunk",
                    created,
                    model,
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            delta = new { role = "assistant", content = string.Empty },
                            finish_reason = (string?)null
                        }
                    }
                }));
            }

            var finalChunk = JsonSerializer.Serialize(new
            {
                id,
                @object = "chat.completion.chunk",
                created,
                model,
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { },
                        finish_reason = toolCalls.Count > 0 ? "tool_calls" : "stop"
                    }
                },
                usage
            });

            return string.Join("\n\n", chunks.Select(chunk => $"data: {chunk}").Append($"data: {finalChunk}").Append("data: [DONE]")) + "\n\n";
        }
        catch
        {
            var fallbackChunk = JsonSerializer.Serialize(new
            {
                id = "chatcmpl-apicargo",
                @object = "chat.completion.chunk",
                created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                model = "assistant",
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { role = "assistant", content = body ?? string.Empty },
                        finish_reason = (string?)null
                    }
                }
            });
            var finalChunk = JsonSerializer.Serialize(new
            {
                id = "chatcmpl-apicargo",
                @object = "chat.completion.chunk",
                created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                model = "assistant",
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { },
                        finish_reason = "stop"
                    }
                }
            });
            return $"data: {fallbackChunk}\n\ndata: {finalChunk}\n\ndata: [DONE]\n\n";
        }
    }

    private sealed record RepackedToolCall(string Id, string Name, string Arguments);

    private static JsonArray? ConvertMessageContentToResponsesContent(JsonNode? contentNode, string role)
    {
        if (contentNode == null)
            return null;

        var content = new JsonArray();

        if (contentNode is JsonValue scalar)
        {
            try
            {
                var text = scalar.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(text))
                    content.Add(new JsonObject { ["type"] = "input_text", ["text"] = text });
            }
            catch
            {
            }
            return content;
        }

        if (contentNode is not JsonArray array)
            return null;

        foreach (var item in array)
        {
            if (item is JsonValue plainValue)
            {
                try
                {
                    var text = plainValue.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(text))
                        content.Add(new JsonObject { ["type"] = "input_text", ["text"] = text });
                }
                catch
                {
                }
                continue;
            }

            if (item is not JsonObject obj)
                continue;

            var type = obj["type"]?.GetValue<string>()?.Trim();
            if (string.Equals(type, "image_url", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(type, "input_image", StringComparison.OrdinalIgnoreCase))
            {
                var imageUrl = obj["image_url"] switch
                {
                    JsonValue imageValue => imageValue.GetValue<string>(),
                    JsonObject imageObj => imageObj["url"]?.GetValue<string>(),
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(imageUrl))
                {
                    content.Add(new JsonObject
                    {
                        ["type"] = "input_image",
                        ["image_url"] = imageUrl
                    });
                }
                continue;
            }

            var textValue = obj["text"]?.GetValue<string>()
                ?? obj["content"]?.GetValue<string>()
                ?? obj["reasoning_content"]?.GetValue<string>()
                ?? obj["reasoning"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(textValue))
            {
                content.Add(new JsonObject
                {
                    ["type"] = "input_text",
                    ["text"] = textValue
                });
            }
        }

        if (content.Count == 0 && string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase))
            return null;

        return content;
    }

    private static string? ExtractPlainTextFromResponsesContent(JsonArray? content)
    {
        if (content == null || content.Count == 0)
            return null;

        var parts = new List<string>();
        foreach (var item in content)
        {
            if (item is JsonValue value)
            {
                try
                {
                    var text = value.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(text))
                        parts.Add(text);
                }
                catch
                {
                }
                continue;
            }

            if (item is not JsonObject obj)
                continue;

            foreach (var field in new[] { "text", "content", "reasoning_content", "reasoning", "output_text", "delta" })
            {
                if (obj[field] is not JsonValue fieldValue)
                    continue;

                try
                {
                    var text = fieldValue.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        parts.Add(text);
                        break;
                    }
                }
                catch
                {
                }
            }
        }

        return parts.Count == 0 ? null : string.Join(string.Empty, parts);
    }

    private static void AppendAssistantToolCallsToResponsesInput(JsonArray inputList, JsonObject message)
    {
        if (message["tool_calls"] is JsonArray toolCalls)
        {
            foreach (var toolCallNode in toolCalls)
            {
                if (toolCallNode is not JsonObject toolCall)
                    continue;

                var converted = ConvertAssistantToolCallToResponsesFunctionCall(toolCall);
                if (converted != null)
                    inputList.Add(converted);
            }
            return;
        }

        if (message["function_call"] is JsonObject functionCall)
        {
            var converted = ConvertAssistantToolCallToResponsesFunctionCall(new JsonObject
            {
                ["id"] = functionCall["call_id"]?.DeepClone() ?? functionCall["id"]?.DeepClone(),
                ["type"] = "function",
                ["function"] = functionCall.DeepClone()
            });
            if (converted != null)
                inputList.Add(converted);
        }
    }

    private static JsonObject? ConvertAssistantToolCallToResponsesFunctionCall(JsonObject toolCall)
    {
        var id = toolCall["id"]?.GetValue<string>()
            ?? toolCall["call_id"]?.GetValue<string>()
            ?? toolCall["tool_call_id"]?.GetValue<string>();
        var function = toolCall["function"] as JsonObject;
        var name = function?["name"]?.GetValue<string>() ?? toolCall["name"]?.GetValue<string>();
        var arguments = function?["arguments"]?.GetValue<string>()
            ?? toolCall["arguments"]?.GetValue<string>()
            ?? "{}";

        if (string.IsNullOrWhiteSpace(name))
            return null;

        return new JsonObject
        {
            ["type"] = "function_call",
            ["call_id"] = string.IsNullOrWhiteSpace(id) ? $"call_{Guid.NewGuid():N}" : id,
            ["name"] = name,
            ["arguments"] = arguments
        };
    }

    private static JsonArray ConvertChatToolsToResponsesTools(JsonArray chatTools)
    {
        var tools = new JsonArray();
        foreach (var toolNode in chatTools)
        {
            if (toolNode is not JsonObject toolObj)
                continue;

            var type = toolObj["type"]?.GetValue<string>()?.Trim();
            if (!string.Equals(type, "function", StringComparison.OrdinalIgnoreCase))
            {
                tools.Add(toolObj.DeepClone());
                continue;
            }

            if (toolObj["function"] is JsonObject functionObj)
            {
                tools.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["name"] = functionObj["name"]?.DeepClone(),
                    ["description"] = functionObj["description"]?.DeepClone(),
                    ["parameters"] = functionObj["parameters"]?.DeepClone(),
                    ["strict"] = functionObj["strict"]?.DeepClone()
                });
                continue;
            }

            tools.Add(toolObj.DeepClone());
        }

        return tools;
    }

    private static JsonNode? ConvertChatToolChoiceToResponsesToolChoice(JsonNode? toolChoice)
    {
        if (toolChoice is not JsonObject toolChoiceObj)
            return toolChoice?.DeepClone();

        var type = toolChoiceObj["type"]?.GetValue<string>()?.Trim();
        if (!string.Equals(type, "function", StringComparison.OrdinalIgnoreCase))
            return toolChoiceObj.DeepClone();

        if (toolChoiceObj["function"] is not JsonObject functionObj)
            return toolChoiceObj.DeepClone();

        return new JsonObject
        {
            ["type"] = "function",
            ["name"] = functionObj["name"]?.DeepClone()
        };
    }

    private static int ReadFirstIntNode(JsonObject obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj[name] is not JsonNode node)
                continue;

            if (node is JsonValue value)
            {
                try
                {
                    return value.GetValue<int>();
                }
                catch
                {
                    try
                    {
                        if (int.TryParse(value.GetValue<string>(), out var parsed))
                            return parsed;
                    }
                    catch
                    {
                    }
                }
            }
        }

        return 0;
    }

    private static bool IsResponsesFunctionCallItem(JsonObject item)
    {
        var itemType = item["type"]?.GetValue<string>()?.Trim();
        return string.Equals(itemType, "function_call", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(itemType, "tool_call", StringComparison.OrdinalIgnoreCase);
    }

    private static JsonObject? ConvertResponsesFunctionCallToOpenAiToolCall(JsonObject item, int index)
    {
        var id = item["call_id"]?.GetValue<string>()
            ?? item["id"]?.GetValue<string>()
            ?? $"call_{index + 1}";
        var name = item["name"]?.GetValue<string>()
            ?? (item["function"] as JsonObject)?["name"]?.GetValue<string>();
        var arguments = item["arguments"]?.GetValue<string>()
            ?? (item["function"] as JsonObject)?["arguments"]?.GetValue<string>()
            ?? "{}";

        if (string.IsNullOrWhiteSpace(name))
            return null;

        return new JsonObject
        {
            ["id"] = id,
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = name,
                ["arguments"] = arguments
            }
        };
    }

    private static List<RepackedToolCall> ExtractOpenAiToolCalls(JsonElement root)
    {
        var toolCalls = new List<RepackedToolCall>();
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
            return toolCalls;

        foreach (var choice in choices.EnumerateArray())
        {
            if (!choice.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
                continue;

            if (!message.TryGetProperty("tool_calls", out var messageToolCalls) || messageToolCalls.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var toolCall in messageToolCalls.EnumerateArray())
            {
                if (toolCall.ValueKind != JsonValueKind.Object)
                    continue;

                var id = toolCall.TryGetProperty("id", out var idValue) && idValue.ValueKind == JsonValueKind.String
                    ? idValue.GetString()
                    : $"call_{toolCalls.Count + 1}";
                var function = toolCall.TryGetProperty("function", out var functionValue) && functionValue.ValueKind == JsonValueKind.Object
                    ? functionValue
                    : default;
                var name = function.ValueKind == JsonValueKind.Object && function.TryGetProperty("name", out var nameValue) && nameValue.ValueKind == JsonValueKind.String
                    ? nameValue.GetString()
                    : null;
                var arguments = function.ValueKind == JsonValueKind.Object && function.TryGetProperty("arguments", out var argumentsValue) && argumentsValue.ValueKind == JsonValueKind.String
                    ? argumentsValue.GetString()
                    : "{}";
                if (!string.IsNullOrWhiteSpace(name))
                    toolCalls.Add(new RepackedToolCall(id ?? $"call_{toolCalls.Count + 1}", name, arguments ?? "{}"));
            }

            if (toolCalls.Count > 0)
                return toolCalls;
        }

        return toolCalls;
    }

    private static JsonElement ToJsonElement(JsonNode node)
    {
        using var doc = JsonDocument.Parse(node.ToJsonString());
        return doc.RootElement.Clone();
    }

    private async Task<(HttpResponseMessage? response, Provider? used)> ForwardToProviderWithLoadTracking(Provider provider, HttpRequest request, string? body, TimeSpan timeout, bool expectStreaming = false, AppSettings? requestSettings = null)
    {
        _loadTracker?.Increment(provider.Id);
        _rpmTracker?.Record(provider.Id);
        try
        {
            return await ForwardToProvider(provider, request, body, timeout, expectStreaming, requestSettings);
        }
        finally
        {
            _loadTracker?.Decrement(provider.Id);
        }
    }

    private async Task<(HttpResponseMessage? response, Provider? used)> ForwardToProvider(Provider provider, HttpRequest request, string? body, TimeSpan timeout, bool expectStreaming = false, AppSettings? requestSettings = null)
    {
        var settings = requestSettings ?? _loadSettings();
        if (settings.WhitelistEnabled && !IsAllowedUrl(provider.ApiBase))
            throw new InvalidOperationException($"当前 provider 地址未通过白名单校验：{provider.ApiBase}");

        var client = _httpClient;
        if (client == null) return (null, null);
        var apiKey = _resolveProviderApiKey(provider);
        var baseUrl = provider.ApiBase.TrimEnd('/') + "/";
        var path = request.Path.Value?.TrimStart('/') ?? "";
        if (path.StartsWith("v1/", StringComparison.Ordinal)) path = path["v1/".Length..];
        var query = request.QueryString.Value ?? "";

        // 如果上游返回的是 Responses API JSON，这里补做一次 OpenAI 兼容转换后再回写给客户端。
        if (baseUrl.Contains("volces", StringComparison.OrdinalIgnoreCase) && path.StartsWith("chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return await ForwardToProviderWithVolcesFallback(provider, request, body, timeout, expectStreaming, apiKey, baseUrl, path, query);
        }

        var fullUrl = baseUrl + path + query;
        var bodyToSend = NormalizeRequestBodyForCompatibility(body);
        if (bodyToSend != null && ParseModelFromBody(bodyToSend) is { } clientModel && GetActualModelIdForProvider(clientModel, provider) is { } actualModel && actualModel != clientModel)
            bodyToSend = ReplaceModelInBody(bodyToSend, actualModel) ?? bodyToSend;
        bodyToSend = FinalizeOutgoingBodyForProvider(bodyToSend, provider, fullUrl);
        if (baseUrl.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) && bodyToSend != null)
            bodyToSend = FilterGeminiIncompatibleParams(bodyToSend);
        HttpContent? content = null;
        if (bodyToSend != null)
        {
            content = new StringContent(bodyToSend, Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        var req = new HttpRequestMessage(HttpMethod.Post, fullUrl) { Content = content };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

        // Kimi Coding 继续使用固定 User-Agent，保持与前面发送链路一致。
        if (baseUrl.Contains("kimi.com/coding", StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.Remove("User-Agent");
            req.Headers.TryAddWithoutValidation("User-Agent", "KimiCLI/1.3");
        }

        // DashScope Coding 与前面的请求发送逻辑保持一致，继续使用 KimiCLI 风格的客户端约束。
        if (baseUrl.Contains("coding.dashscope.aliyuncs.com", StringComparison.OrdinalIgnoreCase))
        {
            req.Headers.Remove("User-Agent");
            req.Headers.TryAddWithoutValidation("User-Agent", "KimiCLI/1.3");
        }

        var allowedHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Content-Type", "Accept", "Accept-Encoding", "Accept-Language" };
        foreach (var h in request.Headers)
        {
            if (string.Equals(h.Key, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Host", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Cookie", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Auth", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Api-", StringComparison.OrdinalIgnoreCase) ||
                h.Key.StartsWith("X-Custom-", StringComparison.OrdinalIgnoreCase))
                continue;
            if (expectStreaming && string.Equals(h.Key, "Accept-Encoding", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!allowedHeaders.Contains(h.Key)) continue;
            if (req.Headers.TryAddWithoutValidation(h.Key, h.Value.ToArray())) continue;
            req.Content?.Headers.TryAddWithoutValidation(h.Key, h.Value.ToArray());
        }
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(timeout);
        var completion = expectStreaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
        try
        {
            var response = await client.SendAsync(req, completion, cts.Token);
            return (response, provider);
        }
        catch
        {
            throw;
        }
    }

    private async Task<IResult> HandleModels(HttpContext ctx)
    {
        var subKeyResolution = ResolveSubKeyFromRequest(ctx);
        if (subKeyResolution.MissingCredentials) return Results.Json(new { error = new { message = "缺少子 Key，请通过 Authorization 或 X-API-Key 传入。" } }, statusCode: 401);
        if (subKeyResolution.SubKey == null) return Results.Json(new { error = new { message = "无效的子 Key。" } }, statusCode: 401);

        var providers = GetEnabledProvidersForModels();
        var allModels = new List<object>();
        var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var client = _httpClient;
        if (client == null) return Results.Json(new { data = allModels });
        var timeout = TimeSpan.FromSeconds(5);
        foreach (var p in providers)
        {
            var providerAddedAny = false;
            try
            {
                var apiKey = _resolveProviderApiKey(p);
                var baseUrl = p.ApiBase.TrimEnd('/') + "/";
                var path = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "models" : "v1/models";
                var fullUrl = baseUrl + path;
                using var req = new HttpRequestMessage(HttpMethod.Get, fullUrl);
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
                using var cts = new CancellationTokenSource();
                cts.CancelAfter(timeout);
                var resp = await client.SendAsync(req, cts.Token);
                if (resp.IsSuccessStatusCode && resp.Content != null)
                {
                    var json = await ReadHttpContentAsTextSafeAsync(resp.Content) ?? string.Empty;
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var data))
                    {
                        foreach (var item in data.EnumerateArray())
                        {
                            if (item.TryGetProperty("id", out var idEl))
                            {
                                var modelName = idEl.GetString();
                                if (!string.IsNullOrWhiteSpace(modelName) && seenModels.Add(modelName))
                                {
                                    allModels.Add(item.Clone());
                                    providerAddedAny = true;
                                }
                            }
                            else
                            {
                                allModels.Add(item.Clone());
                                providerAddedAny = true;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("Models", $"拉取 provider 模型列表失败: Provider={p.Name} Id={p.Id}", ex);
            }

            if (!providerAddedAny)
            {
                AppendLocalModelsForProvider(allModels, seenModels, p);
            }
        }
        return Results.Json(new { data = allModels });
    }

    private IReadOnlyList<Provider> GetEnabledProvidersForModels()
    {
        var providers = _getAllProviders()
            .Where(p => p.IsEnabled)
            .OrderBy(p => p.Priority)
            .ToList();

        var settings = _loadSettings();
        if (settings.WhitelistEnabled)
            providers = providers.Where(p => IsAllowedUrl(p.ApiBase)).ToList();

        return providers;
    }

    private IReadOnlyList<Provider> GetAllowedProvidersForSubKey(SubKey subKey, bool loadBalanceEnabled)
    {
        return OrderProvidersForFallback(
            _getAllProviders()
                .Where(p => p.IsEnabled && subKey.AllowedProviders.Contains(p.Id)),
            loadBalanceEnabled);
    }

    private void AppendLocalModelsForProvider(List<object> allModels, HashSet<string> seenModels, Provider provider)
    {
        var modelNames = _getProviderModelsByProviderId(provider.Id)
            .Where(m => m.IsEnabled)
            .OrderBy(m => m.Priority)
            .Select(m => m.ModelName)
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .ToList();

        if (modelNames.Count == 0)
        {
            modelNames = provider.Models
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .ToList();
        }

        foreach (var modelName in modelNames)
        {
            if (!seenModels.Add(modelName))
            {
                continue;
            }

            allModels.Add(new
            {
                id = modelName,
                @object = "model",
                owned_by = provider.Name
            });
        }
    }

    private async Task<IResult> HandleProxy(HttpContext ctx)
    {
        var traceId = CreateTraceId();
        ctx.Response.Headers["X-Trace-Id"] = traceId;
        var subKeyResolution = ResolveSubKeyFromRequest(ctx);
        if (subKeyResolution.MissingCredentials) return Results.Json(new { error = new { message = "缺少子 Key，请通过 Authorization 或 X-API-Key 传入。" } }, statusCode: 401);
        var subKey = subKeyResolution.SubKey;
        if (subKey == null) return Results.Json(new { error = new { message = "无效的子 Key。" } }, statusCode: 401);

        var settings = _loadSettings();
        var providers = GetAllowedProvidersForSubKey(subKey, settings.LoadBalance);
        if (providers.Count == 0) return Results.Json(new { error = new { message = "当前没有可用的 provider，请检查子 Key 绑定和 provider 状态。" } }, statusCode: 503);

        string? body = null;
        if (ctx.Request.ContentLength > 0)
            using (var reader = new StreamReader(ctx.Request.Body)) body = await reader.ReadToEndAsync();
        body = NormalizeRequestBodyForCompatibility(body);

        var path = ctx.Request.Path.Value?.TrimStart('/') ?? "";
        var _ = DetectApiFormatFromPathAndBody(path, body);
        var expectStreaming = ParseStreamFromRequestBody(body);
        var timeout = settings.TimeoutEnabled ? TimeSpan.FromSeconds(settings.TimeoutSeconds) : TimeSpan.FromMinutes(10);
        Exception? lastEx = null;
        var swProxy = Stopwatch.StartNew();
        var providerAttemptNumber = 0;
        var retryCount = 0;
        foreach (var provider in providers)
        {
            providerAttemptNumber++;
            try
            {
                var (response, _) = await ForwardToProviderWithLoadTracking(provider, ctx.Request, body, timeout, expectStreaming, settings);
                if (response?.IsSuccessStatusCode == true && response.Content != null)
                {
                    var responseStatusCode = (int)response.StatusCode;
                    var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
                    
                    var respBody = await ReadHttpContentAsTextSafeAsync(response.Content) ?? string.Empty;
                    
                    // Strip compression encoding headers from content-type
                    contentType = contentType.Replace("; charset=utf-8", "").Replace("; charset=UTF-8", "");
                    response.Dispose();
                    TryParseUsage(respBody, out var model, out var inT, out var outT, out var cost, out var totalT);
                    ApplyUsageFallback(
                        body ?? "",
                        respBody,
                        model,
                        provider.CostPer1MInput,
                        provider.CostPer1MOutput,
                        ref model,
                        ref inT,
                        ref outT,
                        ref cost,
                        totalT);
                    subKey.MonthlyUsage += cost;
                    var tokens = inT + outT;
                    subKey.DailyTokenUsage += tokens;
                    subKey.MonthlyTokenUsage += tokens;
                    SaveSubKey(subKey);
                    AddUsageLogEntry(
                        subKey.Id,
                        provider.Id,
                        model,
                        inT,
                        outT,
                        cost,
                        "success",
                        null,
                        null,
                        swProxy.ElapsedMilliseconds);
                    AddRequestLog(
                        traceId,
                        subKey.Id,
                        provider.Id,
                        model,
                        "success",
                        swProxy.ElapsedMilliseconds,
                        cost,
                        null,
                        null,
                        retryCount,
                        retryCount > 0);
                    return Results.Content(respBody, contentType, statusCode: responseStatusCode);
                }
                var retryDecision = await _retryPolicy.EvaluateResponseAsync(response, providerAttemptNumber);
                if (retryDecision.ShouldContinue)
                {
                    retryCount++;
                    DiagnosticLog.Write("RetryPolicy", $"HandleProxy retry next provider. provider={provider.Id}, reason={retryDecision.Reason}, delayMs={retryDecision.DelayMs}");
                    response?.Dispose();
                    await DelayRetryIfNeededAsync(retryDecision, ctx.RequestAborted);
                    continue;
                }
                response?.Dispose();
            }
            catch (Exception ex)
            {
                lastEx = ex;
                var safeMessage = LogSanitizer.Sanitize(ex.Message);
                DiagnosticLog.Write("Proxy", "代理请求失败：" + safeMessage, null);
                var retryDecision = _retryPolicy.EvaluateException(ex, providerAttemptNumber, settings.AutoFailover, settings.TimeoutRetry);
                if (retryDecision.ShouldContinue)
                {
                    retryCount++;
                    DiagnosticLog.Write("RetryPolicy", $"HandleProxy retry after exception. provider={provider.Id}, reason={retryDecision.Reason}, delayMs={retryDecision.DelayMs}");
                    await DelayRetryIfNeededAsync(retryDecision, ctx.RequestAborted);
                    continue;
                }
                break;
            }
        }
        var (errMsg, statusCode) = lastEx != null ? GetErrorMessageAndStatus(lastEx) : ("Proxy request failed", 502);
        var failureStatus = statusCode == 504 ? "timeout" : "error";
        AddUsageFailureLog(subKey.Id, providers.FirstOrDefault()?.Id, ParseModelFromBody(body), failureStatus, swProxy.ElapsedMilliseconds);
        AddRequestLog(traceId, subKey.Id, providers.FirstOrDefault()?.Id, ParseModelFromBody(body), failureStatus, swProxy.ElapsedMilliseconds, 0m, null, null, retryCount, retryCount > 0);
        return Results.Json(new { error = new { message = errMsg } }, statusCode: statusCode);
    }

    private static async Task DelayRetryIfNeededAsync(RetryDecision decision, CancellationToken cancellationToken)
    {
        if (decision.DelayMs <= 0)
            return;

        await Task.Delay(decision.DelayMs, cancellationToken);
    }

    /// <summary>将网络、SSL、超时等异常映射为更稳定的用户提示与 HTTP 状态码。</summary>
    private static (string message, int statusCode) GetErrorMessageAndStatus(Exception ex)
    {
        if (ex is OperationCanceledException or TaskCanceledException)
            return ("Request canceled or upstream timeout", 504);
        var msg = ex.Message;
        if (msg.Contains("canceled", StringComparison.OrdinalIgnoreCase) || msg.Contains("timeout", StringComparison.OrdinalIgnoreCase))
            return ("Upstream request timed out", 504);
        if (msg.Contains("ssl", StringComparison.OrdinalIgnoreCase) || msg.Contains("handshake", StringComparison.OrdinalIgnoreCase) ||
            msg.Contains("connection", StringComparison.OrdinalIgnoreCase) || msg.Contains("network", StringComparison.OrdinalIgnoreCase))
            return ("Network connection failed or SSL handshake error", 504);
        if (ex.InnerException != null)
        {
            var inner = ex.InnerException.Message;
            if (inner.Contains("ssl", StringComparison.OrdinalIgnoreCase) || inner.Contains("handshake", StringComparison.OrdinalIgnoreCase) ||
                inner.Contains("connection", StringComparison.OrdinalIgnoreCase) || inner.Contains("timeout", StringComparison.OrdinalIgnoreCase))
                return ("Network connection failed or SSL handshake error", 504);
        }
        return (msg, 502);
    }
}
