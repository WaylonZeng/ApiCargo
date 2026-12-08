using System.Linq;
using ApiCargo.Helpers;
using ApiCargo.Models;

namespace ApiCargo.Services;

/// <summary>
/// 路由策略
/// </summary>
public enum BalanceStrategy
{
    CostFirst,
    QualityFirst,
    Balanced,
    SpeedFirst,
    Value,
    BestMatch,
    Shuffle,
    LeastBusy,
    RateLimitAware
}

/// <summary>
/// 路由偏好
/// </summary>
public class RoutingPreference
{
    public BalanceStrategy Strategy { get; set; } = BalanceStrategy.Balanced;
    public decimal? MaxCostPerRequest { get; set; }
    public int? MaxLatencyMs { get; set; }
}

/// <summary>
/// 路由候选诊断信息，用于日志与调参。
/// </summary>
public sealed class RoutingCandidateDiagnostic
{
    public int Rank { get; init; }
    public string ProviderId { get; init; } = string.Empty;
    public string ProviderName { get; init; } = string.Empty;
    public string ModelId { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public bool LegacyDerived { get; init; }
    public double Score { get; init; }
    public int ModelMatch { get; init; }
    public int MatchCount { get; init; }
    public int RpmHeadroom { get; init; }
    public long RequestCount { get; init; }
    public double SuccessRate { get; init; }
    public double EwmaLatencyMs { get; init; }
    public double TaskFit { get; init; }
    public double Quality { get; init; }
    public double Reliability { get; init; }
    public double Delivery { get; init; }
    public double CostEfficiency { get; init; }
    public double ContextFit { get; init; }
    public double LoadScore { get; init; }
    public double RpmScore { get; init; }
    public double RequestedModelBonus { get; init; }
    public string PerformanceScope { get; init; } = "default";
    public double HealthScore { get; init; }
    public string HealthStatus { get; init; } = "unknown";
}

/// <summary>
/// 智能路由引擎：先做硬过滤，再基于统一评分模型排序。
/// </summary>
public class RoutingEngine(
    TaskClassifier classifier,
    ProviderRepository providerRepo,
    ProviderModelRepository modelRepo,
    SettingsService settingsService,
    ProviderCooldownService? cooldown = null,
    CircuitBreakerService? circuitBreaker = null,
    ProviderHealthService? healthService = null,
    ProviderLoadTracker? loadTracker = null,
    ProviderRpmTracker? rpmTracker = null,
    ProviderPerformanceTracker? perfTracker = null)
{
    private readonly TaskClassifier _classifier = classifier;
    private readonly ProviderRepository _providerRepo = providerRepo;
    private readonly ProviderModelRepository _modelRepo = modelRepo;
    private readonly SettingsService _settingsService = settingsService;
    private readonly ProviderCooldownService? _cooldown = cooldown;
    private readonly CircuitBreakerService? _circuitBreaker = circuitBreaker;
    private readonly ProviderHealthService? _healthService = healthService;
    private readonly ProviderLoadTracker? _loadTracker = loadTracker;
    private readonly ProviderRpmTracker? _rpmTracker = rpmTracker;
    private readonly ProviderPerformanceTracker? _perfTracker = perfTracker;
    private const double Epsilon = 0.05;

    private readonly record struct EffectiveWeights(
        double TaskFit,
        double Quality,
        double Reliability,
        double Delivery,
        double Cost,
        double Context,
        double Load,
        double Rpm);

    private sealed class ScoreBreakdown
    {
        public required double TotalScore { get; init; }
        public required double TaskFit { get; init; }
        public required double Quality { get; init; }
        public required double Reliability { get; init; }
        public required double Delivery { get; init; }
        public required double CostEfficiency { get; init; }
        public required double ContextFit { get; init; }
        public required double LoadScore { get; init; }
        public required double RpmScore { get; init; }
        public required double RequestedModelBonus { get; init; }
        public required double EwmaLatencyMs { get; init; }
        public required double SuccessRate { get; init; }
        public required long RequestCount { get; init; }
        public required string PerformanceScope { get; init; }
        public required double HealthScore { get; init; }
        public required string HealthStatus { get; init; }
    }

    private sealed class ScoredItem
    {
        public required ProviderModel Model { get; init; }
        public required Provider Provider { get; init; }
        public required double Score { get; init; }
        public required int MatchCount { get; init; }
        public required int ModelMatch { get; init; }
        public required int RpmHeadroom { get; init; }
        public required ScoreBreakdown Breakdown { get; init; }
    }

    /// <summary>
    /// 合并数据库中的 ProviderModel 与服务商「支持模型」列表中尚未单独建行的模型（legacy 行），
    /// 确保 ModelsRaw 里配置的模型均可参与自动路由。
    /// </summary>
    public static IReadOnlyList<ProviderModel> GetAllModelsWithLegacyFallback(IEnumerable<Provider> providers, IEnumerable<ProviderModel> configuredModels)
    {
        var providerList = providers.ToList();
        var modelList = configuredModels.ToList();
        var byProviderId = modelList
            .GroupBy(m => m.ProviderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var merged = new List<ProviderModel>(modelList);
        foreach (var provider in providerList)
        {
            if (provider.Models.Count == 0)
                continue;

            var existingForProvider = byProviderId.GetValueOrDefault(provider.Id) ?? [];
            var existingNames = new HashSet<string>(
                existingForProvider.Select(m => m.ModelName.Trim()),
                StringComparer.OrdinalIgnoreCase);

            for (var index = 0; index < provider.Models.Count; index++)
            {
                var trimmed = provider.Models[index].Trim();
                if (trimmed.Length == 0 || existingNames.Contains(trimmed))
                    continue;

                var legacyProfile = BuildLegacyModelProfile(provider, trimmed);
                var fp = ModelCapabilityHelper.CreateStableFingerprint(provider.Id, trimmed);
                merged.Add(new ProviderModel
                {
                    Id = $"legacy::{provider.Id}::{fp}",
                    ProviderId = provider.Id,
                    ModelName = trimmed,
                    IsEnabled = provider.IsEnabled,
                    Priority = (provider.Priority * 1000) + index,
                    CreatedAt = provider.CreatedAt,
                    CapabilitiesRaw = legacyProfile.CapabilitiesRaw,
                    ContextWindow = legacyProfile.ContextWindow,
                    CostPer1MInput = provider.CostPer1MInput,
                    CostPer1MOutput = provider.CostPer1MOutput,
                    SpeedScore = legacyProfile.SpeedScore,
                    CodingScore = legacyProfile.CodingScore,
                    ReasoningScore = legacyProfile.ReasoningScore,
                    AnalysisScore = legacyProfile.AnalysisScore,
                    QualityScore = legacyProfile.QualityScore,
                    Weight = Math.Max(1, provider.Weight),
                    RpmLimit = provider.RpmLimit
                });
                existingNames.Add(trimmed);
            }
        }

        return merged;
    }

    public (Provider Provider, ProviderModel Model, TaskProfile Profile) SelectBestModelWithProfile(
        string requestBody,
        RoutingPreference preference,
        string[] allowedProviders,
        string? contentType = null,
        IReadOnlyList<string>? mergePreferredCapabilityHints = null)
    {
        var (ordered, profile, _) = SelectOrderedModelsDetailedWithProfile(
            requestBody, preference, allowedProviders, usePriorityWithRouting: true, stableRouting: false, contentType, mergePreferredCapabilityHints);
        if (ordered.Count == 0)
            throw new InvalidOperationException("无可用模型");
        return (ordered[0].Provider, ordered[0].Model, profile);
    }

    public (IReadOnlyList<(Provider Provider, ProviderModel Model)> Ordered, TaskProfile Profile) SelectOrderedModelsWithProfile(
        string requestBody,
        RoutingPreference preference,
        string[] allowedProviders,
        bool usePriorityWithRouting = true,
        bool stableRouting = false,
        string? contentType = null,
        IReadOnlyList<string>? mergePreferredCapabilityHints = null)
    {
        var (ordered, profile, _) = SelectOrderedModelsDetailedWithProfile(
            requestBody, preference, allowedProviders, usePriorityWithRouting, stableRouting, contentType, mergePreferredCapabilityHints);
        return (ordered, profile);
    }

    public (IReadOnlyList<(Provider Provider, ProviderModel Model)> Ordered, TaskProfile Profile, IReadOnlyList<RoutingCandidateDiagnostic> Diagnostics) SelectOrderedModelsDetailedWithProfile(
        string requestBody,
        RoutingPreference preference,
        string[] allowedProviders,
        bool usePriorityWithRouting = true,
        bool stableRouting = false,
        string? contentType = null,
        IReadOnlyList<string>? mergePreferredCapabilityHints = null)
    {
        var profile = _classifier.Classify(requestBody, contentType);
        TaskClassifier.ApplyScenarioRoutingMetadata(profile, requestBody, contentType, mergePreferredCapabilityHints);
        var allProviders = _providerRepo.GetAll().ToDictionary(p => p.Id, p => p);
        var mergedModels = GetAllModelsWithLegacyFallback(allProviders.Values, _modelRepo.GetAll());
        var allModels = ProxyMemoryBankService.ExcludeDispatcherFromRouting(mergedModels, _settingsService.Load());
        var candidates = GetCandidates(profile, preference, allowedProviders, allProviders, allModels);
        if (candidates.Count == 0)
            return (Array.Empty<(Provider, ProviderModel)>(), profile, Array.Empty<RoutingCandidateDiagnostic>());

        var scored = ScoreCandidates(candidates, allProviders, profile, preference);
        var ordered = GetOrderedByStrategy(scored, preference, usePriorityWithRouting);

        if (!stableRouting && !profile.IsStreaming && preference.Strategy != BalanceStrategy.Shuffle && Random.Shared.NextDouble() < Epsilon)
        {
            var explore = TryPickExplorationCandidate(ordered);
            if (explore != null)
                ordered = [explore, .. ordered.Where(x => x.Model.Id != explore.Model.Id)];
        }

        if (preference.Strategy == BalanceStrategy.Shuffle && ordered.Count > 1)
        {
            var first = WeightedRandomPick(ordered);
            ordered = [first, .. ordered.Where(x => x.Model.Id != first.Model.Id)];
        }

        var diagnostics = ordered
            .Select((item, index) => ToDiagnostic(item, index + 1))
            .ToList();

        return (ordered.Select(x => (x.Provider, x.Model)).ToList(), profile, diagnostics);
    }

    private List<ProviderModel> GetCandidates(TaskProfile profile, RoutingPreference preference, string[] allowedProviders, IReadOnlyDictionary<string, Provider> allProviders, IReadOnlyList<ProviderModel> allModels)
    {
        var baseCandidates = allModels
            .Where(m => m.IsEnabled && allowedProviders.Contains(m.ProviderId))
            .Where(m => allProviders.TryGetValue(m.ProviderId, out var provider) && provider.IsEnabled)
            .Where(m => allProviders.TryGetValue(m.ProviderId, out var p) && MeetsRequiredScenarioCapabilities(m, p, profile))
            .Where(m => m.ContextWindow <= 0 || m.ContextWindow >= profile.RequiredContextTokens)
            .ToList();

        if (baseCandidates.Count == 0)
            return [];

        var candidates = baseCandidates;
        if (_cooldown != null)
        {
            candidates = candidates.Where(m => !_cooldown.IsInCooldown(m.ProviderId)).ToList();
            if (candidates.Count == 0)
            {
                var minCooldown = baseCandidates.Min(m => _cooldown.GetRemainingCooldown(m.ProviderId));
                candidates = baseCandidates
                    .Where(m => _cooldown.GetRemainingCooldown(m.ProviderId) == minCooldown)
                    .ToList();
            }
        }

        if (_circuitBreaker != null)
        {
            var circuitAvailable = candidates
                .Where(m => !_circuitBreaker.IsOpen(m.ProviderId, m.ModelName))
                .ToList();
            if (circuitAvailable.Count > 0)
                candidates = circuitAvailable;
        }

        if (preference.Strategy == BalanceStrategy.RateLimitAware && _rpmTracker != null)
        {
            var rpmAware = candidates
                .Where(m => m.RpmLimit <= 0 || _rpmTracker.GetCountInLastMinute(m.ProviderId) < m.RpmLimit)
                .ToList();
            if (rpmAware.Count > 0)
            {
                candidates = rpmAware;
            }
            else
            {
                var limited = candidates.Where(m => m.RpmLimit > 0).ToList();
                if (limited.Count > 0)
                {
                    var minUsageRatio = limited.Min(GetRpmUsageRatio);
                    candidates = candidates
                        .Where(m => m.RpmLimit <= 0 || Math.Abs(GetRpmUsageRatio(m) - minUsageRatio) < 0.0001)
                        .ToList();
                }
            }
        }

        return candidates;
    }

    private List<ScoredItem> ScoreCandidates(IReadOnlyList<ProviderModel> candidates, IReadOnlyDictionary<string, Provider> allProviders, TaskProfile profile, RoutingPreference preference)
    {
        var maxCost = candidates.Count > 0
            ? (double)candidates.Max(m => m.CostPer1MInput + m.CostPer1MOutput * 0.3m)
            : 1.0;
        if (maxCost <= 0)
            maxCost = 1.0;
        var weights = GetEffectiveWeights(preference.Strategy);

        return candidates.Select(model =>
        {
            var provider = allProviders[model.ProviderId];
            var breakdown = BuildScoreBreakdown(model, provider, profile, preference, maxCost, weights);
            return new ScoredItem
            {
                Model = model,
                Provider = provider,
                Score = breakdown.TotalScore,
                MatchCount = GetScenarioCapabilityMatchCount(model, provider, profile),
                ModelMatch = GetModelMatch(model, profile.RequestedModel),
                RpmHeadroom = GetRpmHeadroom(model),
                Breakdown = breakdown
            };
        }).ToList();
    }

    private List<ScoredItem> GetOrderedByStrategy(List<ScoredItem> scored, RoutingPreference preference, bool usePriorityWithRouting = false)
    {
        Func<ScoredItem, IComparable> tieBreaker = usePriorityWithRouting
            ? item => item.Model.Priority
            : item => item.Model.ModelName;

        return scored
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.ModelMatch)
            .ThenByDescending(item => item.MatchCount)
            .ThenBy(tieBreaker)
            .ToList();
    }

    private ScoredItem? TryPickExplorationCandidate(IReadOnlyList<ScoredItem> ordered)
    {
        if (ordered.Count < 2)
            return null;

        var bestScore = ordered[0].Score;
        var nearBest = ordered
            .Where(item => bestScore - item.Score <= 0.08)
            .OrderBy(item => _perfTracker?.GetRequestCount(item.Provider.Id, item.Model.ModelName) ?? 0)
            .Take(Math.Min(4, ordered.Count))
            .ToList();

        if (nearBest.Count < 2)
            return null;

        return nearBest[Random.Shared.Next(1, nearBest.Count)];
    }

    private static int GetModelMatch(ProviderModel model, string? requestedModel)
    {
        if (string.IsNullOrWhiteSpace(requestedModel))
            return 0;

        var want = requestedModel.Trim();
        if (string.Equals(want, "auto", StringComparison.OrdinalIgnoreCase))
            return 1;
        if (string.Equals(model.ModelName, want, StringComparison.OrdinalIgnoreCase))
            return 2;
        if (model.ModelName.Contains(want, StringComparison.OrdinalIgnoreCase) || want.Contains(model.ModelName, StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    private static ScoredItem WeightedRandomPick(IReadOnlyList<ScoredItem> weighted)
    {
        if (weighted.Count == 1)
            return weighted[0];

        var weights = weighted
            .Select(item =>
            {
                var scoreWeight = Math.Max(0.05, item.Score);
                return Math.Max(1, (int)Math.Round(scoreWeight * 100 * Math.Max(1, item.Model.Weight)));
            })
            .ToList();

        var total = weights.Sum();
        if (total <= 0)
            return weighted[0];

        var roll = Random.Shared.Next(total);
        for (var i = 0; i < weighted.Count; i++)
        {
            if (roll < weights[i])
                return weighted[i];
            roll -= weights[i];
        }

        return weighted[^1];
    }

    private ScoreBreakdown BuildScoreBreakdown(ProviderModel model, Provider provider, TaskProfile profile, RoutingPreference preference, double maxCost, EffectiveWeights weights)
    {
        var quality = GetQualityScore(model);
        var taskFit = GetTaskFitScore(model, provider, profile, quality);
        var costRaw = (double)(model.CostPer1MInput + model.CostPer1MOutput * 0.3m);
        var costScore = maxCost > 0 ? Math.Clamp(1.0 - (costRaw / maxCost), 0, 1) : 0.5;
        var speedScore = Math.Clamp(model.SpeedScore / 100.0, 0, 1);
        var perfSnapshot = _perfTracker?.GetScopedPerformanceSnapshot(model.ProviderId, model.ModelName)
            ?? new ProviderPerformanceTracker.ScopedPerformanceSnapshot(new ProviderPerformanceTracker.PerformanceSnapshot(1000, 0.95, 0), "default");
        var perf = perfSnapshot.Snapshot;
        var healthSnapshot = _healthService?.GetSnapshot(model.ProviderId, model.ModelName);
        var healthScore = (healthSnapshot?.Score ?? 75.0) / 100.0;
        var latencyScore = Math.Clamp(1.0 - (perf.EwmaLatencyMs / 12000.0), 0, 1);
        var deliveryScore = ((latencyScore * 0.55) + (speedScore * 0.45)) * 0.8 + (healthScore * 0.2);
        var reliabilityScore = (Math.Clamp(perf.SuccessRate, 0, 1) * 0.7) + (healthScore * 0.3);
        var contextScore = GetContextScore(model, profile);
        var loadScore = 1.0 / (1.0 + (_loadTracker?.GetCurrentLoad(model.ProviderId) ?? 0));
        var rpmScore = model.RpmLimit <= 0 || _rpmTracker == null
            ? 1.0
            : Math.Clamp((double)GetRpmHeadroom(model) / model.RpmLimit, 0, 1);
        var requestedModelBonus = GetRequestedModelBonus(model, profile.RequestedModel, preference.Strategy);

        var score =
            (taskFit * weights.TaskFit) +
            (quality * weights.Quality) +
            (reliabilityScore * weights.Reliability) +
            (deliveryScore * weights.Delivery) +
            (costScore * weights.Cost) +
            (contextScore * weights.Context) +
            (loadScore * weights.Load) +
            (rpmScore * weights.Rpm) +
            requestedModelBonus;

        if (preference.MaxCostPerRequest.HasValue && costRaw > (double)preference.MaxCostPerRequest.Value)
            score *= 0.4;
        if (preference.MaxLatencyMs.HasValue && perf.EwmaLatencyMs > preference.MaxLatencyMs.Value)
            score *= 0.5;

        return new ScoreBreakdown
        {
            TotalScore = score,
            TaskFit = taskFit,
            Quality = quality,
            Reliability = reliabilityScore,
            Delivery = deliveryScore,
            CostEfficiency = costScore,
            ContextFit = contextScore,
            LoadScore = loadScore,
            RpmScore = rpmScore,
            RequestedModelBonus = requestedModelBonus,
            EwmaLatencyMs = perf.EwmaLatencyMs,
            SuccessRate = perf.SuccessRate,
            RequestCount = perf.RequestCount,
            PerformanceScope = perfSnapshot.Scope,
            HealthScore = healthSnapshot?.Score ?? 75.0,
            HealthStatus = healthSnapshot?.Status ?? "unknown"
        };
    }

    private static double GetQualityScore(ProviderModel model)
    {
        var capabilityAverage = Math.Clamp((model.CodingScore + model.ReasoningScore + model.AnalysisScore) / 300.0, 0, 1);
        if (model.QualityScore <= 0)
            return capabilityAverage;

        var explicitQuality = Math.Clamp(model.QualityScore / 100.0, 0, 1);
        return (explicitQuality * 0.6) + (capabilityAverage * 0.4);
    }

    private static double GetTaskFitScore(ProviderModel model, Provider provider, TaskProfile profile, double fallbackQuality)
    {
        var hintCount = profile.ScenarioCapabilityHints.Count;
        var matchCount = GetScenarioCapabilityMatchCount(model, provider, profile);
        var capabilityScore = hintCount > 0
            ? Math.Clamp(matchCount / (double)hintCount, 0, 1)
            : Math.Clamp(matchCount / 3.0, 0, 1);
        var specialtyScore = profile.Type switch
        {
            TaskType.Coding => model.CodingScore / 100.0,
            TaskType.Debugging => ((model.CodingScore * 0.6) + (model.ReasoningScore * 0.4)) / 100.0,
            TaskType.Reasoning => model.ReasoningScore / 100.0,
            TaskType.Analysis => model.AnalysisScore / 100.0,
            TaskType.Vision => ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Vision)
                ? Math.Max(model.AnalysisScore, model.ReasoningScore) / 100.0
                : 0.15,
            TaskType.LongContext => GetLongContextFit(model, profile),
            _ => fallbackQuality
        };

        var complexityMultiplier = profile.Complexity switch
        {
            Complexity.Complex => 1.1,
            Complexity.Medium => 1.05,
            _ => 1.0
        };

        return Math.Clamp(((specialtyScore * 0.6) + (capabilityScore * 0.4)) * complexityMultiplier, 0, 1);
    }

    private static double GetLongContextFit(ProviderModel model, TaskProfile profile)
    {
        if (model.ContextWindow <= 0)
            return 0.9;

        var ratio = (double)model.ContextWindow / Math.Max(profile.RequiredContextTokens, 1);
        return Math.Clamp((ratio - 1.0) / 2.0 + 0.5, 0, 1);
    }

    private static double GetContextScore(ProviderModel model, TaskProfile profile)
    {
        if (model.ContextWindow <= 0)
            return 0.75;
        if (model.ContextWindow < profile.RequiredContextTokens)
            return 0;

        var ratio = (double)model.ContextWindow / Math.Max(profile.RequiredContextTokens, 1);
        return Math.Clamp((ratio - 1.0) / 2.0 + 0.5, 0, 1);
    }

    private static double GetRequestedModelBonus(ProviderModel model, string? requestedModel, BalanceStrategy strategy)
    {
        return GetModelMatch(model, requestedModel) switch
        {
            2 when strategy == BalanceStrategy.BestMatch => 0.18,
            2 => 0.10,
            1 => 0.04,
            _ => 0
        };
    }

    private static (double TaskFit, double Quality, double Reliability, double Delivery, double Cost, double Context, double Load, double Rpm) GetStrategyWeights(BalanceStrategy strategy)
    {
        return strategy switch
        {
            BalanceStrategy.QualityFirst => (0.30, 0.20, 0.20, 0.10, 0.04, 0.07, 0.04, 0.05),
            BalanceStrategy.CostFirst => (0.20, 0.08, 0.18, 0.08, 0.30, 0.05, 0.04, 0.07),
            BalanceStrategy.SpeedFirst => (0.22, 0.08, 0.18, 0.28, 0.08, 0.04, 0.08, 0.04),
            BalanceStrategy.Value => (0.26, 0.08, 0.18, 0.16, 0.18, 0.04, 0.04, 0.06),
            BalanceStrategy.BestMatch => (0.38, 0.10, 0.18, 0.10, 0.05, 0.08, 0.04, 0.07),
            BalanceStrategy.LeastBusy => (0.22, 0.08, 0.16, 0.12, 0.08, 0.04, 0.24, 0.06),
            BalanceStrategy.RateLimitAware => (0.20, 0.08, 0.18, 0.10, 0.08, 0.04, 0.06, 0.26),
            BalanceStrategy.Shuffle => (0.28, 0.10, 0.18, 0.12, 0.14, 0.06, 0.06, 0.06),
            _ => (0.28, 0.10, 0.20, 0.12, 0.15, 0.06, 0.04, 0.05)
        };
    }

    private EffectiveWeights GetEffectiveWeights(BalanceStrategy strategy)
    {
        var (taskFit, quality, reliability, delivery, cost, context, load, rpm) = GetStrategyWeights(strategy);
        var settings = _settingsService.Load();

        var weightedTaskFit = taskFit * ClampMultiplier(settings.RoutingWeightTaskFit);
        var weightedQuality = quality * ClampMultiplier(settings.RoutingWeightQuality);
        var weightedReliability = reliability * ClampMultiplier(settings.RoutingWeightReliability);
        var weightedDelivery = delivery * ClampMultiplier(settings.RoutingWeightDelivery);
        var weightedCost = cost * ClampMultiplier(settings.RoutingWeightCost);
        var weightedContext = context * ClampMultiplier(settings.RoutingWeightContext);
        var weightedLoad = load * ClampMultiplier(settings.RoutingWeightLoad);
        var weightedRpm = rpm * ClampMultiplier(settings.RoutingWeightRpm);

        var total = weightedTaskFit + weightedQuality + weightedReliability + weightedDelivery + weightedCost + weightedContext + weightedLoad + weightedRpm;
        if (total <= 0)
        {
            return new EffectiveWeights(taskFit, quality, reliability, delivery, cost, context, load, rpm);
        }

        return new EffectiveWeights(
            weightedTaskFit / total,
            weightedQuality / total,
            weightedReliability / total,
            weightedDelivery / total,
            weightedCost / total,
            weightedContext / total,
            weightedLoad / total,
            weightedRpm / total);
    }

    private static double ClampMultiplier(double value) => Math.Clamp(value, 0, 3);

    private static bool MeetsRequiredScenarioCapabilities(ProviderModel model, Provider provider, TaskProfile profile)
    {
        if (profile.RequiredScenarioCapabilities.Count == 0)
            return true;

        return ModelCapabilityHelper.SupportsAll(model, provider, profile.RequiredScenarioCapabilities);
    }

    /// <summary>统计场景能力提示与模型有效能力（含推断与服务商继承）的匹配数。</summary>
    private static int GetScenarioCapabilityMatchCount(ProviderModel model, Provider provider, TaskProfile profile)
    {
        if (profile.ScenarioCapabilityHints.Count > 0)
        {
            var n = 0;
            foreach (var hint in profile.ScenarioCapabilityHints)
            {
                if (ModelCapabilityHelper.HasCapability(model, provider, hint))
                    n++;
            }

            return n;
        }

        var count = 0;
        if (profile.Type == TaskType.Vision && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Vision))
            count++;
        if (profile.Type == TaskType.LongContext && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.LongContext))
            count++;

        var typeLower = profile.Type.ToString().ToLowerInvariant();
        if (ModelCapabilityHelper.HasCapability(model, provider, typeLower))
            count++;
        if ((profile.Type == TaskType.Coding || profile.Type == TaskType.Debugging) &&
            ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Coding))
            count++;
        if (profile.Type == TaskType.Reasoning && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Reasoning))
            count++;
        if (profile.Type == TaskType.Analysis && ModelCapabilityHelper.HasCapability(model, provider, ModelCapabilityHelper.Analysis))
            count++;
        return count;
    }

    private int GetRpmHeadroom(ProviderModel model)
    {
        if (_rpmTracker == null || model.RpmLimit <= 0)
            return int.MaxValue;
        return Math.Max(0, model.RpmLimit - _rpmTracker.GetCountInLastMinute(model.ProviderId));
    }

    private double GetRpmUsageRatio(ProviderModel model)
    {
        if (_rpmTracker == null || model.RpmLimit <= 0)
            return 0;
        return (double)_rpmTracker.GetCountInLastMinute(model.ProviderId) / model.RpmLimit;
    }

    private sealed class LegacyModelProfile
    {
        public required string CapabilitiesRaw { get; init; }
        public required int ContextWindow { get; init; }
        public required int SpeedScore { get; init; }
        public required int CodingScore { get; init; }
        public required int ReasoningScore { get; init; }
        public required int AnalysisScore { get; init; }
        public required int QualityScore { get; init; }
    }

    private static LegacyModelProfile BuildLegacyModelProfile(Provider provider, string modelName)
    {
        var lower = modelName.Trim().ToLowerInvariant();
        var speed = provider.SpeedScore > 0 ? provider.SpeedScore : 50;
        var coding = provider.CodingScore > 0 ? provider.CodingScore : 50;
        var reasoning = provider.ReasoningScore > 0 ? provider.ReasoningScore : 50;
        var analysis = provider.AnalysisScore > 0 ? provider.AnalysisScore : 50;
        var contextWindow = provider.ContextWindow > 0 ? provider.ContextWindow : InferLegacyContextWindow(lower);

        if (lower.Contains("coder", StringComparison.Ordinal) || lower.Contains("code", StringComparison.Ordinal))
        {
            coding += 18;
            reasoning += 4;
            analysis += 8;
            speed -= 4;
        }

        if (lower.Contains("next", StringComparison.Ordinal))
        {
            coding += 10;
            speed += 8;
        }

        if (lower.Contains("max", StringComparison.Ordinal))
        {
            reasoning += 10;
            analysis += 8;
            speed -= 2;
        }

        if (lower.Contains("plus", StringComparison.Ordinal))
        {
            reasoning += 6;
            analysis += 5;
            speed += 2;
        }

        if (lower.Contains("glm-5", StringComparison.Ordinal))
        {
            coding += 4;
            reasoning += 12;
            analysis += 10;
        }

        if (lower.Contains("glm-4.7", StringComparison.Ordinal))
        {
            coding += 2;
            reasoning += 8;
            analysis += 8;
        }

        if (lower.Contains("kimi", StringComparison.Ordinal))
        {
            reasoning += 10;
            analysis += 8;
            speed += 4;
        }

        if (lower.Contains("minimax", StringComparison.Ordinal) || lower.Contains("m2.5", StringComparison.Ordinal))
        {
            reasoning += 6;
            analysis += 4;
            speed += 5;
        }

        if (lower.Contains("flash", StringComparison.Ordinal) || lower.Contains("lite", StringComparison.Ordinal) ||
            lower.Contains("mini", StringComparison.Ordinal) || lower.Contains("turbo", StringComparison.Ordinal))
        {
            speed += 12;
            reasoning -= 4;
            analysis -= 4;
        }

        if (lower.Contains("r1", StringComparison.Ordinal) || lower.Contains("reason", StringComparison.Ordinal))
        {
            reasoning += 14;
            speed -= 6;
        }

        if (lower.Contains("vision", StringComparison.Ordinal) || lower.Contains("vl", StringComparison.Ordinal))
        {
            analysis += 6;
        }

        speed = ClampScore(speed);
        coding = ClampScore(coding);
        reasoning = ClampScore(reasoning);
        analysis = ClampScore(analysis);

        var providerQuality = provider.QualityScore > 0
            ? provider.QualityScore
            : (provider.CodingScore + provider.ReasoningScore + provider.AnalysisScore) / 3;
        var blendedQuality = providerQuality > 0
            ? (int)Math.Round((providerQuality * 0.55) + (((coding + reasoning + analysis) / 3.0) * 0.45))
            : (int)Math.Round((coding + reasoning + analysis) / 3.0);

        return new LegacyModelProfile
        {
            CapabilitiesRaw = ModelCapabilityHelper.BuildDefaultCapabilitiesRaw(modelName, contextWindow, provider.CapabilitiesRaw),
            ContextWindow = contextWindow,
            SpeedScore = speed,
            CodingScore = coding,
            ReasoningScore = reasoning,
            AnalysisScore = analysis,
            QualityScore = ClampScore(blendedQuality)
        };
    }

    private static int InferLegacyContextWindow(string lower)
    {
        if (lower.Contains("1000k", StringComparison.Ordinal) || lower.Contains("1m", StringComparison.Ordinal))
            return 1_000_000;
        if (lower.Contains("512k", StringComparison.Ordinal))
            return 512_000;
        if (lower.Contains("262144", StringComparison.Ordinal) || lower.Contains("262k", StringComparison.Ordinal))
            return 262_144;
        if (lower.Contains("256k", StringComparison.Ordinal))
            return 256_000;
        if (lower.Contains("200k", StringComparison.Ordinal))
            return 200_000;
        if (lower.Contains("192k", StringComparison.Ordinal))
            return 192_000;
        if (lower.Contains("128k", StringComparison.Ordinal))
            return 128_000;
        if (lower.Contains("kimi", StringComparison.Ordinal) || lower.Contains("qwen3-max", StringComparison.Ordinal))
            return 256_000;
        if (lower.Contains("glm-5", StringComparison.Ordinal))
            return 192_000;
        if (lower.Contains("qwen3.5-plus", StringComparison.Ordinal) || lower.Contains("glm-4.7", StringComparison.Ordinal) || lower.Contains("m2.5", StringComparison.Ordinal))
            return 128_000;
        if (lower.Contains("coder-next", StringComparison.Ordinal))
            return 128_000;
        if (lower.Contains("coder", StringComparison.Ordinal) || lower.Contains("code", StringComparison.Ordinal))
            return 96_000;
        return 0;
    }

    private static int ClampScore(int value) => Math.Clamp(value, 1, 100);

    private static RoutingCandidateDiagnostic ToDiagnostic(ScoredItem item, int rank) => new()
    {
        Rank = rank,
        ProviderId = item.Provider.Id,
        ProviderName = item.Provider.Name,
        ModelId = item.Model.Id,
        ModelName = item.Model.ModelName,
        LegacyDerived = item.Model.Id.StartsWith("legacy::", StringComparison.OrdinalIgnoreCase),
        Score = Math.Round(item.Score, 6),
        ModelMatch = item.ModelMatch,
        MatchCount = item.MatchCount,
        RpmHeadroom = item.RpmHeadroom,
        RequestCount = item.Breakdown.RequestCount,
        SuccessRate = Math.Round(item.Breakdown.SuccessRate, 4),
        EwmaLatencyMs = Math.Round(item.Breakdown.EwmaLatencyMs, 2),
        TaskFit = Math.Round(item.Breakdown.TaskFit, 4),
        Quality = Math.Round(item.Breakdown.Quality, 4),
        Reliability = Math.Round(item.Breakdown.Reliability, 4),
        Delivery = Math.Round(item.Breakdown.Delivery, 4),
        CostEfficiency = Math.Round(item.Breakdown.CostEfficiency, 4),
        ContextFit = Math.Round(item.Breakdown.ContextFit, 4),
        LoadScore = Math.Round(item.Breakdown.LoadScore, 4),
        RpmScore = Math.Round(item.Breakdown.RpmScore, 4),
        RequestedModelBonus = Math.Round(item.Breakdown.RequestedModelBonus, 4),
        PerformanceScope = item.Breakdown.PerformanceScope,
        HealthScore = Math.Round(item.Breakdown.HealthScore, 2),
        HealthStatus = item.Breakdown.HealthStatus
    };

    // ========== 向后兼容方法（Provider 级别路由）==========

    public (Provider Provider, TaskProfile Profile) SelectBestProviderWithProfile(string requestBody, RoutingPreference preference, string[] allowedProviders)
    {
        var (provider, _, profile) = SelectBestModelWithProfile(requestBody, preference, allowedProviders);
        return (provider, profile);
    }

    public Provider SelectBestProvider(string requestBody, RoutingPreference preference, string[] allowedProviders)
        => SelectBestProviderWithProfile(requestBody, preference, allowedProviders).Provider;

    public (IReadOnlyList<Provider> Ordered, TaskProfile Profile) SelectOrderedProvidersWithProfile(string requestBody, RoutingPreference preference, string[] allowedProviders, bool usePriorityWithRouting = true, bool stableRouting = false)
    {
        var (ordered, profile, _) = SelectOrderedModelsDetailedWithProfile(requestBody, preference, allowedProviders, usePriorityWithRouting, stableRouting);
        return (ordered.Select(x => x.Provider).Distinct().ToList(), profile);
    }
}
