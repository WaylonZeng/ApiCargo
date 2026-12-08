using System.Data;
using System.Linq;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class ProviderModelRepository
{
    private readonly string _conn;

    public ProviderModelRepository(DatabaseService db) => _conn = db.ConnectionString;

    public IReadOnlyList<ProviderModel> GetAll()
    {
        var list = new List<ProviderModel>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "SELECT Id, ProviderId, ModelName, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, QualityScore, Weight, RpmLimit FROM ProviderModels ORDER BY ProviderId, Priority, CreatedAt", c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public IReadOnlyList<ProviderModel> GetByProviderId(string providerId)
    {
        var list = new List<ProviderModel>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "SELECT Id, ProviderId, ModelName, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, QualityScore, Weight, RpmLimit FROM ProviderModels WHERE ProviderId = @providerId ORDER BY Priority, CreatedAt", c);
        cmd.Parameters.AddWithValue("@providerId", providerId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public ProviderModel? GetById(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Id, ProviderId, ModelName, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, QualityScore, Weight, RpmLimit FROM ProviderModels WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    public ProviderModel? GetByModelName(string modelName)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Id, ProviderId, ModelName, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, QualityScore, Weight, RpmLimit FROM ProviderModels WHERE ModelName = @modelName AND IsEnabled = 1", c);
        cmd.Parameters.AddWithValue("@modelName", modelName);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    public void Save(ProviderModel m)
    {
        m.ModelName = NormalizeKnownCatalogModelName(m.ModelName);
        m.CapabilitiesRaw = ModelCapabilityHelper.NormalizeForStorage(m.CapabilitiesRaw, m.ModelName, m.ContextWindow);

        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT OR REPLACE INTO ProviderModels (Id, ProviderId, ModelName, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, QualityScore, Weight, RpmLimit)
            VALUES (@id, @providerId, @modelName, @isEnabled, @priority, @createdAt, @capabilitiesRaw, @contextWindow, @costPer1MInput, @costPer1MOutput, @speedScore, @codingScore, @reasoningScore, @analysisScore, @qualityScore, @weight, @rpmLimit)", c);
        cmd.Parameters.AddWithValue("@id", m.Id);
        cmd.Parameters.AddWithValue("@providerId", m.ProviderId);
        cmd.Parameters.AddWithValue("@modelName", m.ModelName);
        cmd.Parameters.AddWithValue("@isEnabled", m.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@priority", m.Priority);
        cmd.Parameters.AddWithValue("@createdAt", m.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("@capabilitiesRaw", m.CapabilitiesRaw ?? "");
        cmd.Parameters.AddWithValue("@contextWindow", m.ContextWindow);
        cmd.Parameters.AddWithValue("@costPer1MInput", (double)m.CostPer1MInput);
        cmd.Parameters.AddWithValue("@costPer1MOutput", (double)m.CostPer1MOutput);
        cmd.Parameters.AddWithValue("@speedScore", m.SpeedScore);
        cmd.Parameters.AddWithValue("@codingScore", m.CodingScore);
        cmd.Parameters.AddWithValue("@reasoningScore", m.ReasoningScore);
        cmd.Parameters.AddWithValue("@analysisScore", m.AnalysisScore);
        cmd.Parameters.AddWithValue("@qualityScore", m.QualityScore);
        cmd.Parameters.AddWithValue("@weight", Math.Max(1, m.Weight));
        cmd.Parameters.AddWithValue("@rpmLimit", m.RpmLimit);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM ProviderModels WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteByProviderId(string providerId)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM ProviderModels WHERE ProviderId = @providerId", c);
        cmd.Parameters.AddWithValue("@providerId", providerId);
        cmd.ExecuteNonQuery();
    }

    public int MigrateProvidersFromModelsRaw(IEnumerable<Provider> providers)
    {
        var changes = 0;
        foreach (var provider in providers)
        {
            changes += EnsureCatalogFromModelsRaw(provider, pruneMissing: false, onlyWhenEmpty: true);
        }
        return changes;
    }

    public int NormalizeKnownModelNames()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var tx = c.BeginTransaction();

        var changes = 0;
        foreach (var (legacyName, canonicalName) in GetKnownCanonicalMappings())
        {
            using var cmd = new SqliteCommand(@"
                UPDATE ProviderModels
                SET ModelName = @canonicalName
                WHERE lower(ModelName) = @legacyName
                  AND ModelName <> @canonicalName", c, tx);
            cmd.Parameters.AddWithValue("@legacyName", legacyName);
            cmd.Parameters.AddWithValue("@canonicalName", canonicalName);
            changes += cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return changes;
    }

    public int EnsureCatalogFromModelsRaw(Provider provider, bool pruneMissing = false, bool onlyWhenEmpty = false)
    {
        if (provider == null)
            return 0;

        var desiredNames = ParseModelNames(provider.ModelsRaw);
        if (desiredNames.Count == 0)
            return 0;

        var existing = GetByProviderId(provider.Id).ToList();
        if (onlyWhenEmpty && existing.Count > 0)
            return 0;

        var changes = 0;
        var desiredSet = desiredNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingByName = existing
            .GroupBy(model => model.ModelName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var seedByName = BuildLegacySeedModels(provider, desiredNames)
            .GroupBy(model => model.ModelName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var modelName in desiredNames)
        {
            if (existingByName.TryGetValue(modelName, out var current))
            {
                if (!current.IsEnabled)
                {
                    current.IsEnabled = true;
                    Save(current);
                    changes++;
                }
                continue;
            }

            if (!seedByName.TryGetValue(modelName, out var seed))
                continue;

            seed.Id = Guid.NewGuid().ToString();
            seed.ProviderId = provider.Id;
            seed.IsEnabled = true;
            Save(seed);
            changes++;
        }

        if (pruneMissing)
        {
            foreach (var stale in existing.Where(model => !desiredSet.Contains(model.ModelName)))
            {
                Delete(stale.Id);
                changes++;
            }
        }

        return changes;
    }

    public string NormalizeModelsRaw(string? modelsRaw)
        => string.Join(", ", ParseModelNames(modelsRaw));

    private static ProviderModel ReadRow(SqliteDataReader r)
    {
        var m = new ProviderModel
        {
            Id = r.GetString(0),
            ProviderId = r.GetString(1),
            ModelName = r.GetString(2),
            IsEnabled = r.GetInt64(3) != 0,
            Priority = r.GetInt32(4),
            CreatedAt = ParseDateTimeSafe(r.IsDBNull(5) ? null : r.GetString(5)),
            CapabilitiesRaw = r.IsDBNull(6) ? "" : r.GetString(6),
            ContextWindow = r.GetInt32(7),
            CostPer1MInput = (decimal)r.GetDouble(8),
            CostPer1MOutput = (decimal)r.GetDouble(9),
            SpeedScore = r.GetInt32(10),
            CodingScore = r.GetInt32(11),
            ReasoningScore = r.GetInt32(12),
            AnalysisScore = r.GetInt32(13),
            QualityScore = r.GetInt32(14),
            Weight = r.GetInt32(15) switch { <= 0 => 1, var w => w },
            RpmLimit = r.GetInt32(16)
        };
        return m;
    }

    private static DateTime ParseDateTimeSafe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return DateTime.UtcNow;
        return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.UtcNow;
    }

    private static List<string> ParseModelNames(string? modelsRaw)
    {
        if (string.IsNullOrWhiteSpace(modelsRaw))
            return [];

        return modelsRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => NormalizeKnownCatalogModelName(name))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string NormalizeKnownCatalogModelName(string? modelName)
    {
        var trimmed = (modelName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return string.Empty;

        return NormalizeModelKey(trimmed) switch
        {
            "minimaxm25highspeed" => "MiniMax-M2.5-highspeed",
            "minimaxm25" => "MiniMax-M2.5",
            "minimaxm21" => "MiniMax-M2.1",
            "minimaxm2" => "MiniMax-M2",
            _ => trimmed
        };
    }

    private static string NormalizeModelKey(string value)
    {
        var chars = value
            .Trim()
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray();
        return chars.Length == 0 ? string.Empty : new string(chars);
    }

    private static IReadOnlyList<(string LegacyName, string CanonicalName)> GetKnownCanonicalMappings() =>
    [
        ("minimax-m2.5-highspeed", "MiniMax-M2.5-highspeed"),
        ("minimax-m2.5", "MiniMax-M2.5"),
        ("minimax-m2.1", "MiniMax-M2.1"),
        ("minimax-m2", "MiniMax-M2")
    ];

    private static IReadOnlyList<ProviderModel> BuildLegacySeedModels(Provider provider, IReadOnlyList<string> desiredNames)
    {
        if (desiredNames.Count == 0)
            return [];

        var clone = new Provider
        {
            Id = provider.Id,
            Name = provider.Name,
            ApiBase = provider.ApiBase,
            ApiKeyEncrypted = provider.ApiKeyEncrypted,
            ModelsRaw = string.Join(", ", desiredNames),
            IsEnabled = provider.IsEnabled,
            Priority = provider.Priority,
            CreatedAt = provider.CreatedAt,
            CapabilitiesRaw = provider.CapabilitiesRaw,
            ContextWindow = provider.ContextWindow,
            CostPer1MInput = provider.CostPer1MInput,
            CostPer1MOutput = provider.CostPer1MOutput,
            SpeedScore = provider.SpeedScore,
            CodingScore = provider.CodingScore,
            ReasoningScore = provider.ReasoningScore,
            AnalysisScore = provider.AnalysisScore,
            QualityScore = provider.QualityScore,
            Weight = provider.Weight,
            RpmLimit = provider.RpmLimit
        };

        return RoutingEngine.GetAllModelsWithLegacyFallback([clone], Array.Empty<ProviderModel>())
            .Where(model => string.Equals(model.ProviderId, provider.Id, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
