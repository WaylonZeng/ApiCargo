using System.Data;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class ProviderRepository
{
    private readonly string _conn;

    public ProviderRepository(DatabaseService db) => _conn = db.ConnectionString;

    public IReadOnlyList<Provider> GetAll()
    {
        var list = new List<Provider>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "SELECT Id, Name, ApiBase, ApiKeyEncrypted, ModelsRaw, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, Weight, RpmLimit FROM Providers ORDER BY Priority, CreatedAt", c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(ReadRow(r));
        return list;
    }

    public Provider? GetById(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Id, Name, ApiBase, ApiKeyEncrypted, ModelsRaw, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, Weight, RpmLimit FROM Providers WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRow(r) : null;
    }

    public void Save(Provider p)
    {
        p.CapabilitiesRaw = ModelCapabilityHelper.NormalizeForStorage(
            p.CapabilitiesRaw,
            providerName: p.Name,
            apiBase: p.ApiBase);

        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT OR REPLACE INTO Providers (Id, Name, ApiBase, ApiKeyEncrypted, ModelsRaw, IsEnabled, Priority, CreatedAt, CapabilitiesRaw, ContextWindow, CostPer1MInput, CostPer1MOutput, SpeedScore, CodingScore, ReasoningScore, AnalysisScore, Weight, RpmLimit)
            VALUES (@id, @name, @apiBase, @apiKeyEncrypted, @modelsRaw, @isEnabled, @priority, @createdAt, @capabilitiesRaw, @contextWindow, @costPer1MInput, @costPer1MOutput, @speedScore, @codingScore, @reasoningScore, @analysisScore, @weight, @rpmLimit)", c);
        cmd.Parameters.AddWithValue("@id", p.Id);
        cmd.Parameters.AddWithValue("@name", p.Name);
        cmd.Parameters.AddWithValue("@apiBase", p.ApiBase);
        cmd.Parameters.AddWithValue("@apiKeyEncrypted", p.ApiKeyEncrypted);
        cmd.Parameters.AddWithValue("@modelsRaw", p.ModelsRaw ?? "");
        cmd.Parameters.AddWithValue("@isEnabled", p.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@priority", p.Priority);
        cmd.Parameters.AddWithValue("@createdAt", p.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("@capabilitiesRaw", p.CapabilitiesRaw ?? "");
        cmd.Parameters.AddWithValue("@contextWindow", p.ContextWindow);
        cmd.Parameters.AddWithValue("@costPer1MInput", (double)p.CostPer1MInput);
        cmd.Parameters.AddWithValue("@costPer1MOutput", (double)p.CostPer1MOutput);
        cmd.Parameters.AddWithValue("@speedScore", p.SpeedScore);
        cmd.Parameters.AddWithValue("@codingScore", p.CodingScore);
        cmd.Parameters.AddWithValue("@reasoningScore", p.ReasoningScore);
        cmd.Parameters.AddWithValue("@analysisScore", p.AnalysisScore);
        cmd.Parameters.AddWithValue("@weight", Math.Max(1, p.Weight));
        cmd.Parameters.AddWithValue("@rpmLimit", p.RpmLimit);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM Providers WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>解密 API Key。若 master.key 已更换（如曾删除重建），旧数据无法解密，返回空字符串，需用户重新填写。</summary>
    public string DecryptApiKey(Provider p)
    {
        try { return AesHelper.Decrypt(p?.ApiKeyEncrypted ?? ""); }
        catch { return ""; }
    }

    private static Provider ReadRow(SqliteDataReader r)
    {
        var p = new Provider
        {
            Id = r.GetString(0),
            Name = r.GetString(1),
            ApiBase = r.GetString(2),
            ApiKeyEncrypted = r.GetString(3),
            ModelsRaw = r.IsDBNull(4) ? "" : r.GetString(4),
            IsEnabled = r.GetInt64(5) != 0,
            Priority = r.GetInt32(6),
            CreatedAt = ParseDateTimeSafe(r.IsDBNull(7) ? null : r.GetString(7))
        };
        if (r.FieldCount >= 16)
        {
            p.CapabilitiesRaw = r.IsDBNull(8) ? "" : r.GetString(8);
            p.ContextWindow = r.GetInt32(9);
            p.CostPer1MInput = (decimal)r.GetDouble(10);
            p.CostPer1MOutput = (decimal)r.GetDouble(11);
            p.SpeedScore = r.GetInt32(12);
            p.CodingScore = r.GetInt32(13);
            p.ReasoningScore = r.GetInt32(14);
            p.AnalysisScore = r.GetInt32(15);
        }
        if (r.FieldCount >= 18)
        {
            p.Weight = r.GetInt32(16) switch { <= 0 => 1, var w => w };
            p.RpmLimit = r.GetInt32(17);
        }
        return p;
    }

    private static DateTime ParseDateTimeSafe(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return DateTime.UtcNow;
        return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.UtcNow;
    }
}
