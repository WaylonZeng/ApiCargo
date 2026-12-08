using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

public class SettingsService
{
    private readonly string _conn;
    private const string Table = "AppSettings";

    public SettingsService(DatabaseService db) => _conn = db.ConnectionString;

    public AppSettings Load()
    {
        var s = new AppSettings();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("SELECT Key, Value FROM " + Table, c);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var key = r.GetString(0);
            var val = r.IsDBNull(1) ? null : r.GetString(1);
            switch (key)
            {
                case "Port": s.Port = int.TryParse(val, out var p) ? p : 8080; break;
                case "RunAtStartup": s.RunAtStartup = val == "1"; break;
                case "AutoFailover": s.AutoFailover = val != "0"; break;
                case "TimeoutRetry": s.TimeoutRetry = val != "0"; break;
                case "TimeoutSeconds": s.TimeoutSeconds = int.TryParse(val, out var ts) ? ts : 10; break;
                case "TimeoutEnabled": s.TimeoutEnabled = val != "0"; break;
                case "LoadBalance": s.LoadBalance = val == "1"; break;
                case "EulaAccepted": s.EulaAccepted = val == "1"; break;
                case "Language": s.Language = val ?? "zh-CN"; break;
                case "BackupFolder": s.BackupFolder = val ?? ""; break;
                case "AutoBackupEnabled": s.AutoBackupEnabled = val == "1"; break;
                case "AutoBackupIntervalMinutes": s.AutoBackupIntervalMinutes = int.TryParse(val, out var abm) ? abm : 30; break;
                case "CooldownTimeSeconds": s.CooldownTimeSeconds = int.TryParse(val, out var cts) ? cts : 5; break;
                case "AllowedFailsPerMinute": s.AllowedFailsPerMinute = int.TryParse(val, out var afpm) ? afpm : 1; break;
                case "CacheEnabled": s.CacheEnabled = val == "1"; break;
                case "CacheTtlMinutes": s.CacheTtlMinutes = int.TryParse(val, out var ctm) ? ctm : 10; break;
                case "AlertWebhookUrl": s.AlertWebhookUrl = val ?? ""; break;
                case "AlertOnRateLimit": s.AlertOnRateLimit = val != "0"; break;
                case "AlertOnCooldown": s.AlertOnCooldown = val != "0"; break;
                case "LockFeatureEnabled": s.LockFeatureEnabled = val == "1"; break;
                case "LockPasswordSalt": s.LockPasswordSalt = val ?? ""; break;
                case "LockPasswordHash": s.LockPasswordHash = val ?? ""; break;
                case "UpdateCheckUrl": s.UpdateCheckUrl = val ?? ""; break;
                case "SkipSslCertificateValidation": s.SkipSslCertificateValidation = val == "1"; break;
                case "WhitelistEnabled": s.WhitelistEnabled = val != "0"; break;
                case "EnableRoutingLogs": s.EnableRoutingLogs = val == "1"; break;
                case "ModelFallbackChain": s.ModelFallbackChain = val ?? ""; break;
                case "UsePriorityWithRouting": s.UsePriorityWithRouting = val != "0"; break;
                case "StableRouting": s.StableRouting = val == "1"; break;
                case "SimpleRouting": s.SimpleRouting = val == "1"; break;
                case "RoutingOverridesClientModel": s.RoutingOverridesClientModel = val == "1"; break;
                case "CloseWindowDontAskAgain": s.CloseWindowDontAskAgain = val == "1"; break;
                case "CloseWindowAction": s.CloseWindowAction = val ?? "MinimizeToTray"; break;
                case "ManagementApiPort": s.ManagementApiPort = int.TryParse(val, out var map) ? Math.Clamp(map, 1024, 65535) : 8082; break;
                case "ManagementApiEnabled": s.ManagementApiEnabled = val != "0"; break;
                case "DefaultRoutingStrategy": s.DefaultRoutingStrategy = val ?? "Balanced"; break;
                case "RoutingWeightTaskFit": s.RoutingWeightTaskFit = ParseWeight(val); break;
                case "RoutingWeightQuality": s.RoutingWeightQuality = ParseWeight(val); break;
                case "RoutingWeightReliability": s.RoutingWeightReliability = ParseWeight(val); break;
                case "RoutingWeightDelivery": s.RoutingWeightDelivery = ParseWeight(val); break;
                case "RoutingWeightCost": s.RoutingWeightCost = ParseWeight(val); break;
                case "RoutingWeightContext": s.RoutingWeightContext = ParseWeight(val); break;
                case "RoutingWeightLoad": s.RoutingWeightLoad = ParseWeight(val); break;
                case "RoutingWeightRpm": s.RoutingWeightRpm = ParseWeight(val); break;
                case "RoutingPresetName": s.RoutingPresetName = val ?? ""; break;
                case "RoutingPresetDescription": s.RoutingPresetDescription = val ?? ""; break;
                case "ManagementApiToken": s.ManagementApiToken = val ?? ""; break;
                case "ManagementApiAuthEnabled": s.ManagementApiAuthEnabled = val != "0"; break;
                case "TokenRateLimitEnabled": s.TokenRateLimitEnabled = val == "1"; break;
                case "TokenRateLimitRequestsPerMinute": s.TokenRateLimitRequestsPerMinute = int.TryParse(val, out var trpm) ? Math.Max(0, trpm) : 60; break;
                case "TokenRateLimitInputTokensPerMinute": s.TokenRateLimitInputTokensPerMinute = int.TryParse(val, out var titpm) ? Math.Max(0, titpm) : 120000; break;
                case "TokenRateLimitTotalTokensPerMinute": s.TokenRateLimitTotalTokensPerMinute = int.TryParse(val, out var tttpm) ? Math.Max(0, tttpm) : 180000; break;
                case "MemoryBankEnabled": s.MemoryBankEnabled = val == "1"; break;
                case "MemoryBankMultiUserRiskAccepted": s.MemoryBankMultiUserRiskAccepted = val == "1"; break;
                case "MemoryBankRetainDays": s.MemoryBankRetainDays = int.TryParse(val, out var mbr) ? Math.Clamp(mbr, 1, 365) : 14; break;
                case "MemoryBankMaxEntriesPerDay": s.MemoryBankMaxEntriesPerDay = int.TryParse(val, out var mbm) ? Math.Clamp(mbm, 1, 50_000) : 200; break;
                case "MemoryBankMaxSnippetChars": s.MemoryBankMaxSnippetChars = int.TryParse(val, out var mbs) ? Math.Clamp(mbs, 256, 100_000) : 4000; break;
                case "MemoryBankMaxInjectionChars": s.MemoryBankMaxInjectionChars = int.TryParse(val, out var mbi) ? Math.Clamp(mbi, 512, 500_000) : 4000; break;
                case "MemoryBankInjectionMaxEntries": s.MemoryBankInjectionMaxEntries = int.TryParse(val, out var mbie) ? Math.Clamp(mbie, 1, 100) : 6; break;
                case "MemoryBankInjectIfMessagesAtMost": s.MemoryBankInjectIfMessagesAtMost = int.TryParse(val, out var mbim) ? Math.Clamp(mbim, 0, 500) : 10; break;
                case "MemoryBankRetrievalModelsRaw": s.MemoryBankRetrievalModelsRaw = val ?? ""; break;
                case "MemoryBankRetrievalMode": s.MemoryBankRetrievalMode = string.IsNullOrWhiteSpace(val) ? "Recent" : val.Trim(); break;
                case "MemoryBankRetrievalPoolSize": s.MemoryBankRetrievalPoolSize = int.TryParse(val, out var mbps) ? Math.Clamp(mbps, 10, 2000) : 120; break;
                case "MemoryBankVectorEnabled": s.MemoryBankVectorEnabled = val == "1"; break;
                case "MemoryBankEmbeddingProviderModelId": s.MemoryBankEmbeddingProviderModelId = val ?? ""; break;
                case "MemoryBankEmbeddingProviderId": s.MemoryBankEmbeddingProviderId = val ?? ""; break;
                case "MemoryBankEmbeddingModel": s.MemoryBankEmbeddingModel = val ?? ""; break;
                case "MemoryBankDispatcherEnabled": s.MemoryBankDispatcherEnabled = val == "1"; break;
                case "MemoryBankDispatcherProviderModelId": s.MemoryBankDispatcherProviderModelId = val ?? ""; break;
                case "MemoryBankDispatcherProviderId": s.MemoryBankDispatcherProviderId = val ?? ""; break;
                case "MemoryBankDispatcherModel": s.MemoryBankDispatcherModel = val ?? ""; break;
                case "MemoryBankDispatcherMaxTokens": s.MemoryBankDispatcherMaxTokens = int.TryParse(val, out var mbdt) ? Math.Clamp(mbdt, 64, 4096) : 800; break;
                case "AutoRefreshProviderModels": s.AutoRefreshProviderModels = val != "0"; break;
                case "ProviderModelRefreshStartupDelaySeconds": s.ProviderModelRefreshStartupDelaySeconds = int.TryParse(val, out var pmsd) ? Math.Clamp(pmsd, 0, 300) : 8; break;
                case "ProviderModelRefreshIntervalHours": s.ProviderModelRefreshIntervalHours = int.TryParse(val, out var pmih) ? Math.Clamp(pmih, 1, 24 * 30) : 24; break;
            }
        }
        return s;
    }

    public void Save(AppSettings s)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        Set(c, "Port", s.Port.ToString());
        Set(c, "RunAtStartup", s.RunAtStartup ? "1" : "0");
        Set(c, "AutoFailover", s.AutoFailover ? "1" : "0");
        Set(c, "TimeoutRetry", s.TimeoutRetry ? "1" : "0");
        Set(c, "TimeoutSeconds", s.TimeoutSeconds.ToString());
        Set(c, "TimeoutEnabled", s.TimeoutEnabled ? "1" : "0");
        Set(c, "LoadBalance", s.LoadBalance ? "1" : "0");
        Set(c, "EulaAccepted", s.EulaAccepted ? "1" : "0");
        Set(c, "Language", s.Language ?? "zh-CN");
        Set(c, "BackupFolder", s.BackupFolder ?? "");
        Set(c, "AutoBackupEnabled", s.AutoBackupEnabled ? "1" : "0");
        Set(c, "AutoBackupIntervalMinutes", s.AutoBackupIntervalMinutes.ToString());
        Set(c, "CooldownTimeSeconds", s.CooldownTimeSeconds.ToString());
        Set(c, "AllowedFailsPerMinute", s.AllowedFailsPerMinute.ToString());
        Set(c, "CacheEnabled", s.CacheEnabled ? "1" : "0");
        Set(c, "CacheTtlMinutes", s.CacheTtlMinutes.ToString());
        Set(c, "AlertWebhookUrl", s.AlertWebhookUrl ?? "");
        Set(c, "AlertOnRateLimit", s.AlertOnRateLimit ? "1" : "0");
        Set(c, "AlertOnCooldown", s.AlertOnCooldown ? "1" : "0");
        Set(c, "LockFeatureEnabled", s.LockFeatureEnabled ? "1" : "0");
        Set(c, "LockPasswordSalt", s.LockPasswordSalt ?? "");
        Set(c, "LockPasswordHash", s.LockPasswordHash ?? "");
        Set(c, "UpdateCheckUrl", s.UpdateCheckUrl ?? "");
        Set(c, "SkipSslCertificateValidation", s.SkipSslCertificateValidation ? "1" : "0");
        Set(c, "WhitelistEnabled", s.WhitelistEnabled ? "1" : "0");
        Set(c, "EnableRoutingLogs", s.EnableRoutingLogs ? "1" : "0");
        Set(c, "ModelFallbackChain", s.ModelFallbackChain ?? "");
        Set(c, "UsePriorityWithRouting", s.UsePriorityWithRouting ? "1" : "0");
        Set(c, "StableRouting", s.StableRouting ? "1" : "0");
        Set(c, "SimpleRouting", s.SimpleRouting ? "1" : "0");
        Set(c, "RoutingOverridesClientModel", s.RoutingOverridesClientModel ? "1" : "0");
        Set(c, "CloseWindowDontAskAgain", s.CloseWindowDontAskAgain ? "1" : "0");
        Set(c, "CloseWindowAction", s.CloseWindowAction ?? "MinimizeToTray");
        Set(c, "ManagementApiPort", s.ManagementApiPort.ToString());
        Set(c, "ManagementApiEnabled", s.ManagementApiEnabled ? "1" : "0");
        Set(c, "DefaultRoutingStrategy", s.DefaultRoutingStrategy ?? "Balanced");
        Set(c, "RoutingWeightTaskFit", FormatWeight(s.RoutingWeightTaskFit));
        Set(c, "RoutingWeightQuality", FormatWeight(s.RoutingWeightQuality));
        Set(c, "RoutingWeightReliability", FormatWeight(s.RoutingWeightReliability));
        Set(c, "RoutingWeightDelivery", FormatWeight(s.RoutingWeightDelivery));
        Set(c, "RoutingWeightCost", FormatWeight(s.RoutingWeightCost));
        Set(c, "RoutingWeightContext", FormatWeight(s.RoutingWeightContext));
        Set(c, "RoutingWeightLoad", FormatWeight(s.RoutingWeightLoad));
        Set(c, "RoutingWeightRpm", FormatWeight(s.RoutingWeightRpm));
        Set(c, "RoutingPresetName", s.RoutingPresetName ?? "");
        Set(c, "RoutingPresetDescription", s.RoutingPresetDescription ?? "");
        Set(c, "ManagementApiToken", s.ManagementApiToken ?? "");
        Set(c, "ManagementApiAuthEnabled", s.ManagementApiAuthEnabled ? "1" : "0");
        Set(c, "TokenRateLimitEnabled", s.TokenRateLimitEnabled ? "1" : "0");
        Set(c, "TokenRateLimitRequestsPerMinute", Math.Max(0, s.TokenRateLimitRequestsPerMinute).ToString());
        Set(c, "TokenRateLimitInputTokensPerMinute", Math.Max(0, s.TokenRateLimitInputTokensPerMinute).ToString());
        Set(c, "TokenRateLimitTotalTokensPerMinute", Math.Max(0, s.TokenRateLimitTotalTokensPerMinute).ToString());
        Set(c, "MemoryBankEnabled", s.MemoryBankEnabled ? "1" : "0");
        Set(c, "MemoryBankMultiUserRiskAccepted", s.MemoryBankMultiUserRiskAccepted ? "1" : "0");
        Set(c, "MemoryBankRetainDays", Math.Clamp(s.MemoryBankRetainDays, 1, 365).ToString());
        Set(c, "MemoryBankMaxEntriesPerDay", Math.Clamp(s.MemoryBankMaxEntriesPerDay, 1, 50_000).ToString());
        Set(c, "MemoryBankMaxSnippetChars", Math.Clamp(s.MemoryBankMaxSnippetChars, 256, 100_000).ToString());
        Set(c, "MemoryBankMaxInjectionChars", Math.Clamp(s.MemoryBankMaxInjectionChars, 512, 500_000).ToString());
        Set(c, "MemoryBankInjectionMaxEntries", Math.Clamp(s.MemoryBankInjectionMaxEntries, 1, 100).ToString());
        Set(c, "MemoryBankInjectIfMessagesAtMost", Math.Clamp(s.MemoryBankInjectIfMessagesAtMost, 0, 500).ToString());
        Set(c, "MemoryBankRetrievalModelsRaw", s.MemoryBankRetrievalModelsRaw ?? "");
        Set(c, "MemoryBankRetrievalMode", string.IsNullOrWhiteSpace(s.MemoryBankRetrievalMode) ? "Recent" : s.MemoryBankRetrievalMode.Trim());
        Set(c, "MemoryBankRetrievalPoolSize", Math.Clamp(s.MemoryBankRetrievalPoolSize, 10, 2000).ToString());
        Set(c, "MemoryBankVectorEnabled", s.MemoryBankVectorEnabled ? "1" : "0");
        Set(c, "MemoryBankEmbeddingProviderModelId", s.MemoryBankEmbeddingProviderModelId ?? "");
        Set(c, "MemoryBankEmbeddingProviderId", s.MemoryBankEmbeddingProviderId ?? "");
        Set(c, "MemoryBankEmbeddingModel", s.MemoryBankEmbeddingModel ?? "");
        Set(c, "MemoryBankDispatcherEnabled", s.MemoryBankDispatcherEnabled ? "1" : "0");
        Set(c, "MemoryBankDispatcherProviderModelId", s.MemoryBankDispatcherProviderModelId ?? "");
        Set(c, "MemoryBankDispatcherProviderId", s.MemoryBankDispatcherProviderId ?? "");
        Set(c, "MemoryBankDispatcherModel", s.MemoryBankDispatcherModel ?? "");
        Set(c, "MemoryBankDispatcherMaxTokens", Math.Clamp(s.MemoryBankDispatcherMaxTokens, 64, 4096).ToString());
        Set(c, "AutoRefreshProviderModels", s.AutoRefreshProviderModels ? "1" : "0");
        Set(c, "ProviderModelRefreshStartupDelaySeconds", Math.Clamp(s.ProviderModelRefreshStartupDelaySeconds, 0, 300).ToString());
        Set(c, "ProviderModelRefreshIntervalHours", Math.Clamp(s.ProviderModelRefreshIntervalHours, 1, 24 * 30).ToString());
    }

    private static double ParseWeight(string? raw)
    {
        if (!double.TryParse(raw, out var value))
            return 1.0;
        return ClampWeight(value);
    }

    private static string FormatWeight(double value) => ClampWeight(value).ToString("0.###");

    private static double ClampWeight(double value) => Math.Clamp(value, 0, 3);

    private void Set(SqliteConnection c, string key, string value)
    {
        using var cmd = new SqliteCommand("INSERT OR REPLACE INTO AppSettings (Key, Value) VALUES (@k, @v)", c);
        cmd.Parameters.AddWithValue("@k", key);
        cmd.Parameters.AddWithValue("@v", value);
        cmd.ExecuteNonQuery();
    }
}
