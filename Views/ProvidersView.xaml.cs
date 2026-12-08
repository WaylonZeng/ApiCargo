using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using ApiCargo.Helpers;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;
using MessageBox = System.Windows.MessageBox;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Clipboard = System.Windows.Clipboard;

namespace ApiCargo.Views;

public partial class ProvidersView : System.Windows.Controls.UserControl, ApiCargo.IRefreshablePage
{
    private readonly ProvidersViewDependencies _deps;
    private readonly ObservableCollection<ProviderRow> _rows = new();
    private readonly ObservableCollection<Provider> _prioritySource = new();
    private int _refreshVersion;
    private bool _isLoadedOnce;

    public ProvidersView() : this(ProvidersViewDependencies.CreateRuntime())
    {
    }

    internal ProvidersView(ProvidersViewDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        ProvidersList.ItemsSource = _rows;
        PriorityList.ItemsSource = _prioritySource;
        TxtEndpoint.Text = "http://localhost:--/v1";
        Loaded += ProvidersView_Loaded;
        _deps.AddLockStateChanged(OnLockStateChanged);
        Unloaded += (_, _) => _deps.RemoveLockStateChanged(OnLockStateChanged);
    }

    private void ProvidersView_Loaded(object sender, RoutedEventArgs e)
    {
        if (_isLoadedOnce) return;
        _isLoadedOnce = true;
        ApplyViewState();
        _ = RefreshAsync();
    }

    private void OnLockStateChanged(object? sender, EventArgs e) => Dispatcher.Invoke(UpdateLockedState);

    private void UpdateLockedState()
    {
        var canEdit = !_deps.IsLocked();
        if (BtnAdd != null) BtnAdd.IsEnabled = canEdit;
        if (ChkAutoFailover != null) ChkAutoFailover.IsEnabled = canEdit;
        if (ChkTimeoutRetry != null) ChkTimeoutRetry.IsEnabled = canEdit;
        if (ChkTimeoutEnabled != null) ChkTimeoutEnabled.IsEnabled = canEdit;
        if (ChkLoadBalance != null) ChkLoadBalance.IsEnabled = canEdit;
        if (ChkStableRouting != null) ChkStableRouting.IsEnabled = canEdit;
        if (ChkSimpleRouting != null) ChkSimpleRouting.IsEnabled = canEdit;
        if (ChkRoutingOverridesClientModel != null) ChkRoutingOverridesClientModel.IsEnabled = canEdit;
        if (ChkUsePriorityWithRouting != null) ChkUsePriorityWithRouting.IsEnabled = canEdit;
        if (BtnPriorityUp != null) BtnPriorityUp.IsEnabled = canEdit;
        if (BtnPriorityDown != null) BtnPriorityDown.IsEnabled = canEdit;
    }

    private void LoadRoutingSettings()
    {
        var s = _deps.LoadSettings();
        ChkAutoFailover.IsChecked = s.AutoFailover;
        ChkTimeoutRetry.IsChecked = s.TimeoutRetry;
        ChkTimeoutRetry.Content = string.Format(LocalizedStrings.Instance.TimeoutRetryFormat, s.TimeoutSeconds);
        ChkTimeoutEnabled.IsChecked = s.TimeoutEnabled;
        ChkLoadBalance.IsChecked = s.LoadBalance;
        ChkStableRouting.IsChecked = s.StableRouting;
        ChkSimpleRouting.IsChecked = s.SimpleRouting;
        ChkRoutingOverridesClientModel.IsChecked = s.RoutingOverridesClientModel;
        ChkUsePriorityWithRouting.IsChecked = s.UsePriorityWithRouting;
    }

    private void ApplyViewState()
    {
        LoadRoutingSettings();
        TxtEndpoint.Text = $"http://localhost:{_deps.LoadSettings().Port}/v1";
        var advancedVisibility = RetailUiPolicy.AdvancedDiagnosticsEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (CardProviderHealth != null) CardProviderHealth.Visibility = advancedVisibility;
        if (CardRoutingControls != null) CardRoutingControls.Visibility = advancedVisibility;
        if (CardPriorityControls != null) CardPriorityControls.Visibility = advancedVisibility;
        UpdateLockedState();
    }

    private void ChkRouting_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (ChkAutoFailover == null || ChkTimeoutRetry == null || ChkTimeoutEnabled == null || ChkLoadBalance == null ||
            ChkStableRouting == null || ChkSimpleRouting == null || ChkRoutingOverridesClientModel == null || ChkUsePriorityWithRouting == null)
            return;

        var s = _deps.LoadSettings();
        s.AutoFailover = ChkAutoFailover.IsChecked == true;
        s.TimeoutRetry = ChkTimeoutRetry.IsChecked == true;
        s.TimeoutEnabled = ChkTimeoutEnabled.IsChecked == true;
        s.LoadBalance = ChkLoadBalance.IsChecked == true;
        s.StableRouting = ChkStableRouting.IsChecked == true;
        s.SimpleRouting = ChkSimpleRouting.IsChecked == true;
        s.RoutingOverridesClientModel = ChkRoutingOverridesClientModel.IsChecked == true;
        s.UsePriorityWithRouting = ChkUsePriorityWithRouting.IsChecked == true;
        _deps.SaveSettings(s);
    }

    public void Refresh()
    {
        if (!IsLoaded) return;
        ApplyViewState();
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var version = ++_refreshVersion;
        var snapshot = await Task.Run(() =>
        {
            var todayByProvider = _deps.GetTodayCostByProvider();
            var recentLogs = _deps.GetRecentUsageLogs()
                .GroupBy(log => log.ProviderId)
                .ToDictionary(group => group.Key, group => (IReadOnlyList<UsageLog>)group.ToList(), StringComparer.OrdinalIgnoreCase);
            var providers = _deps.GetAllProviders();
            return ProvidersViewLogic.BuildPageSnapshot(
                providers,
                todayByProvider,
                recentLogs,
                _deps.GetModelCountByProviderId,
                _deps.GetCooldownState,
                _deps.GetTodayStats());
        });

        if (version != _refreshVersion || !IsLoaded) return;

        _rows.Clear();
        foreach (var row in snapshot.Rows)
            _rows.Add(row);
        TxtNoProviders.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        TxtTodayCost.Text = snapshot.TotalCost.ToString("F2") + " USD";
        TxtTodayRequests.Text = snapshot.RequestCount.ToString();
        TxtTodayInputTokens.Text = snapshot.InputTokens.ToString("N0");
        TxtTodayOutputTokens.Text = snapshot.OutputTokens.ToString("N0");
        if (TxtHealthyProviders != null) TxtHealthyProviders.Text = snapshot.HealthyCount.ToString();
        if (TxtWarningProviders != null) TxtWarningProviders.Text = snapshot.WarningCount.ToString();
        if (TxtRiskProviders != null) TxtRiskProviders.Text = snapshot.RiskCount.ToString();
        if (TxtProviderHealthSummary != null)
        {
            TxtProviderHealthSummary.Text = string.Format(
                LocalizedStrings.Instance.ProviderHealthSummaryFormat,
                snapshot.HealthyCount,
                snapshot.WarningCount,
                snapshot.RiskCount);
        }

        _prioritySource.Clear();
        foreach (var provider in snapshot.Providers)
            _prioritySource.Add(provider);
    }

    private void BtnAdd_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var win = _deps.CreateProviderEditWindow(null, SaveProvider);
        win.Owner = Window.GetWindow(this);
        if (win.ShowDialog() == true) Refresh();
    }

    private void SaveProvider(Provider p)
    {
        _deps.SaveProvider(p);
    }

    private void ProvidersList_OnSelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void BtnEditProvider_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (sender is not Button btn || btn.Tag is not ProviderRow row)
            return;

        OpenEditWindow(row);
    }

    private void OpenEditWindow(ProviderRow row)
    {
        var win = _deps.CreateProviderEditWindow(row.Provider, SaveProvider);
        win.Owner = Window.GetWindow(this);
        if (win.ShowDialog() == true) Refresh();
    }

    private void ProviderEnabled_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (sender is CheckBox cb && cb.DataContext is ProviderRow row)
        {
            row.Provider.IsEnabled = cb.IsChecked == true;
            _deps.SaveProvider(row.Provider);
        }
    }

    private void BtnDeleteProvider_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (sender is not Button btn || btn.Tag is not ProviderRow row)
            return;

        var isInUse = _deps.GetAllSubKeys()
            .Any(subKey => subKey.AllowedProviders.Contains(row.Provider.Id, StringComparer.OrdinalIgnoreCase));
        if (isInUse)
        {
            MessageBox.Show(LocalizedStrings.Instance.DeleteProviderInUse, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (MessageBox.Show(LocalizedStrings.Instance.DeleteProviderConfirm, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.DeleteModelsByProviderId(row.Provider.Id);
        _deps.DeleteProvider(row.Provider.Id);
        Refresh();
    }

    private void BtnCopyEndpoint_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(TxtEndpoint.Text);
            ShowToast(LocalizedStrings.Instance.CopySuccess);
        }
        catch
        {
        }
    }

    private void BtnPriorityUp_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (PriorityList.SelectedItem is not Provider p) return;
        var list = ProvidersViewLogic.ReorderProviders(_deps.GetAllProviders(), p.Id, moveDown: false);
        foreach (var provider in list)
            _deps.SaveProvider(provider);

        Refresh();
        PriorityList.SelectedItem = p;
    }

    private void BtnPriorityDown_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (PriorityList.SelectedItem is not Provider p) return;
        var list = ProvidersViewLogic.ReorderProviders(_deps.GetAllProviders(), p.Id, moveDown: true);
        foreach (var provider in list)
            _deps.SaveProvider(provider);

        Refresh();
        PriorityList.SelectedItem = p;
    }

    private void PriorityList_OnSelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private static void ShowToast(string message)
    {
        MessageBox.Show(message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.None);
    }
}
