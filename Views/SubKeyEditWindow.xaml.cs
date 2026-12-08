using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ApiCargo.Models;
using ApiCargo.Resources;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo.Views;

public sealed class RoutingStrategyItem
{
    public string Value { get; }
    public string Display { get; }

    public RoutingStrategyItem(string value, string display)
    {
        Value = value;
        Display = display;
    }
}

public sealed class ProviderLimitEditItem : INotifyPropertyChanged
{
    public Provider Provider { get; }

    private string _monthlyUsdText = string.Empty;
    private string _dailyTokenText = string.Empty;
    private string _monthlyTokenText = string.Empty;

    public string MonthlyUsdText
    {
        get => _monthlyUsdText;
        set
        {
            _monthlyUsdText = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    public string DailyTokenText
    {
        get => _dailyTokenText;
        set
        {
            _dailyTokenText = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    public string MonthlyTokenText
    {
        get => _monthlyTokenText;
        set
        {
            _monthlyTokenText = value ?? string.Empty;
            OnPropertyChanged();
        }
    }

    public ProviderLimitEditItem(Provider provider, string monthlyUsd = "", string dailyToken = "", string monthlyToken = "")
    {
        Provider = provider;
        _monthlyUsdText = monthlyUsd ?? string.Empty;
        _dailyTokenText = dailyToken ?? string.Empty;
        _monthlyTokenText = monthlyToken ?? string.Empty;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public partial class SubKeyEditWindow : Window
{
    private readonly SubKeyWindowDependencies _deps;
    private readonly SubKey _subKey;
    private readonly ObservableCollection<Provider> _selectedProviders = new();
    private readonly ObservableCollection<Provider> _availableProviders = new();
    private readonly ObservableCollection<ProviderLimitEditItem> _limitItems = new();
    private IReadOnlyList<Provider> _allProviders = Array.Empty<Provider>();

    public SubKeyEditWindow(SubKey subKey) : this(subKey, SubKeyWindowDependencies.CreateRuntime())
    {
    }

    internal SubKeyEditWindow(SubKey subKey, SubKeyWindowDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        _subKey = subKey;

        ListSelected.ItemsSource = _selectedProviders;
        ListAvailable.ItemsSource = _availableProviders;
        ListLimits.ItemsSource = _limitItems;

        TxtName.TextChanged += (_, _) => RefreshSummary();
        TxtQuota.TextChanged += (_, _) => RefreshSummary();
        TxtDailyTokenQuota.TextChanged += (_, _) => RefreshSummary();
        TxtMonthlyTokenQuota.TextChanged += (_, _) => RefreshSummary();

        Loaded += (_, _) => LoadLatestSubKey();
    }

    private void LoadLatestSubKey()
    {
        var latest = _deps.GetSubKeyById(_subKey.Id);
        if (latest != null)
        {
            _subKey.Name = latest.Name;
            _subKey.KeyPrefix = latest.KeyPrefix;
            _subKey.AllowedProvidersRaw = latest.AllowedProvidersRaw;
            _subKey.ProviderLimitsJson = latest.ProviderLimitsJson;
            _subKey.MonthlyQuota = latest.MonthlyQuota;
            _subKey.MonthlyUsage = latest.MonthlyUsage;
            _subKey.IsActive = latest.IsActive;
            _subKey.CreatedAt = latest.CreatedAt;
            _subKey.UsageMonth = latest.UsageMonth;
            _subKey.DailyTokenQuota = latest.DailyTokenQuota;
            _subKey.MonthlyTokenQuota = latest.MonthlyTokenQuota;
            _subKey.DailyTokenUsage = latest.DailyTokenUsage;
            _subKey.MonthlyTokenUsage = latest.MonthlyTokenUsage;
            _subKey.UsageDay = latest.UsageDay;
            _subKey.UseIntelligentRouting = latest.UseIntelligentRouting;
            _subKey.RoutingStrategyRaw = latest.RoutingStrategyRaw;
        }

        TxtName.Text = _subKey.Name;
        TxtQuota.Text = _subKey.MonthlyQuota > 0 ? _subKey.MonthlyQuota.ToString("F2") : string.Empty;
        TxtDailyTokenQuota.Text = _subKey.DailyTokenQuota > 0 ? _subKey.DailyTokenQuota.ToString() : string.Empty;
        TxtMonthlyTokenQuota.Text = _subKey.MonthlyTokenQuota > 0 ? _subKey.MonthlyTokenQuota.ToString() : string.Empty;
        ChkUseIntelligentRouting.IsChecked = _subKey.UseIntelligentRouting;

        var strategyItems = new[]
        {
            new RoutingStrategyItem("Balanced", LocalizedStrings.Instance.RoutingStrategyBalanced),
            new RoutingStrategyItem("CostFirst", LocalizedStrings.Instance.RoutingStrategyCostFirst),
            new RoutingStrategyItem("QualityFirst", LocalizedStrings.Instance.RoutingStrategyQualityFirst),
            new RoutingStrategyItem("SpeedFirst", LocalizedStrings.Instance.RoutingStrategySpeedFirst),
            new RoutingStrategyItem("Value", LocalizedStrings.Instance.RoutingStrategyValue),
            new RoutingStrategyItem("BestMatch", LocalizedStrings.Instance.RoutingStrategyBestMatch),
            new RoutingStrategyItem("Shuffle", LocalizedStrings.Instance.RoutingStrategyShuffle),
            new RoutingStrategyItem("LeastBusy", LocalizedStrings.Instance.RoutingStrategyLeastBusy),
            new RoutingStrategyItem("RateLimitAware", LocalizedStrings.Instance.RoutingStrategyRateLimitAware)
        };
        CmbRoutingStrategy.DisplayMemberPath = "Display";
        CmbRoutingStrategy.SelectedValuePath = "Value";
        CmbRoutingStrategy.ItemsSource = strategyItems;
        var strategy = string.IsNullOrWhiteSpace(_subKey.RoutingStrategyRaw) ? "Balanced" : _subKey.RoutingStrategyRaw.Trim();
        CmbRoutingStrategy.SelectedItem = strategyItems.FirstOrDefault(item =>
            string.Equals(item.Value, strategy, StringComparison.OrdinalIgnoreCase)) ?? strategyItems[0];

        _allProviders = _deps.GetAllProviders().ToList();
        var allowedProviders = _subKey.AllowedProviders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var limitDict = ParseProviderLimitsJson(_subKey.ProviderLimitsJson);

        _selectedProviders.Clear();
        _limitItems.Clear();
        foreach (var provider in _allProviders.Where(provider => allowedProviders.Contains(provider.Id)))
        {
            _selectedProviders.Add(provider);
            var (monthlyUsd, dailyToken, monthlyToken) = limitDict.TryGetValue(provider.Id, out var tuple) ? tuple : ("", "", "");
            _limitItems.Add(new ProviderLimitEditItem(provider, monthlyUsd, dailyToken, monthlyToken));
        }

        RefreshProviderLists();
        UpdateRoutingState();
        RefreshSummary();
    }

    private static Dictionary<string, (string monthlyUsd, string dailyToken, string monthlyToken)> ParseProviderLimitsJson(string json)
    {
        var dict = new Dictionary<string, (string, string, string)>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return dict;

        try
        {
            var obj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            if (obj == null) return dict;

            foreach (var kv in obj)
            {
                var element = kv.Value;
                var monthlyUsd = element.TryGetProperty("monthlyUsd", out var monthlyUsdEl) && monthlyUsdEl.TryGetDecimal(out var monthlyUsdValue) && monthlyUsdValue > 0
                    ? monthlyUsdValue.ToString("F2")
                    : string.Empty;
                var dailyToken = element.TryGetProperty("dailyToken", out var dailyTokenEl) && dailyTokenEl.TryGetInt64(out var dailyTokenValue) && dailyTokenValue > 0
                    ? dailyTokenValue.ToString()
                    : string.Empty;
                var monthlyToken = element.TryGetProperty("monthlyToken", out var monthlyTokenEl) && monthlyTokenEl.TryGetInt64(out var monthlyTokenValue) && monthlyTokenValue > 0
                    ? monthlyTokenValue.ToString()
                    : string.Empty;
                dict[kv.Key] = (monthlyUsd, dailyToken, monthlyToken);
            }
        }
        catch
        {
            return dict;
        }

        return dict;
    }

    private void RefreshProviderLists()
    {
        var selectedIds = _selectedProviders.Select(provider => provider.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        _availableProviders.Clear();
        foreach (var provider in _allProviders.Where(provider => !selectedIds.Contains(provider.Id)))
            _availableProviders.Add(provider);

        TxtSelectedProviderCount.Text = string.Format(
            LocalizedStrings.Instance.SelectedProviderCountFormat,
            _selectedProviders.Count,
            _allProviders.Count);

        TxtNoSelectedProviders.Visibility = _selectedProviders.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtNoProviderLimits.Visibility = _limitItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_availableProviders.Count > 0 && ListAvailable.SelectedIndex < 0)
            ListAvailable.SelectedIndex = 0;

        RefreshSummary();
    }

    private void RefreshSummary()
    {
        var l = LocalizedStrings.Instance;
        var displayName = string.IsNullOrWhiteSpace(TxtName.Text) ? _subKey.Name : TxtName.Text.Trim();
        TxtSummaryName.Text = string.IsNullOrWhiteSpace(displayName) ? l.EditSubKey : displayName;
        TxtSummaryKeyPrefix.Text = _subKey.KeyPrefix;
        TxtSummaryMeta.Text = l.SubKeyCreatedAtLabel + ": " + _subKey.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

        TxtSummaryUsage.Text = BuildQuotaSummary(
            _subKey.MonthlyUsage.ToString("F2"),
            TxtQuota.Text?.Trim(),
            "$");
        TxtSummaryTokens.Text = "Today " + FormatToken(_subKey.DailyTokenUsage)
            + " | Month " + FormatToken(_subKey.MonthlyTokenUsage);
        TxtSummaryProviders.Text = _selectedProviders.Count > 0
            ? string.Join(", ", _selectedProviders.Select(provider => provider.Name))
            : "--";

        TxtSummaryStatus.Text = BuildStatusText();
        SummaryStatusBadge.Background = _subKey.IsActive
            ? (HasProblem() ? GetBrush("ErrorBrush") : GetBrush("SuccessBrush"))
            : GetBrush("SecondaryTextBrush");
    }

    private string BuildStatusText()
    {
        if (!_subKey.IsActive) return LocalizedStrings.Instance.StatusDisabled;
        return HasProblem() ? LocalizedStrings.Instance.OverQuota : LocalizedStrings.Instance.StatusNormal;
    }

    private bool HasProblem()
    {
        return (_subKey.MonthlyQuota > 0 && _subKey.MonthlyUsage >= _subKey.MonthlyQuota)
            || (_subKey.DailyTokenQuota > 0 && _subKey.DailyTokenUsage >= _subKey.DailyTokenQuota)
            || (_subKey.MonthlyTokenQuota > 0 && _subKey.MonthlyTokenUsage >= _subKey.MonthlyTokenQuota);
    }

    private void UpdateRoutingState()
    {
        var enabled = ChkUseIntelligentRouting.IsChecked == true;
        CmbRoutingStrategy.IsEnabled = enabled;
        TxtRoutingHint.Text = enabled
            ? LocalizedStrings.Instance.SubKeyRoutingSmart + " · " + ((CmbRoutingStrategy.SelectedItem as RoutingStrategyItem)?.Display ?? "Balanced")
            : LocalizedStrings.Instance.RoutingStrategyHint;
        RefreshSummary();
    }

    private SolidColorBrush GetBrush(string key) => (SolidColorBrush)FindResource(key);

    private void ChkUseIntelligentRouting_OnChanged(object sender, RoutedEventArgs e) => UpdateRoutingState();

    private void CmbRoutingStrategy_OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateRoutingState();

    private void BtnAddProviders_OnClick(object sender, RoutedEventArgs e)
    {
        var providersToAdd = ListAvailable.SelectedItems.Cast<Provider>().ToList();
        if (providersToAdd.Count == 0 && ListAvailable.SelectedItem is Provider singleProvider)
            providersToAdd.Add(singleProvider);

        foreach (var provider in providersToAdd)
        {
            if (_selectedProviders.Any(item => string.Equals(item.Id, provider.Id, StringComparison.OrdinalIgnoreCase)))
                continue;

            _selectedProviders.Add(provider);
            _limitItems.Add(new ProviderLimitEditItem(provider));
        }

        RefreshProviderLists();
    }

    private void BtnRemoveProvider_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not Provider provider) return;

        _selectedProviders.Remove(provider);
        var limitItem = _limitItems.FirstOrDefault(item => string.Equals(item.Provider.Id, provider.Id, StringComparison.OrdinalIgnoreCase));
        if (limitItem != null)
            _limitItems.Remove(limitItem);

        RefreshProviderLists();
    }

    private void BtnSave_OnClick(object sender, RoutedEventArgs e)
    {
        var name = (TxtName.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterName, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TryParseOptionalDecimal(TxtQuota.Text, out var monthlyQuota)
            || !TryParseOptionalLong(TxtDailyTokenQuota.Text, out var dailyTokenQuota)
            || !TryParseOptionalLong(TxtMonthlyTokenQuota.Text, out var monthlyTokenQuota))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterQuota, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_selectedProviders.Count == 0)
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseSelectPlatform, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!TryBuildProviderLimitsJson(out var providerLimitsJson))
            return;

        var toSave = _deps.GetSubKeyById(_subKey.Id);
        if (toSave == null)
        {
            MessageBox.Show(LocalizedStrings.Instance.Error + ": sub key not found", LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        toSave.Name = name;
        toSave.MonthlyQuota = monthlyQuota;
        toSave.DailyTokenQuota = dailyTokenQuota;
        toSave.MonthlyTokenQuota = monthlyTokenQuota;
        toSave.AllowedProvidersRaw = string.Join(",", _selectedProviders.Select(provider => provider.Id));
        toSave.ProviderLimitsJson = providerLimitsJson;
        toSave.UseIntelligentRouting = ChkUseIntelligentRouting.IsChecked == true;
        toSave.RoutingStrategyRaw = (CmbRoutingStrategy.SelectedItem as RoutingStrategyItem)?.Value ?? "Balanced";

        try
        {
            _deps.SaveSubKey(toSave);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.Error + ": " + ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        DialogResult = true;
        Close();
    }

    private bool TryBuildProviderLimitsJson(out string json)
    {
        var limitObject = new Dictionary<string, object>();

        foreach (var item in _limitItems)
        {
            if (!TryParseProviderDecimal(item.Provider.Name, LocalizedStrings.Instance.PerProviderColMonthlyUsd, item.MonthlyUsdText, out var monthlyUsd)
                || !TryParseProviderLong(item.Provider.Name, LocalizedStrings.Instance.PerProviderColDailyToken, item.DailyTokenText, out var dailyToken)
                || !TryParseProviderLong(item.Provider.Name, LocalizedStrings.Instance.PerProviderColMonthlyToken, item.MonthlyTokenText, out var monthlyToken))
            {
                json = string.Empty;
                return false;
            }

            if (monthlyUsd > 0 || dailyToken > 0 || monthlyToken > 0)
            {
                limitObject[item.Provider.Id] = new Dictionary<string, object>
                {
                    ["monthlyUsd"] = monthlyUsd,
                    ["dailyToken"] = dailyToken,
                    ["monthlyToken"] = monthlyToken
                };
            }
        }

        json = limitObject.Count > 0 ? JsonSerializer.Serialize(limitObject) : string.Empty;
        return true;
    }

    private bool TryParseOptionalDecimal(string? text, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return decimal.TryParse(text.Trim(), out value) && value >= 0;
    }

    private bool TryParseOptionalLong(string? text, out long value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return long.TryParse(text.Trim(), out value) && value >= 0;
    }

    private bool TryParseProviderDecimal(string providerName, string fieldName, string? text, out decimal value)
    {
        if (TryParseOptionalDecimal(text, out value))
            return true;

        MessageBox.Show($"{providerName} / {fieldName} 请输入大于等于 0 的数字", LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private bool TryParseProviderLong(string providerName, string fieldName, string? text, out long value)
    {
        if (TryParseOptionalLong(text, out value))
            return true;

        MessageBox.Show($"{providerName} / {fieldName} 请输入大于等于 0 的整数", LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private static string BuildQuotaSummary(string usage, string? quotaText, string prefix)
    {
        var quota = string.IsNullOrWhiteSpace(quotaText)
            ? LocalizedStrings.Instance.NoLimit
            : prefix + quotaText.Trim();
        return prefix + usage + " / " + quota;
    }

    private static string FormatToken(long value)
    {
        if (value >= 1_000_000) return (value / 1_000_000.0).ToString("F1") + "M";
        if (value >= 1_000) return (value / 1_000.0).ToString("F1") + "k";
        return value.ToString();
    }

    private void BtnResetUsage_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(LocalizedStrings.Instance.ConfirmResetUsage, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var toSave = _deps.GetSubKeyById(_subKey.Id) ?? _subKey;
        var now = DateTime.Now;
        toSave.MonthlyUsage = 0;
        toSave.MonthlyTokenUsage = 0;
        toSave.DailyTokenUsage = 0;
        toSave.UsageMonth = now.ToString("yyyy-MM");
        toSave.UsageDay = now.ToString("yyyy-MM-dd");
        _deps.SaveSubKey(toSave);

        _subKey.MonthlyUsage = 0;
        _subKey.MonthlyTokenUsage = 0;
        _subKey.DailyTokenUsage = 0;
        _subKey.UsageMonth = toSave.UsageMonth;
        _subKey.UsageDay = toSave.UsageDay;

        RefreshSummary();
        MessageBox.Show(LocalizedStrings.Instance.UsageResetDone, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
