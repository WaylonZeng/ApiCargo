using System.Reflection;
using ApiCargo.DTOs;
using ApiCargo.Models;
using ApiCargo.Services;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Tests;

public class ManagementServiceTests
{
    [Fact]
    public void UpdateGlobalSettings_UsesInjectedRuntimeConfigurators()
    {
        using var db = TestDatabase.Create();
        var settings = new SettingsService(db.Instance);
        var compression = new CompressionSettingsRepository(db.Instance);

        (bool enabled, int ttlMinutes)? cacheConfig = null;
        (bool enabled, int rpm, int inputTpm, int totalTpm)? rateLimitConfig = null;
        var service = new ManagementService(
            new ProviderRepository(db.Instance),
            new ProviderModelRepository(db.Instance),
            new SubKeyRepository(db.Instance),
            settings,
            new UsageLogRepository(db.Instance),
            compression,
            logger: null,
            configureSmartCache: (enabled, ttlMinutes) => cacheConfig = (enabled, ttlMinutes),
            configureTokenRateLimit: (enabled, rpm, inputTpm, totalTpm) => rateLimitConfig = (enabled, rpm, inputTpm, totalTpm));

        var updated = service.UpdateGlobalSettings(new GlobalSettingsDto
        {
            PromptCompressionThreshold = 4321,
            ResponseCacheEnabled = true,
            ResponseCacheTTL = 720,
            DefaultRoutingStrategy = "Balanced",
            ModelFallbackChain = "model-a,model-b",
            RoutingOverridesClientModel = true,
            RoutingWeightTaskFit = 2,
            RoutingWeightQuality = 3,
            RoutingWeightReliability = 1,
            RoutingWeightDelivery = 2,
            RoutingWeightCost = 1,
            RoutingWeightContext = 2,
            RoutingWeightLoad = 1,
            RoutingWeightRpm = 3,
            TokenRateLimitEnabled = true,
            TokenRateLimitRequestsPerMinute = 12,
            TokenRateLimitInputTokensPerMinute = 3456,
            TokenRateLimitTotalTokensPerMinute = 7890
        });

        Assert.True(updated);
        Assert.Equal((true, 12), cacheConfig);
        Assert.Equal((true, 12, 3456, 7890), rateLimitConfig);

        var saved = settings.Load();
        Assert.True(saved.CacheEnabled);
        Assert.Equal(12, saved.CacheTtlMinutes);
        Assert.True(saved.TokenRateLimitEnabled);
        Assert.Equal(12, saved.TokenRateLimitRequestsPerMinute);
        Assert.Equal(3456, saved.TokenRateLimitInputTokensPerMinute);
        Assert.Equal(7890, saved.TokenRateLimitTotalTokensPerMinute);

        var compressionSettings = compression.Get();
        Assert.Equal(4321, compressionSettings.Threshold);
    }

    [Fact]
    public void ResolveProbeModel_UsesInjectedModelRepository()
    {
        using var db = TestDatabase.Create();
        var providerRepo = new ProviderRepository(db.Instance);
        var modelRepo = new ProviderModelRepository(db.Instance);
        var service = new ManagementService(
            providerRepo,
            modelRepo,
            new SubKeyRepository(db.Instance),
            new SettingsService(db.Instance),
            new UsageLogRepository(db.Instance),
            new CompressionSettingsRepository(db.Instance),
            logger: null,
            configureSmartCache: (_, _) => { },
            configureTokenRateLimit: (_, _, _, _) => { });

        providerRepo.Save(new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ApiBase = "https://example.com",
            IsEnabled = true
        });
        modelRepo.Save(new ProviderModel
        {
            Id = "model-1",
            ProviderId = "provider-1",
            ModelName = "catalog-model",
            IsEnabled = true
        });

        var probeModel = (string)typeof(ManagementService)
            .GetMethod("ResolveProbeModel", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(service, [new Models.Provider
            {
                Id = "provider-1",
                ModelsRaw = "fallback-model"
            }])!;

        Assert.Equal("catalog-model", probeModel);
    }

    private sealed class TestDatabase : IDisposable
    {
        private readonly string _folderPath;

        private TestDatabase(string folderPath, DatabaseService instance)
        {
            _folderPath = folderPath;
            Instance = instance;
        }

        public DatabaseService Instance { get; }

        public static TestDatabase Create()
        {
            var folderPath = Path.Combine(Path.GetTempPath(), "ApiCargo.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folderPath);
            var databasePath = Path.Combine(folderPath, "test.db");
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString();

            var database = (DatabaseService)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(DatabaseService));
            SetField(database, "_dbPath", databasePath);
            SetField(database, "_connectionString", connectionString);
            typeof(DatabaseService)
                .GetMethod("EnsureSchema", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(database, null);

            return new TestDatabase(folderPath, database);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_folderPath, recursive: true);
            }
            catch
            {
            }
        }

        private static void SetField(DatabaseService instance, string fieldName, string value)
        {
            typeof(DatabaseService)
                .GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(instance, value);
        }
    }
}
