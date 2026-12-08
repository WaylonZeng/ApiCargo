using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class CompressionSettingsRepository
{
    private readonly string _conn;
    private const string Table = "CompressionSettings";

    public CompressionSettingsRepository(DatabaseService db) => _conn = db.ConnectionString;

    public CompressionSettings Get()
    {
        var s = new CompressionSettings();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand($"SELECT Key, Value FROM {Table}", c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var key = r.GetString(0);
            var val = r.IsDBNull(1) ? null : r.GetString(1);
            switch (key)
            {
                case "CompressionEnabled": s.Enabled = val == "true" || val == "1"; break;
                case "CompressionThreshold": s.Threshold = int.TryParse(val, out var t) ? t : 5000; break;
                case "MinBlockSize": s.MinBlockSize = int.TryParse(val, out var mb) ? mb : 20; break;
                case "MinSavings": s.MinSavings = int.TryParse(val, out var ms) ? ms : 100; break;
                case "UseShortRef": s.UseShortRef = val != "false" && val != "0"; break;
            }
        }
        return s;
    }

    public void Save(CompressionSettings s)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        Set(c, "CompressionEnabled", s.Enabled ? "true" : "false");
        Set(c, "CompressionThreshold", s.Threshold.ToString());
        Set(c, "MinBlockSize", s.MinBlockSize.ToString());
        Set(c, "MinSavings", s.MinSavings.ToString());
        Set(c, "UseShortRef", s.UseShortRef ? "true" : "false");
    }

    private void Set(SqliteConnection c, string key, string value)
    {
        using var cmd = new SqliteCommand(
            "INSERT OR REPLACE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES (@k, @v, datetime('now'))", c);
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", value);
        cmd.ExecuteNonQuery();
    }
}
