using System.Net.Http.Headers;
using System.Text.Json;
using ApiCargo.Helpers;
using ApiCargo.Models;
using System.Net.Http;

namespace ApiCargo.Services;

public class ProviderCatalogRefreshService
{
    private readonly Func<IReadOnlyList<Provider>> _getProviders;
    private readonly Action<Provider> _saveProvider;
    private readonly Action<Provider, bool, bool> _ensureCatalog;
    private readonly Func<Provider, string> _decryptApiKey;
    private readonly Func<AppSettings> _loadSettings;
    private readonly Func<string, string, CancellationToken, Task<IReadOnlyList<string>>> _fetchModelsAsync;

    public ProviderCatalogRefreshService(
        ProviderRepository providerRepo,
        ProviderModelRepository modelRepo,
        SettingsService settingsService)
        : this(
            getProviders: providerRepo.GetAll,
            saveProvider: providerRepo.Save,
            ensureCatalog: (provider, pruneMissing, onlyWhenEmpty) =>
                modelRepo.EnsureCatalogFromModelsRaw(provider, pruneMissing, onlyWhenEmpty),
            decryptApiKey: providerRepo.DecryptApiKey,
            loadSettings: settingsService.Load,
            fetchModelsAsync: FetchModelsAsync)
    {
    }

    internal ProviderCatalogRefreshService(
        Func<IReadOnlyList<Provider>> getProviders,
        Action<Provider> saveProvider,
        Action<Provider, bool, bool> ensureCatalog,
        Func<Provider, string> decryptApiKey,
        Func<AppSettings> loadSettings,
        Func<string, string, CancellationToken, Task<IReadOnlyList<string>>> fetchModelsAsync)
    {
        _getProviders = getProviders;
        _saveProvider = saveProvider;
        _ensureCatalog = ensureCatalog;
        _decryptApiKey = decryptApiKey;
        _loadSettings = loadSettings;
        _fetchModelsAsync = fetchModelsAsync;
    }

    public Task RefreshNowAsync(CancellationToken cancellationToken = default)
        => RefreshCoreAsync(cancellationToken, ignoreSettingsSwitch: true);

    public Task RefreshOnceAsync(CancellationToken cancellationToken = default)
        => RefreshCoreAsync(cancellationToken, ignoreSettingsSwitch: false);

    private async Task RefreshCoreAsync(CancellationToken cancellationToken, bool ignoreSettingsSwitch)
    {
        var settings = _loadSettings();
        if (!ignoreSettingsSwitch && !settings.AutoRefreshProviderModels)
            return;

        var providers = _getProviders();
        foreach (var provider in providers.Where(ShouldRefresh))
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var apiKey = _decryptApiKey(provider);
            if (string.IsNullOrWhiteSpace(apiKey))
                continue;

            IReadOnlyList<string> models;
            try
            {
                models = await _fetchModelsAsync(provider.ApiBase, apiKey, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("ModelCatalogRefresh", $"Provider={provider.Name} fetch failed: {ex.Message}");
                continue;
            }

            if (models.Count == 0)
                continue;

            var normalized = string.Join(", ", models);
            if (string.Equals(provider.ModelsRaw?.Trim(), normalized, StringComparison.Ordinal))
                continue;

            provider.ModelsRaw = normalized;
            _saveProvider(provider);
            _ensureCatalog(provider, true, false);
            DiagnosticLog.Write("ModelCatalogRefresh", $"Provider={provider.Name} refreshed {models.Count} models.");
        }
    }

    private static bool ShouldRefresh(Provider provider)
        => provider.IsEnabled && !string.IsNullOrWhiteSpace(provider.ApiBase);

    private static async Task<IReadOnlyList<string>> FetchModelsAsync(string apiBase, string apiKey, CancellationToken cancellationToken)
    {
        var baseUrl = (apiBase ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            return [];

        var candidates = BuildModelUrls(baseUrl);
        foreach (var url in candidates)
        {
            var list = await TryFetchFromUrlAsync(url, apiKey, cancellationToken).ConfigureAwait(false);
            if (list.Count > 0)
                return list;
        }

        return [];
    }

    private static async Task<IReadOnlyList<string>> TryFetchFromUrlAsync(string url, string apiKey, CancellationToken cancellationToken)
    {
        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return [];

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<string>();
        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idElement))
                continue;
            var id = idElement.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(id))
                continue;
            list.Add(id);
        }

        return list
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<string> BuildModelUrls(string baseUrl)
    {
        var urls = new List<string>();

        void Add(string path)
        {
            var url = baseUrl.TrimEnd('/') + "/" + path.TrimStart('/');
            if (!urls.Contains(url, StringComparer.OrdinalIgnoreCase))
                urls.Add(url);
        }

        if (baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ||
            baseUrl.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase) ||
            baseUrl.EndsWith("/v4", StringComparison.OrdinalIgnoreCase))
        {
            Add("models");
        }
        else
        {
            Add("v1/models");
            Add("models");
        }

        return urls;
    }
}
