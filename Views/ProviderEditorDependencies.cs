using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class ProviderEditorDependencies
{
    public required Func<bool> ShouldSkipSslCertificateValidation { get; init; }
    public required Func<Provider, string> DecryptApiKey { get; init; }
    public required Func<string, IReadOnlyList<ProviderModel>> GetModelsByProviderId { get; init; }
    public required Action<ProviderModel> SaveModel { get; init; }
    public required Action<string> DeleteModelsByProviderId { get; init; }
    public required Action<string> DeleteProvider { get; init; }
    public required Func<string, string> NormalizeModelsRaw { get; init; }
    public required Action<Provider> SaveProvider { get; init; }
    public required Action<Provider, bool> EnsureCatalogFromModelsRaw { get; init; }
    public required Func<int> GetProviderCount { get; init; }
    public required Action<string> DeleteModel { get; init; }
    public required Func<Provider, ProviderModelsEditWindow> CreateProviderModelsEditWindow { get; init; }

    internal static ProviderEditorDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<ProviderEditorDependencies>();

        return new()
        {
            ShouldSkipSslCertificateValidation = () => App.SettingsService.Load().SkipSslCertificateValidation,
            DecryptApiKey = provider => App.ProviderRepo.DecryptApiKey(provider),
            GetModelsByProviderId = providerId => App.ModelRepo.GetByProviderId(providerId),
            SaveModel = model => App.ModelRepo.Save(model),
            DeleteModelsByProviderId = providerId => App.ModelRepo.DeleteByProviderId(providerId),
            DeleteProvider = providerId => App.ProviderRepo.Delete(providerId),
            NormalizeModelsRaw = modelsRaw => App.ModelRepo.NormalizeModelsRaw(modelsRaw),
            SaveProvider = provider => App.ProviderRepo.Save(provider),
            EnsureCatalogFromModelsRaw = (provider, pruneMissing) => App.ModelRepo.EnsureCatalogFromModelsRaw(provider, pruneMissing),
            GetProviderCount = () => App.ProviderRepo.GetAll().Count,
            DeleteModel = modelId => App.ModelRepo.Delete(modelId),
            CreateProviderModelsEditWindow = provider => new ProviderModelsEditWindow(provider, CreateRuntime())
        };
    }
}
