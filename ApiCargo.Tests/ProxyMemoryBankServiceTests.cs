using System.Reflection;
using System.IO.Compression;
using System.Text;
using ApiCargo.Models;
using ApiCargo.Services;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Tests;

public class ProxyMemoryBankServiceTests
{
    [Fact]
    public void ResolveEmbeddingBinding_UsesInjectedRepositories_WhenConfiguredByModelId()
    {
        using var db = TestDatabase.Create();
        var providers = new ProviderRepository(db.Instance);
        var models = new ProviderModelRepository(db.Instance);

        providers.Save(new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ApiBase = "https://example.com",
            IsEnabled = true
        });
        models.Save(new ProviderModel
        {
            Id = "model-1",
            ProviderId = "provider-1",
            ModelName = "embed-model",
            IsEnabled = true
        });

        var service = new ProxyMemoryBankService(
            new ProxyMemoryBankRepository(db.Instance),
            providers,
            models,
            new MemoryBankSidecarStatsRepository(db.Instance),
            new SubKeyRepository(db.Instance));

        var result = InvokeBindingResolver(service, "ResolveEmbeddingBinding", new AppSettings
        {
            MemoryBankEmbeddingProviderModelId = "model-1"
        });

        Assert.Equal("provider-1", result.Provider?.Id);
        Assert.Equal("model-1", result.Model?.Id);
    }

    [Fact]
    public void ResolveDispatcherBinding_UsesInjectedRepositories_WhenConfiguredByProviderAndModelName()
    {
        using var db = TestDatabase.Create();
        var providers = new ProviderRepository(db.Instance);
        var models = new ProviderModelRepository(db.Instance);

        providers.Save(new Provider
        {
            Id = "provider-2",
            Name = "Provider Two",
            ApiBase = "https://example.net",
            IsEnabled = true
        });
        models.Save(new ProviderModel
        {
            Id = "model-2",
            ProviderId = "provider-2",
            ModelName = "dispatch-model",
            IsEnabled = true
        });

        var service = new ProxyMemoryBankService(
            new ProxyMemoryBankRepository(db.Instance),
            providers,
            models,
            new MemoryBankSidecarStatsRepository(db.Instance),
            new SubKeyRepository(db.Instance));

        var result = InvokeBindingResolver(service, "ResolveDispatcherBinding", new AppSettings
        {
            MemoryBankDispatcherProviderId = "provider-2",
            MemoryBankDispatcherModel = "dispatch-model"
        });

        Assert.Equal("provider-2", result.Provider?.Id);
        Assert.Equal("model-2", result.Model?.Id);
    }

    [Fact]
    public async Task BuildInjectionBlockAsync_UsesInjectedEmbeddingStatsRecorder()
    {
        using var db = TestDatabase.Create();
        var repo = new ProxyMemoryBankRepository(db.Instance);
        var providers = new ProviderRepository(db.Instance);
        var models = new ProviderModelRepository(db.Instance);

        providers.Save(new Provider
        {
            Id = "provider-1",
            Name = "Provider One",
            ApiBase = "https://example.com",
            IsEnabled = true
        });
        models.Save(new ProviderModel
        {
            Id = "model-1",
            ProviderId = "provider-1",
            ModelName = "embed-model",
            IsEnabled = true
        });
        repo.Insert(
            "entry-1",
            "subkey-1",
            ProxyMemoryBankService.ZoneGeneric,
            "2026-03-26",
            DateTime.UtcNow.ToString("O"),
            "model-a",
            "trace-1",
            Compress("记忆片段A"),
            5,
            "记忆,片段",
            null);

        var embeddingTokens = 0;
        var service = new ProxyMemoryBankService(
            repo,
            providers,
            models,
            (_, _, _, _, _) => Task.FromResult(new MemoryBankEmbedResult([0.1f, 0.2f], 123)),
            (_, _, _, _, _, _) => Task.FromResult(new MemoryBankChatResult(null, 0, 0)),
            promptTokens => embeddingTokens += promptTokens,
            (_, _) => { },
            () => 1);

        var result = await InvokePrivateTaskAsync<string>(
            service,
            "BuildInjectionBlockAsync",
            "subkey-1",
            ProxyMemoryBankService.ZoneGeneric,
            "最新问题",
            new AppSettings
            {
                MemoryBankVectorEnabled = true,
                MemoryBankRetrievalMode = "Vector",
                MemoryBankEmbeddingProviderModelId = "model-1",
                MemoryBankRetrievalPoolSize = 10,
                MemoryBankMaxSnippetChars = 1000,
                MemoryBankInjectionMaxEntries = 5,
                MemoryBankMaxInjectionChars = 2000
            },
            CancellationToken.None);

        Assert.Contains("记忆片段A", result, StringComparison.Ordinal);
        Assert.Equal(123, embeddingTokens);
    }

    [Fact]
    public async Task MaybeDispatcherReorderAsync_UsesInjectedDispatcherStatsRecorder()
    {
        using var db = TestDatabase.Create();
        var repo = new ProxyMemoryBankRepository(db.Instance);
        var providers = new ProviderRepository(db.Instance);
        var models = new ProviderModelRepository(db.Instance);

        providers.Save(new Provider
        {
            Id = "provider-2",
            Name = "Provider Two",
            ApiBase = "https://example.net",
            IsEnabled = true
        });
        models.Save(new ProviderModel
        {
            Id = "model-2",
            ProviderId = "provider-2",
            ModelName = "dispatch-model",
            IsEnabled = true
        });

        var dispatcherStats = (prompt: 0, completion: 0);
        var service = new ProxyMemoryBankService(
            repo,
            providers,
            models,
            (_, _, _, _, _) => Task.FromResult(new MemoryBankEmbedResult(null, 0)),
            (_, _, _, _, _, _) => Task.FromResult(new MemoryBankChatResult("{\"pick\":[0]}", 11, 7)),
            _ => { },
            (promptTokens, completionTokens) => dispatcherStats = (promptTokens, completionTokens),
            () => 1);

        var reordered = await InvokePrivateTaskAsync<IReadOnlyList<MemoryBankPoolEntry>>(
            service,
            "MaybeDispatcherReorderAsync",
            (IReadOnlyList<MemoryBankPoolEntry>)
            [
                new MemoryBankPoolEntry { Id = "entry-1", PlainText = "记忆片段A", PoolIndex = 0 }
            ],
            "最新问题",
            new AppSettings
            {
                MemoryBankDispatcherEnabled = true,
                MemoryBankDispatcherProviderModelId = "model-2",
                MemoryBankDispatcherMaxTokens = 200
            },
            CancellationToken.None);

        Assert.Single(reordered);
        Assert.Equal((11, 7), dispatcherStats);
    }

    [Fact]
    public void NeedsMultiUserRiskAcknowledgement_UsesInjectedSubKeyCount()
    {
        var service = new ProxyMemoryBankService(
            Stub<ProxyMemoryBankRepository>(),
            Stub<ProviderRepository>(),
            Stub<ProviderModelRepository>(),
            (_, _, _, _, _) => Task.FromResult(new MemoryBankEmbedResult(null, 0)),
            (_, _, _, _, _, _) => Task.FromResult(new MemoryBankChatResult(null, 0, 0)),
            _ => { },
            (_, _) => { },
            () => 2);

        var pending = service.NeedsMultiUserRiskAcknowledgement(new AppSettings
        {
            MemoryBankEnabled = true,
            MemoryBankMultiUserRiskAccepted = false
        });

        Assert.True(pending);
    }

    private static (Provider? Provider, ProviderModel? Model) InvokeBindingResolver(
        ProxyMemoryBankService service,
        string methodName,
        AppSettings settings)
    {
        return ((Provider? Provider, ProviderModel? Model))typeof(ProxyMemoryBankService)
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(service, [settings])!;
    }

    private static async Task<T> InvokePrivateTaskAsync<T>(object target, string methodName, params object?[] args)
    {
        var task = (Task)target.GetType()
            .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(target, args)!;
        await task.ConfigureAwait(false);
        return (T)task.GetType().GetProperty("Result")!.GetValue(task)!;
    }

    private static byte[] Compress(string text)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        using (var writer = new StreamWriter(gzip, Encoding.UTF8))
        {
            writer.Write(text);
        }

        return output.ToArray();
    }

    private static T Stub<T>() where T : class
    {
        return (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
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
