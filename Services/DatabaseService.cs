using System.Data;
using System.IO;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

/// <summary>
/// SQLite 数据库初始化与存取
/// </summary>
public class DatabaseService
{
    /// <summary>启动后固化的数据库绝对路径，供备份/还原等直接引用，避免工作目录漂移。</summary>
    private static string? s_canonicalDbPath;

    /// <summary>
    /// 获取数据库文件路径（不创建服务，供启动时应用待还原文件等使用）。启动后若有实例则返回固化的绝对路径。
    /// </summary>
    public static string GetDatabasePath() => s_canonicalDbPath ?? ResolveDbPath();

    private static string ResolveDbPath()
    {
        // 以 AppContext.BaseDirectory 为准（dotnet run 与发布 exe 下表现一致），避免受 CurrentDirectory 干扰
        var baseDir = (AppContext.BaseDirectory ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(baseDir))
            baseDir = ".";

        var isDebug = baseDir.Contains("Debug", StringComparison.OrdinalIgnoreCase)
                      || baseDir.Contains("调试", StringComparison.OrdinalIgnoreCase);
#if DEBUG
        isDebug = true;
#endif
        if (isDebug)
        {
            // 开发/调试：数据库放在输出目录，并强制转为绝对路径
            return Path.GetFullPath(Path.Combine(baseDir, "airouter.db"));
        }
        // 正式环境：AppData
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            SecureFolderHelper.AppDataFolderName, "airouter.db");
        return Path.GetFullPath(appDataPath);
    }

    private readonly string _dbPath;
    private readonly string _connectionString;

    public DatabaseService()
    {
        _dbPath = Path.GetFullPath(ResolveDbPath());
        if (s_canonicalDbPath == null)
            s_canonicalDbPath = _dbPath;
        var dir = Path.GetDirectoryName(_dbPath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
        EnsureSchema();
        try { SecureFolderHelper.RestrictToCurrentUser(_dbPath, isDirectory: false); } catch { /* best effort */ }
    }

    private void EnsureSchema()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        // 启用 WAL 模式，减少并发写入时的 "database is locked" 风险
        using (var walCmd = conn.CreateCommand())
        {
            walCmd.CommandText = "PRAGMA journal_mode=WAL;";
            walCmd.ExecuteNonQuery();
        }
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Providers (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                ApiBase TEXT NOT NULL,
                ApiKeyEncrypted TEXT NOT NULL,
                ModelsRaw TEXT,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                Priority INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS SubKeys (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                KeyPrefix TEXT NOT NULL,
                KeyHash TEXT NOT NULL UNIQUE,
                AllowedProvidersRaw TEXT,
                MonthlyQuota REAL NOT NULL DEFAULT 0,
                MonthlyUsage REAL NOT NULL DEFAULT 0,
                IsActive INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL,
                UsageMonth TEXT NOT NULL,
                DailyTokenQuota INTEGER NOT NULL DEFAULT 0,
                MonthlyTokenQuota INTEGER NOT NULL DEFAULT 0,
                DailyTokenUsage INTEGER NOT NULL DEFAULT 0,
                MonthlyTokenUsage INTEGER NOT NULL DEFAULT 0,
                UsageDay TEXT NOT NULL DEFAULT ''
            );
            CREATE TABLE IF NOT EXISTS UsageLogs (
                Id TEXT PRIMARY KEY,
                SubKeyId TEXT NOT NULL,
                ProviderId TEXT NOT NULL,
                Model TEXT NOT NULL,
                InputTokens INTEGER NOT NULL DEFAULT 0,
                OutputTokens INTEGER NOT NULL DEFAULT 0,
                Cost REAL NOT NULL DEFAULT 0,
                Status TEXT NOT NULL,
                CacheSource TEXT NOT NULL DEFAULT '',
                CacheScope TEXT NOT NULL DEFAULT '',
                DurationMs INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS RequestLogs (
                Id TEXT PRIMARY KEY,
                TraceId TEXT NOT NULL DEFAULT '',
                SubKeyId TEXT NOT NULL,
                ProviderId TEXT NOT NULL,
                Model TEXT NOT NULL,
                Status TEXT NOT NULL,
                RetryCount INTEGER NOT NULL DEFAULT 0,
                FallbackUsed INTEGER NOT NULL DEFAULT 0,
                CacheSource TEXT NOT NULL DEFAULT '',
                CacheScope TEXT NOT NULL DEFAULT '',
                DurationMs INTEGER NOT NULL DEFAULT 0,
                Cost REAL NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_UsageLogs_SubKeyId ON UsageLogs(SubKeyId);
            CREATE INDEX IF NOT EXISTS IX_UsageLogs_ProviderId ON UsageLogs(ProviderId);
            CREATE INDEX IF NOT EXISTS IX_UsageLogs_CreatedAt ON UsageLogs(CreatedAt);
            CREATE INDEX IF NOT EXISTS IX_RequestLogs_SubKeyId ON RequestLogs(SubKeyId);
            CREATE INDEX IF NOT EXISTS IX_RequestLogs_ProviderId ON RequestLogs(ProviderId);
            CREATE INDEX IF NOT EXISTS IX_RequestLogs_CreatedAt ON RequestLogs(CreatedAt);
        ";
        cmd.ExecuteNonQuery();
        MigrateSubKeysTokenColumns(conn);
        MigrateSubKeyProviderLimits(conn);
        MigrateProvidersCapabilities(conn);
        MigrateSubKeyIntelligentRouting(conn);
        MigrateTimeoutSecondsTo60(conn);
        EnsureUsageLogCacheMetadataColumns(conn);
        EnsureRoutingLogsTable(conn);
        EnsureTraceIdColumns(conn);
        EnsureRequestLogTelemetryColumns(conn);
        EnsureCompressionSettingsTable(conn);
        EnsureCompressionLogsTable(conn);
        EnsureAgentHubTables(conn);
        EnsureAgentControlCenterTables(conn);
        MigrateProjectWorkspacePath(conn);
        EnsureProxyMemoryBankTable(conn);
        EnsureProxyMemoryBankExtraColumns(conn);
        EnsureMemoryBankSidecarStatsTable(conn);
    }

    private static void EnsureMemoryBankSidecarStatsTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS MemoryBankSidecarStats (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                EmbedCalls INTEGER NOT NULL DEFAULT 0,
                EmbedPromptTokens INTEGER NOT NULL DEFAULT 0,
                DispatchCalls INTEGER NOT NULL DEFAULT 0,
                DispatchPromptTokens INTEGER NOT NULL DEFAULT 0,
                DispatchCompletionTokens INTEGER NOT NULL DEFAULT 0
            );
            INSERT OR IGNORE INTO MemoryBankSidecarStats (Id) VALUES (1);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void EnsureProxyMemoryBankTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS ProxyMemoryBankEntries (
                Id TEXT PRIMARY KEY,
                SubKeyId TEXT NOT NULL,
                ClientZone TEXT NOT NULL,
                DateUtc TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                ModelName TEXT NOT NULL DEFAULT '',
                TraceId TEXT NOT NULL DEFAULT '',
                PayloadGzip BLOB NOT NULL,
                InputChars INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_ProxyMemoryBank_SubKey_Zone_Date ON ProxyMemoryBankEntries(SubKeyId, ClientZone, DateUtc);
            CREATE INDEX IF NOT EXISTS IX_ProxyMemoryBank_CreatedAt ON ProxyMemoryBankEntries(CreatedAt);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void EnsureProxyMemoryBankExtraColumns(SqliteConnection conn)
    {
        EnsureColumnExists(conn, "ProxyMemoryBankEntries", "KeywordsRaw", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "ProxyMemoryBankEntries", "EmbeddingBlob", "BLOB");
    }

    private static void EnsureAgentHubTables(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Agents (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Status TEXT NOT NULL DEFAULT 'offline',
                Capabilities TEXT,
                LastHeartbeat TEXT,
                ActiveTasks INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS Tasks (
                TaskId TEXT PRIMARY KEY,
                Status TEXT NOT NULL DEFAULT 'pending',
                Priority INTEGER NOT NULL DEFAULT 0,
                Payload TEXT,
                Result TEXT,
                CreatedAt TEXT NOT NULL,
                AssignedAgentId TEXT,
                CompletedAt TEXT,
                FOREIGN KEY (AssignedAgentId) REFERENCES Agents(Id)
            );
            CREATE INDEX IF NOT EXISTS IX_Agents_Status ON Agents(Status);
            CREATE INDEX IF NOT EXISTS IX_Tasks_Status ON Tasks(Status);
            CREATE INDEX IF NOT EXISTS IX_Tasks_AssignedAgentId ON Tasks(AssignedAgentId);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void EnsureAgentControlCenterTables(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS Projects (
                ProjectId TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Goal TEXT NOT NULL,
                Description TEXT NOT NULL DEFAULT '',
                Status TEXT NOT NULL,
                Owner TEXT NOT NULL DEFAULT '',
                Priority INTEGER NOT NULL DEFAULT 0,
                MainAgentId TEXT NOT NULL DEFAULT '',
                TotalProgress INTEGER NOT NULL DEFAULT 0,
                BlockerSummary TEXT NOT NULL DEFAULT '',
                StrategyProfileJson TEXT NOT NULL DEFAULT '',
                WorkspacePath TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_Projects_Status ON Projects(Status);
            CREATE INDEX IF NOT EXISTS IX_Projects_UpdatedAt ON Projects(UpdatedAt);

            CREATE TABLE IF NOT EXISTS AgentNodes (
                AgentId TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                ParentAgentId TEXT NOT NULL DEFAULT '',
                AgentName TEXT NOT NULL,
                AgentRole TEXT NOT NULL,
                AgentType TEXT NOT NULL,
                Status TEXT NOT NULL,
                SubKeyId TEXT NOT NULL DEFAULT '',
                ToolBindingJson TEXT NOT NULL DEFAULT '',
                ModelPolicyJson TEXT NOT NULL DEFAULT '',
                ProgressPercent INTEGER NOT NULL DEFAULT 0,
                CurrentTaskId TEXT NOT NULL DEFAULT '',
                LastHeartbeat TEXT NOT NULL DEFAULT '',
                SortOrder INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_AgentNodes_ProjectId ON AgentNodes(ProjectId);
            CREATE INDEX IF NOT EXISTS IX_AgentNodes_ParentAgentId ON AgentNodes(ParentAgentId);
            CREATE INDEX IF NOT EXISTS IX_AgentNodes_Status ON AgentNodes(Status);

            CREATE TABLE IF NOT EXISTS AgentKeyBindings (
                BindingId TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                AgentId TEXT NOT NULL,
                SubKeyId TEXT NOT NULL,
                AllowedProvidersRaw TEXT NOT NULL DEFAULT '',
                AllowedModelsRaw TEXT NOT NULL DEFAULT '',
                BudgetLimit REAL NOT NULL DEFAULT 0,
                RateLimitProfileJson TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS IX_AgentKeyBindings_AgentId ON AgentKeyBindings(AgentId);
            CREATE INDEX IF NOT EXISTS IX_AgentKeyBindings_ProjectId ON AgentKeyBindings(ProjectId);

            CREATE TABLE IF NOT EXISTS TaskItems (
                TaskId TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                AgentId TEXT NOT NULL DEFAULT '',
                ParentTaskId TEXT NOT NULL DEFAULT '',
                Title TEXT NOT NULL,
                Goal TEXT NOT NULL DEFAULT '',
                TaskType TEXT NOT NULL,
                Status TEXT NOT NULL,
                Priority INTEGER NOT NULL DEFAULT 0,
                ProgressPercent INTEGER NOT NULL DEFAULT 0,
                BlockedByTaskIdsJson TEXT NOT NULL DEFAULT '[]',
                ResultSummary TEXT NOT NULL DEFAULT '',
                StartedAt TEXT NOT NULL DEFAULT '',
                CompletedAt TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_TaskItems_ProjectId ON TaskItems(ProjectId);
            CREATE INDEX IF NOT EXISTS IX_TaskItems_AgentId ON TaskItems(AgentId);
            CREATE INDEX IF NOT EXISTS IX_TaskItems_ParentTaskId ON TaskItems(ParentTaskId);
            CREATE INDEX IF NOT EXISTS IX_TaskItems_Status ON TaskItems(Status);

            CREATE TABLE IF NOT EXISTS ToolEndpoints (
                ToolId TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                ToolType TEXT NOT NULL,
                LocationType TEXT NOT NULL,
                Endpoint TEXT NOT NULL DEFAULT '',
                AuthMode TEXT NOT NULL DEFAULT '',
                CapabilitiesRaw TEXT NOT NULL DEFAULT '',
                Status TEXT NOT NULL,
                LastSeenAt TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ToolEndpoints_Status ON ToolEndpoints(Status);
            CREATE INDEX IF NOT EXISTS IX_ToolEndpoints_ToolType ON ToolEndpoints(ToolType);

            CREATE TABLE IF NOT EXISTS ProjectEvents (
                EventId TEXT PRIMARY KEY,
                ProjectId TEXT NOT NULL,
                AgentId TEXT NOT NULL DEFAULT '',
                TaskId TEXT NOT NULL DEFAULT '',
                EventType TEXT NOT NULL,
                EventSummary TEXT NOT NULL,
                EventPayloadJson TEXT NOT NULL DEFAULT '{}',
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ProjectEvents_ProjectId ON ProjectEvents(ProjectId);
            CREATE INDEX IF NOT EXISTS IX_ProjectEvents_CreatedAt ON ProjectEvents(CreatedAt);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void MigrateProjectWorkspacePath(SqliteConnection conn)
    {
        EnsureColumnExists(conn, "Projects", "WorkspacePath", "TEXT NOT NULL DEFAULT ''");
    }

    private static void EnsureCompressionSettingsTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS CompressionSettings (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Key TEXT UNIQUE NOT NULL,
                Value TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            INSERT OR IGNORE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES ('CompressionEnabled', 'true', datetime('now'));
            INSERT OR IGNORE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES ('CompressionThreshold', '5000', datetime('now'));
            INSERT OR IGNORE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES ('MinBlockSize', '20', datetime('now'));
            INSERT OR IGNORE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES ('MinSavings', '100', datetime('now'));
            INSERT OR IGNORE INTO CompressionSettings (Key, Value, UpdatedAt) VALUES ('UseShortRef', 'true', datetime('now'));
        ";
        cmd.ExecuteNonQuery();
    }

    private static void MigrateTimeoutSecondsTo60(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AppSettings SET Value = '60' WHERE Key = 'TimeoutSeconds'";
        cmd.ExecuteNonQuery();
    }

    private static void EnsureRoutingLogsTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS RoutingLogs (
                Id TEXT PRIMARY KEY,
                TraceId TEXT NOT NULL DEFAULT '',
                SubKeyId TEXT NOT NULL,
                RequestSummary TEXT,
                ClassifiedType TEXT NOT NULL,
                SelectedProviderId TEXT NOT NULL,
                CandidatesJson TEXT,
                LatencyMs INTEGER,
                Success INTEGER NOT NULL DEFAULT 1,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_RoutingLogs_SubKeyId ON RoutingLogs(SubKeyId);
            CREATE INDEX IF NOT EXISTS IX_RoutingLogs_CreatedAt ON RoutingLogs(CreatedAt);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void EnsureTraceIdColumns(SqliteConnection conn)
    {
        EnsureColumnExists(conn, "RequestLogs", "TraceId", "TEXT NOT NULL DEFAULT ''");
        EnsureColumnExists(conn, "RoutingLogs", "TraceId", "TEXT NOT NULL DEFAULT ''");

        using var requestIndexCmd = conn.CreateCommand();
        requestIndexCmd.CommandText = "CREATE INDEX IF NOT EXISTS IX_RequestLogs_TraceId ON RequestLogs(TraceId)";
        requestIndexCmd.ExecuteNonQuery();

        using var routingIndexCmd = conn.CreateCommand();
        routingIndexCmd.CommandText = "CREATE INDEX IF NOT EXISTS IX_RoutingLogs_TraceId ON RoutingLogs(TraceId)";
        routingIndexCmd.ExecuteNonQuery();
    }

    private static void EnsureColumnExists(SqliteConnection conn, string tableName, string columnName, string definition)
    {
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = $"SELECT name FROM pragma_table_info('{tableName}')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = infoCmd.ExecuteReader())
            while (reader.Read()) existing.Add(reader.GetString(0));

        if (existing.Contains(columnName))
            return;

        using var alterCmd = conn.CreateCommand();
        alterCmd.CommandText = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {definition}";
        alterCmd.ExecuteNonQuery();
    }

    private static void EnsureRequestLogTelemetryColumns(SqliteConnection conn)
    {
        EnsureColumnExists(conn, "RequestLogs", "RetryCount", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(conn, "RequestLogs", "FallbackUsed", "INTEGER NOT NULL DEFAULT 0");
    }

    private static void EnsureCompressionLogsTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS CompressionLogs (
                Id TEXT PRIMARY KEY,
                SubKeyId TEXT NOT NULL,
                ProviderId TEXT NOT NULL,
                RequestedModel TEXT,
                ActualModel TEXT,
                Decision TEXT NOT NULL,
                WasCompressed INTEGER NOT NULL DEFAULT 0,
                IsStreaming INTEGER NOT NULL DEFAULT 0,
                ReferencesUsed INTEGER NOT NULL DEFAULT 0,
                OriginalEstimatedTokens INTEGER NOT NULL DEFAULT 0,
                CompressedEstimatedTokens INTEGER,
                ActualPromptTokens INTEGER,
                ActualCompletionTokens INTEGER,
                ActualTotalTokens INTEGER,
                EstimatedSavedTokens INTEGER,
                ActualSavedTokens INTEGER,
                EstimationDriftTokens INTEGER,
                DurationMs INTEGER NOT NULL DEFAULT 0,
                Success INTEGER NOT NULL DEFAULT 1,
                Status TEXT NOT NULL DEFAULT 'success',
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_CompressionLogs_SubKeyId ON CompressionLogs(SubKeyId);
            CREATE INDEX IF NOT EXISTS IX_CompressionLogs_ProviderId ON CompressionLogs(ProviderId);
            CREATE INDEX IF NOT EXISTS IX_CompressionLogs_CreatedAt ON CompressionLogs(CreatedAt);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void MigrateSubKeyIntelligentRouting(SqliteConnection conn)
    {
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = "SELECT name FROM pragma_table_info('SubKeys')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = infoCmd.ExecuteReader())
            while (r.Read()) existing.Add(r.GetString(0));
        if (existing.Contains("UseIntelligentRouting")) return;
        using var alter1 = conn.CreateCommand();
        alter1.CommandText = "ALTER TABLE SubKeys ADD COLUMN UseIntelligentRouting INTEGER NOT NULL DEFAULT 0";
        alter1.ExecuteNonQuery();
        using var alter2 = conn.CreateCommand();
        alter2.CommandText = "ALTER TABLE SubKeys ADD COLUMN RoutingStrategyRaw TEXT NOT NULL DEFAULT 'Balanced'";
        alter2.ExecuteNonQuery();
    }

    private static void MigrateProvidersCapabilities(SqliteConnection conn)
    {
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = "SELECT name FROM pragma_table_info('Providers')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = infoCmd.ExecuteReader())
            while (r.Read()) existing.Add(r.GetString(0));
        var columns = new (string Name, string Def)[]
        {
            ("CapabilitiesRaw", "TEXT NOT NULL DEFAULT ''"),
            ("ContextWindow", "INTEGER NOT NULL DEFAULT 0"),
            ("CostPer1MInput", "REAL NOT NULL DEFAULT 0"),
            ("CostPer1MOutput", "REAL NOT NULL DEFAULT 0"),
            ("SpeedScore", "INTEGER NOT NULL DEFAULT 50"),
            ("CodingScore", "INTEGER NOT NULL DEFAULT 50"),
            ("ReasoningScore", "INTEGER NOT NULL DEFAULT 50"),
            ("AnalysisScore", "INTEGER NOT NULL DEFAULT 50"),
            ("Weight", "INTEGER NOT NULL DEFAULT 1"),
            ("RpmLimit", "INTEGER NOT NULL DEFAULT 0")
        };
        foreach (var (name, def) in columns)
        {
            if (existing.Contains(name)) continue;
            using var alterCmd = conn.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE Providers ADD COLUMN {name} {def}";
            alterCmd.ExecuteNonQuery();
        }
        EnsureProviderModelsTable(conn);
    }

    private static void EnsureProviderModelsTable(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS ProviderModels (
                Id TEXT PRIMARY KEY,
                ProviderId TEXT NOT NULL,
                ModelName TEXT NOT NULL,
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                ContextWindow INTEGER NOT NULL DEFAULT 0,
                CostPer1MInput REAL NOT NULL DEFAULT 0,
                CostPer1MOutput REAL NOT NULL DEFAULT 0,
                SpeedScore INTEGER NOT NULL DEFAULT 50,
                CodingScore INTEGER NOT NULL DEFAULT 50,
                ReasoningScore INTEGER NOT NULL DEFAULT 50,
                AnalysisScore INTEGER NOT NULL DEFAULT 50,
                QualityScore INTEGER NOT NULL DEFAULT 50,
                CapabilitiesRaw TEXT NOT NULL DEFAULT '',
                Weight INTEGER NOT NULL DEFAULT 1,
                RpmLimit INTEGER NOT NULL DEFAULT 0,
                Priority INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL,
                FOREIGN KEY (ProviderId) REFERENCES Providers(Id) ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS IX_ProviderModels_ProviderId ON ProviderModels(ProviderId);
            CREATE INDEX IF NOT EXISTS IX_ProviderModels_ModelName ON ProviderModels(ModelName);
        ";
        cmd.ExecuteNonQuery();
    }

    private static void MigrateSubKeyProviderLimits(SqliteConnection conn)
    {
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = "SELECT name FROM pragma_table_info('SubKeys')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = infoCmd.ExecuteReader())
            while (r.Read()) existing.Add(r.GetString(0));
        if (existing.Contains("ProviderLimitsJson")) return;
        using var alterCmd = conn.CreateCommand();
        alterCmd.CommandText = "ALTER TABLE SubKeys ADD COLUMN ProviderLimitsJson TEXT NOT NULL DEFAULT ''";
        alterCmd.ExecuteNonQuery();
    }

    private static void MigrateSubKeysTokenColumns(SqliteConnection conn)
    {
        var columns = new[] { "DailyTokenQuota", "MonthlyTokenQuota", "DailyTokenUsage", "MonthlyTokenUsage", "UsageDay" };
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = "SELECT name FROM pragma_table_info('SubKeys')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = infoCmd.ExecuteReader())
            while (r.Read()) existing.Add(r.GetString(0));
        foreach (var col in columns)
        {
            if (existing.Contains(col)) continue;
            var def = col switch
            {
                "UsageDay" => "TEXT NOT NULL DEFAULT ''",
                _ => "INTEGER NOT NULL DEFAULT 0"
            };
            using var alterCmd = conn.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE SubKeys ADD COLUMN {col} {def}";
            alterCmd.ExecuteNonQuery();
        }
    }

    private static void EnsureUsageLogCacheMetadataColumns(SqliteConnection conn)
    {
        using var infoCmd = conn.CreateCommand();
        infoCmd.CommandText = "SELECT name FROM pragma_table_info('UsageLogs')";
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = infoCmd.ExecuteReader())
            while (r.Read()) existing.Add(r.GetString(0));

        var columns = new (string Name, string Def)[]
        {
            ("CacheSource", "TEXT NOT NULL DEFAULT ''"),
            ("CacheScope", "TEXT NOT NULL DEFAULT ''")
        };

        foreach (var (name, def) in columns)
        {
            if (existing.Contains(name)) continue;
            using var alterCmd = conn.CreateCommand();
            alterCmd.CommandText = $"ALTER TABLE UsageLogs ADD COLUMN {name} {def}";
            alterCmd.ExecuteNonQuery();
        }
    }

    public string ConnectionString => _connectionString;

    /// <summary>
    /// 当前实际使用的数据库文件路径（构造时确定，供备份等使用）。
    /// </summary>
    public string DatabasePath => _dbPath;

    /// <summary>
    /// 从 SQLite 引擎获取当前 main 数据库的绝对路径（PRAGMA database_list），最可靠。
    /// </summary>
    public string GetActualFilePath()
    {
        try
        {
            using var conn = new SqliteConnection(_connectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA database_list;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (name.Equals("main", StringComparison.OrdinalIgnoreCase))
                {
                    var file = reader.GetString(2);
                    if (!string.IsNullOrWhiteSpace(file))
                        return Path.GetFullPath(file);
                    break;
                }
            }
        }
        catch { /* ignore */ }
        return _dbPath;
    }
}
