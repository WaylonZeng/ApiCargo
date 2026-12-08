using ApiCargo.Models;

namespace ApiCargo.Views;

internal static class ProviderModelsEditWindowLogic
{
    internal static List<string> GetRemovedModelIds(
        IReadOnlyList<ProviderModel> originalModels,
        IReadOnlyList<ProviderModel> currentModels)
    {
        var currentIds = currentModels.Select(model => model.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return originalModels
            .Where(model => !currentIds.Contains(model.Id))
            .Select(model => model.Id)
            .ToList();
    }
}
