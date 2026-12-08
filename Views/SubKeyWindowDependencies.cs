using ApiCargo.Models;
using Microsoft.Extensions.DependencyInjection;

namespace ApiCargo.Views;

internal sealed class SubKeyWindowDependencies
{
    public required Func<IReadOnlyList<Provider>> GetAllProviders { get; init; }
    public required Func<string, SubKey?> GetSubKeyById { get; init; }
    public required Func<string, decimal, long, long, IReadOnlyList<string>, (string Key, SubKey Entity)> GenerateSubKey { get; init; }
    public required Action<SubKey> SaveSubKey { get; init; }

    internal static SubKeyWindowDependencies CreateRuntime()
    {
        if (App.RootServiceProvider is { } sp)
            return sp.GetRequiredService<SubKeyWindowDependencies>();

        return new()
        {
            GetAllProviders = () => App.ProviderRepo.GetAll(),
            GetSubKeyById = id => App.SubKeyRepo.GetById(id),
            GenerateSubKey = (name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders) =>
            {
                var key = App.SubKeyRepo.GenerateNewKey(name, monthlyQuota, dailyTokenQuota, monthlyTokenQuota, allowedProviders, out var entity);
                return (key, entity);
            },
            SaveSubKey = subKey => App.SubKeyRepo.Save(subKey)
        };
    }
}
