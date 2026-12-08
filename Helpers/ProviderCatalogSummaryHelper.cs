using ApiCargo.Models;

namespace ApiCargo.Helpers;

public static class ProviderCatalogSummaryHelper
{
    public static bool TryApplyToProvider(Provider provider, IReadOnlyList<ProviderModel> models, bool preserveExplicitCapabilities = false)
    {
        if (provider == null || models.Count == 0)
        {
            return false;
        }

        var effectiveModels = models
            .Where(model => model.IsEnabled)
            .OrderBy(model => model.Priority)
            .ThenBy(model => model.CreatedAt)
            .ToList();

        if (effectiveModels.Count == 0)
        {
            effectiveModels = models
                .OrderBy(model => model.Priority)
                .ThenBy(model => model.CreatedAt)
                .ToList();
        }

        if (effectiveModels.Count == 0)
        {
            return false;
        }

        provider.ModelsRaw = string.Join(", ",
            effectiveModels
                .Select(model => model.ModelName?.Trim())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase));

        if (!preserveExplicitCapabilities || string.IsNullOrWhiteSpace(provider.CapabilitiesRaw))
        {
            provider.CapabilitiesRaw = string.Join(", ",
                effectiveModels
                    .SelectMany(model => ModelCapabilityHelper.ParseAndInferCapabilities(model.CapabilitiesRaw, model.ModelName, model.ContextWindow))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(capability => capability, StringComparer.OrdinalIgnoreCase));
        }

        provider.ContextWindow = effectiveModels.Max(model => Math.Max(0, model.ContextWindow));
        provider.CostPer1MInput = AveragePositive(effectiveModels.Select(model => model.CostPer1MInput));
        provider.CostPer1MOutput = AveragePositive(effectiveModels.Select(model => model.CostPer1MOutput));
        provider.SpeedScore = AverageScore(effectiveModels.Select(model => model.SpeedScore));
        provider.CodingScore = AverageScore(effectiveModels.Select(model => model.CodingScore));
        provider.ReasoningScore = AverageScore(effectiveModels.Select(model => model.ReasoningScore));
        provider.AnalysisScore = AverageScore(effectiveModels.Select(model => model.AnalysisScore));

        var qualityScores = effectiveModels
            .Select(model => model.QualityScore > 0
                ? model.QualityScore
                : (int)Math.Round((model.CodingScore + model.ReasoningScore + model.AnalysisScore) / 3.0))
            .ToList();
        provider.QualityScore = AverageScore(qualityScores);

        return true;
    }

    private static decimal AveragePositive(IEnumerable<decimal> values)
    {
        var list = values
            .Where(value => value > 0)
            .ToList();

        if (list.Count == 0)
        {
            return 0m;
        }

        return decimal.Round(list.Average(), 6, MidpointRounding.AwayFromZero);
    }

    private static int AverageScore(IEnumerable<int> values)
    {
        var list = values.ToList();
        if (list.Count == 0)
        {
            return 50;
        }

        return (int)Math.Clamp(Math.Round(list.Average(), MidpointRounding.AwayFromZero), 1, 100);
    }
}
