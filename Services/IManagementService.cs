using ApiCargo.DTOs;

namespace ApiCargo.Services;

/// <summary>
/// 管理 API 业务逻辑：Providers、SubKeys、全局设置、统计
/// </summary>
public interface IManagementService
{
    // Providers
    IReadOnlyList<ProviderDto> ListProviders();
    ProviderDto? GetProvider(string id);
    ProviderDto CreateProvider(ProviderDto dto);
    ProviderDto? UpdateProvider(string id, ProviderDto dto);
    bool DeleteProvider(string id);
    ProviderTestResultDto TestProvider(string id);

    // SubKeys (id 为 string/GUID)
    (IReadOnlyList<SubKeyDto> List, int Total) ListSubKeys(int skip = 0, int take = 50);
    SubKeyDto? GetSubKey(string id);
    SubKeyDto CreateSubKey(SubKeyDto dto);
    SubKeyDto? UpdateSubKey(string id, SubKeyDto dto);
    bool DeleteSubKey(string id);
    string? RegenerateSubKey(string id);

    // Global Settings
    GlobalSettingsDto GetGlobalSettings();
    bool UpdateGlobalSettings(GlobalSettingsDto dto);

    // Stats
    StatsOverviewDto GetStatsOverview(DateTime? from = null, DateTime? to = null);
    IReadOnlyList<DailyStatsItemDto> GetDailyStats(DateTime from, DateTime to);
    IReadOnlyList<SubKeyStatsItemDto> GetStatsBySubKey(DateTime from, DateTime to);
    IReadOnlyList<ProviderStatsItemDto> GetStatsByProvider(DateTime from, DateTime to);
}
