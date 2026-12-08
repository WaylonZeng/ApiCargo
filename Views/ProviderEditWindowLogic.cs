using ApiCargo.Models;

namespace ApiCargo.Views;

internal static class ProviderEditWindowLogic
{
    internal static Provider BuildTemporaryProvider(string name, string apiBase, string encryptedApiKey, int priority)
    {
        return new Provider
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            ApiBase = apiBase,
            ApiKeyEncrypted = encryptedApiKey,
            ModelsRaw = "",
            CapabilitiesRaw = "",
            ContextWindow = 0,
            CostPer1MInput = 0,
            CostPer1MOutput = 0,
            SpeedScore = 50,
            CodingScore = 50,
            ReasoningScore = 50,
            AnalysisScore = 50,
            QualityScore = 50,
            Weight = 1,
            RpmLimit = 0,
            Priority = priority,
            CreatedAt = DateTime.UtcNow
        };
    }
}
