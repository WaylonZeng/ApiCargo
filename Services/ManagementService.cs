using System.Diagnostics;
using System.Net.Http;
using System.Net.Security;
using ApiCargo.DTOs;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.Extensions.Logging;

namespace ApiCargo.Services;

/// <summary>
/// 管理 API 业务逻辑实现
/// </summary>
public class ManagementService : IManagementService
{
    private readonly ProviderRepository _providerRepo;
    private readonly ProviderModelRepository _modelRepo;
    private readonly SubKeyRepository _subKeyRepo;
    private readonly SettingsService _settingsService;
    private readonly UsageLogRepository _usageLogRepo;
    private readonly CompressionSettingsRepository _compressionRepo;
    private readonly ILogger<ManagementService>? _logger;
    private readonly Action<bool, int> _configureSmartCache;
    private readonly Action<bool, int, int, int> _configureTokenRateLimit;

    public ManagementService(
        ProviderRepository providerRepo,
        ProviderModelRepository modelRepo,
        SubKeyRepository subKeyRepo,
        SettingsService settingsService,
        UsageLogRepository usageLogRepo,
        CompressionSettingsRepository compressionRepo,
        ILogger<ManagementService>? logger,
        Action<bool, int> configureSmartCache,
        Action<bool, int, int, int> configureTokenRateLimit)
    {
        _providerRepo = providerRepo;
        _modelRepo = modelRepo;
        _subKeyRepo = subKeyRepo;
        _settingsService = settingsService;
        _usageLogRepo = usageLogRepo;
        _compressionRepo = compressionRepo;
        _logger = logger;
        _configureSmartCache = configureSmartCache;
        _configureTokenRateLimit = configureTokenRateLimit;
    }

    public IReadOnlyList<ProviderDto> ListProviders()
    {
        var list = _providerRepo.GetAll();
        return list.Select(ToDto).ToList();
    }

    public ProviderDto? GetProvider(string id)
    {
        var p = _providerRepo.GetById(id);
        return p == null ? null : ToDto(p);
    }

    public ProviderDto CreateProvider(ProviderDto dto)
    {
        var normalizedModelsRaw = dto.Models != null
            ? _modelRepo.NormalizeModelsRaw(string.Join(",", dto.Models))
            : "";
        var p = new Provider
        {
            Id = string.IsNullOrEmpty(dto.Id) ? Guid.NewGuid().ToString() : dto.Id,
            Name = dto.Name ?? "",
            ApiBase = (dto.ApiBaseUrl ?? "").TrimEnd('/'),
            ApiKeyEncrypted = string.IsNullOrEmpty(dto.ApiKey) ? "" : AesHelper.Encrypt(dto.ApiKey),
            ModelsRaw = normalizedModelsRaw,
            IsEnabled = dto.IsEnabled,
            Priority = 0,
            CreatedAt = DateTime.UtcNow
        };
        _providerRepo.Save(p);
        _modelRepo.EnsureCatalogFromModelsRaw(p, pruneMissing: true);
        _logger?.LogInformation("Management API: created provider {Id} {Name}", p.Id, p.Name);
        return ToDto(p);
    }

    public ProviderDto? UpdateProvider(string id, ProviderDto dto)
    {
        var p = _providerRepo.GetById(id);
        if (p == null) return null;
        p.Name = dto.Name ?? p.Name;
        p.ApiBase = string.IsNullOrEmpty(dto.ApiBaseUrl) ? p.ApiBase : dto.ApiBaseUrl.TrimEnd('/');
        if (dto.ApiKey != null)
            p.ApiKeyEncrypted = string.IsNullOrEmpty(dto.ApiKey) ? p.ApiKeyEncrypted : AesHelper.Encrypt(dto.ApiKey);
        if (dto.Models != null)
            p.ModelsRaw = _modelRepo.NormalizeModelsRaw(string.Join(",", dto.Models));
        p.IsEnabled = dto.IsEnabled;
        _providerRepo.Save(p);
        if (dto.Models != null)
            _modelRepo.EnsureCatalogFromModelsRaw(p, pruneMissing: true);
        _logger?.LogInformation("Management API: updated provider {Id}", id);
        return ToDto(p);
    }

    public bool DeleteProvider(string id)
    {
        var all = _subKeyRepo.GetAll();
        foreach (var sk in all)
        {
            if (sk.AllowedProviders.Contains(id, StringComparer.OrdinalIgnoreCase))
                return false;
        }
        _modelRepo.DeleteByProviderId(id);
        _providerRepo.Delete(id);
        _logger?.LogInformation("Management API: deleted provider {Id}", id);
        return true;
    }

    public ProviderTestResultDto TestProvider(string id)
    {
        var p = _providerRepo.GetById(id);
        if (p == null)
            return new ProviderTestResultDto { Success = false, Message = "Provider not found" };
        var apiKey = _providerRepo.DecryptApiKey(p);
        if (string.IsNullOrEmpty(apiKey))
            return new ProviderTestResultDto { Success = false, Message = "ApiKey decrypt failed or empty" };
        try
        {
            using var handler = new HttpClientHandler();
            var settings = _settingsService.Load();
            handler.ServerCertificateCustomValidationCallback = (_, __, ___, ssl) => settings.SkipSslCertificateValidation || ssl == SslPolicyErrors.None;
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            var apiBase = (p.ApiBase ?? "").TrimEnd('/');
            var preferredModel = ResolveProbeModel(p);
            var probe = ProviderProbeHelper.ProbeAsync(client, apiBase, apiKey, preferredModel).GetAwaiter().GetResult();
            _logger?.LogInformation("Management API: test provider {Id} => {Ok}, {Ms}ms via {Url}, status={Status}",
                id, probe.Success, probe.LatencyMs, probe.PathTried, (int)probe.StatusCode);
            return new ProviderTestResultDto
            {
                Success = probe.Success,
                LatencyMs = probe.LatencyMs,
                Message = probe.Success ? null : $"HTTP {(int)probe.StatusCode}"
            };
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Management API: test provider {Id} failed", id);
            return new ProviderTestResultDto { Success = false, Message = ex.Message };
        }
    }

    private string ResolveProbeModel(Provider provider)
    {
        var preferred = _firstNonEmpty(
            _firstEnabledModel(provider.Id),
            provider.ModelsRaw?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(),
            "qwen3.5-plus");
        return preferred;

        static string _firstNonEmpty(params string?[] values)
            => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "qwen3.5-plus";

        string? _firstEnabledModel(string providerId)
            => _modelRepo.GetByProviderId(providerId).FirstOrDefault(m => m.IsEnabled)?.ModelName;
    }

    public (IReadOnlyList<SubKeyDto> List, int Total) ListSubKeys(int skip = 0, int take = 50)
    {
        var all = _subKeyRepo.GetAll();
        var total = all.Count;
        var list = all.Skip(skip).Take(Math.Max(1, take)).Select(ToDto).ToList();
        return (list, total);
    }

    public SubKeyDto? GetSubKey(string id)
    {
        var sk = _subKeyRepo.GetById(id);
        return sk == null ? null : ToDto(sk);
    }

    public SubKeyDto CreateSubKey(SubKeyDto dto)
    {
        var allowed = dto.ProviderIds ?? new List<string>();
        var dailyQuota = dto.DailyLimit ?? 0;
        var monthlyQuota = dto.MonthlyLimit ?? 0;
        var rawKey = _subKeyRepo.GenerateNewKey(dto.Name ?? "API", 0, dailyQuota, monthlyQuota, allowed, out var entity);
        var result = ToDto(entity);
        result.Key = rawKey;
        _logger?.LogInformation("Management API: created subkey {Id} {Name}", entity.Id, entity.Name);
        return result;
    }

    public SubKeyDto? UpdateSubKey(string id, SubKeyDto dto)
    {
        var sk = _subKeyRepo.GetById(id);
        if (sk == null) return null;
        if (!string.IsNullOrEmpty(dto.Name)) sk.Name = dto.Name;
        if (dto.ProviderIds != null) sk.AllowedProvidersRaw = string.Join(",", dto.ProviderIds);
        if (dto.DailyLimit.HasValue) sk.DailyTokenQuota = dto.DailyLimit.Value;
        if (dto.MonthlyLimit.HasValue) sk.MonthlyTokenQuota = dto.MonthlyLimit.Value;
        sk.IsActive = dto.IsEnabled;
        _subKeyRepo.Save(sk);
        _logger?.LogInformation("Management API: updated subkey {Id}", id);
        return ToDto(sk);
    }

    public bool DeleteSubKey(string id)
    {
        var sk = _subKeyRepo.GetById(id);
        if (sk == null) return false;
        _subKeyRepo.Delete(id);
        _logger?.LogInformation("Management API: deleted subkey {Id}", id);
        return true;
    }

    public string? RegenerateSubKey(string id)
    {
        var sk = _subKeyRepo.GetById(id);
        if (sk == null) return null;
        const string prefix = "sk-ar-";
        var rawKey = prefix + Guid.NewGuid().ToString("N") + "-" + Guid.NewGuid().ToString("N").AsSpan(0, 8).ToString();
        var hash = SubKeyRepository.ComputeHash(rawKey);
        sk.KeyHash = hash;
        sk.KeyPrefix = prefix + rawKey.Substring(prefix.Length, Math.Min(8, rawKey.Length - prefix.Length)) + "…";
        _subKeyRepo.Save(sk);
        _logger?.LogInformation("Management API: regenerated subkey {Id}", id);
        return rawKey;
    }

    public GlobalSettingsDto GetGlobalSettings()
    {
        var app = _settingsService.Load();
        var comp = _compressionRepo.Get();
        return new GlobalSettingsDto
        {
            PromptCompressionThreshold = comp.Threshold,
            ResponseCacheEnabled = app.CacheEnabled,
            ResponseCacheTTL = app.CacheTtlMinutes * 60,
            DefaultRoutingStrategy = app.DefaultRoutingStrategy ?? "Balanced",
            ModelFallbackChain = app.ModelFallbackChain ?? "",
            RoutingOverridesClientModel = app.RoutingOverridesClientModel,
            RoutingWeightTaskFit = app.RoutingWeightTaskFit,
            RoutingWeightQuality = app.RoutingWeightQuality,
            RoutingWeightReliability = app.RoutingWeightReliability,
            RoutingWeightDelivery = app.RoutingWeightDelivery,
            RoutingWeightCost = app.RoutingWeightCost,
            RoutingWeightContext = app.RoutingWeightContext,
            RoutingWeightLoad = app.RoutingWeightLoad,
            RoutingWeightRpm = app.RoutingWeightRpm,
            TokenRateLimitEnabled = app.TokenRateLimitEnabled,
            TokenRateLimitRequestsPerMinute = app.TokenRateLimitRequestsPerMinute,
            TokenRateLimitInputTokensPerMinute = app.TokenRateLimitInputTokensPerMinute,
            TokenRateLimitTotalTokensPerMinute = app.TokenRateLimitTotalTokensPerMinute
        };
    }

    public bool UpdateGlobalSettings(GlobalSettingsDto dto)
    {
        var app = _settingsService.Load();
        var comp = _compressionRepo.Get();
        app.CacheEnabled = dto.ResponseCacheEnabled;
        app.CacheTtlMinutes = Math.Clamp(dto.ResponseCacheTTL / 60, 1, 1440);
        app.DefaultRoutingStrategy = dto.DefaultRoutingStrategy ?? "Balanced";
        app.ModelFallbackChain = dto.ModelFallbackChain ?? "";
        app.RoutingOverridesClientModel = dto.RoutingOverridesClientModel;
        app.RoutingWeightTaskFit = Math.Clamp(dto.RoutingWeightTaskFit, 0, 3);
        app.RoutingWeightQuality = Math.Clamp(dto.RoutingWeightQuality, 0, 3);
        app.RoutingWeightReliability = Math.Clamp(dto.RoutingWeightReliability, 0, 3);
        app.RoutingWeightDelivery = Math.Clamp(dto.RoutingWeightDelivery, 0, 3);
        app.RoutingWeightCost = Math.Clamp(dto.RoutingWeightCost, 0, 3);
        app.RoutingWeightContext = Math.Clamp(dto.RoutingWeightContext, 0, 3);
        app.RoutingWeightLoad = Math.Clamp(dto.RoutingWeightLoad, 0, 3);
        app.RoutingWeightRpm = Math.Clamp(dto.RoutingWeightRpm, 0, 3);
        app.TokenRateLimitEnabled = dto.TokenRateLimitEnabled;
        app.TokenRateLimitRequestsPerMinute = Math.Max(0, dto.TokenRateLimitRequestsPerMinute);
        app.TokenRateLimitInputTokensPerMinute = Math.Max(0, dto.TokenRateLimitInputTokensPerMinute);
        app.TokenRateLimitTotalTokensPerMinute = Math.Max(0, dto.TokenRateLimitTotalTokensPerMinute);
        _settingsService.Save(app);
        _configureSmartCache(app.CacheEnabled, app.CacheTtlMinutes);
        _configureTokenRateLimit(
            app.TokenRateLimitEnabled,
            app.TokenRateLimitRequestsPerMinute,
            app.TokenRateLimitInputTokensPerMinute,
            app.TokenRateLimitTotalTokensPerMinute);
        comp.Threshold = Math.Clamp(dto.PromptCompressionThreshold, CompressionSettings.MinThreshold, CompressionSettings.MaxThreshold);
        _compressionRepo.Save(comp);
        _logger?.LogInformation("Management API: updated global settings");
        return true;
    }

    public StatsOverviewDto GetStatsOverview(DateTime? from = null, DateTime? to = null)
    {
        var end = to ?? DateTime.UtcNow;
        var start = from ?? end.AddDays(-30);
        var (cost, req, inT, outT) = _usageLogRepo.GetStatsForRange(start, end);
        return new StatsOverviewDto
        {
            TotalCost = cost,
            RequestCount = req,
            InputTokens = inT,
            OutputTokens = outT,
            From = start,
            To = end
        };
    }

    public IReadOnlyList<DailyStatsItemDto> GetDailyStats(DateTime from, DateTime to)
    {
        var logs = _usageLogRepo.GetForRange(from, to);
        var byDay = logs.GroupBy(x => x.CreatedAt.Date).OrderBy(g => g.Key).ToList();
        return byDay.Select(g => new DailyStatsItemDto
        {
            Date = g.Key.ToString("yyyy-MM-dd"),
            Cost = g.Sum(x => x.Cost),
            RequestCount = g.Count(),
            InputTokens = g.Sum(x => x.InputTokens),
            OutputTokens = g.Sum(x => x.OutputTokens)
        }).ToList();
    }

    public IReadOnlyList<SubKeyStatsItemDto> GetStatsBySubKey(DateTime from, DateTime to)
    {
        var logs = _usageLogRepo.GetForRange(from, to);
        var bySubKey = logs.GroupBy(x => x.SubKeyId).ToList();
        var list = new List<SubKeyStatsItemDto>();
        foreach (var g in bySubKey)
        {
            var sk = _subKeyRepo.GetById(g.Key);
            list.Add(new SubKeyStatsItemDto
            {
                SubKeyId = g.Key,
                Name = sk?.Name ?? g.Key,
                Cost = g.Sum(x => x.Cost),
                RequestCount = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens),
                OutputTokens = g.Sum(x => x.OutputTokens)
            });
        }
        return list.OrderByDescending(x => x.Cost).ToList();
    }

    public IReadOnlyList<ProviderStatsItemDto> GetStatsByProvider(DateTime from, DateTime to)
    {
        var logs = _usageLogRepo.GetForRange(from, to);
        var byProvider = logs.GroupBy(x => x.ProviderId).ToList();
        var list = new List<ProviderStatsItemDto>();
        foreach (var g in byProvider)
        {
            var p = _providerRepo.GetById(g.Key);
            list.Add(new ProviderStatsItemDto
            {
                ProviderId = g.Key,
                Name = p?.Name ?? g.Key,
                Cost = g.Sum(x => x.Cost),
                RequestCount = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens),
                OutputTokens = g.Sum(x => x.OutputTokens)
            });
        }
        return list.OrderByDescending(x => x.Cost).ToList();
    }

    private static ProviderDto ToDto(Provider p)
    {
        return new ProviderDto
        {
            Id = p.Id,
            Name = p.Name,
            Type = null,
            ApiBaseUrl = p.ApiBase ?? "",
            ApiKey = null,
            Models = p.Models.ToList(),
            IsEnabled = p.IsEnabled
        };
    }

    private static SubKeyDto ToDto(SubKey sk)
    {
        return new SubKeyDto
        {
            Id = sk.Id,
            Key = null,
            Name = sk.Name,
            ProviderIds = sk.AllowedProviders.ToList(),
            DailyLimit = sk.DailyTokenQuota <= 0 ? null : sk.DailyTokenQuota,
            MonthlyLimit = sk.MonthlyTokenQuota <= 0 ? null : sk.MonthlyTokenQuota,
            IsEnabled = sk.IsActive,
            CreatedAt = sk.CreatedAt,
            AllowedModels = null
        };
    }
}
