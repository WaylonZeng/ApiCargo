using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo.Views;

public sealed class SubKeyStatusFilterItem
{
    public string Value { get; }
    public string Display { get; }

    public SubKeyStatusFilterItem(string value, string display)
    {
        Value = value;
        Display = display;
    }
}

public partial class SubKeysView : System.Windows.Controls.UserControl, ApiCargo.IRefreshablePage
{
    private readonly ObservableCollection<SubKeyRow> _allRows = new();
    private readonly ICollectionView _rowsView;
    private System.Windows.Threading.DispatcherTimer? _usageDebounceTimer;
    private string? _lastSelectedSubKeyId;
    private bool _hasLoadedOnce;
    private readonly Func<string, string> _resolveProviderName;
    private readonly SubKeysViewDependencies _deps;

    public SubKeysView() : this(SubKeysViewDependencies.CreateRuntime())
    {
    }

    internal SubKeysView(SubKeysViewDependencies dependencies)
    {
        _deps = dependencies;
        _resolveProviderName = dependencies.ResolveProviderName;
        InitializeComponent();
        _rowsView = CollectionViewSource.GetDefaultView(_allRows);
        _rowsView.Filter = FilterRow;
        SubKeysGrid.ItemsSource = _rowsView;
        InitializeFilters();
        Loaded += OnLoaded;
        _deps.AddLockStateChanged(OnLockStateChanged);
        Unloaded += OnUnloaded;
    }

    private void InitializeFilters()
    {
        var l = LocalizedStrings.Instance;
        CmbStatusFilter.ItemsSource = new[]
        {
            new SubKeyStatusFilterItem("all", l.StatusFilterAll),
            new SubKeyStatusFilterItem("active", l.StatusFilterActiveOnly),
            new SubKeyStatusFilterItem("problem", l.StatusFilterProblemOnly),
            new SubKeyStatusFilterItem("disabled", l.StatusFilterDisabledOnly)
        };
        CmbStatusFilter.SelectedIndex = 0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Refresh();
        UpdateLockedState();
        _deps.AddUsageAdded(OnUsageAdded);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _deps.RemoveLockStateChanged(OnLockStateChanged);
        _deps.RemoveUsageAdded(OnUsageAdded);
        _usageDebounceTimer?.Stop();
    }

    private void OnUsageAdded(object? sender, EventArgs e)
    {
        _usageDebounceTimer?.Stop();
        _usageDebounceTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _usageDebounceTimer.Tick += (_, _) =>
        {
            _usageDebounceTimer?.Stop();
            Refresh();
        };
        _usageDebounceTimer.Start();
    }

    private void OnLockStateChanged(object? sender, EventArgs e) => Dispatcher.Invoke(UpdateLockedState);

    private void UpdateLockedState()
    {
        var canEdit = !_deps.IsLocked();
        if (BtnAdd != null) BtnAdd.IsEnabled = canEdit;
        if (BtnQuickGenerate != null) BtnQuickGenerate.IsEnabled = canEdit;
        var hasSelection = GetSelectedRow() != null;
        if (BtnDetailEdit != null) BtnDetailEdit.IsEnabled = canEdit && hasSelection;
        if (BtnDetailToggle != null) BtnDetailToggle.IsEnabled = canEdit && hasSelection;
        if (BtnDetailResetUsage != null) BtnDetailResetUsage.IsEnabled = canEdit && hasSelection;
        if (BtnDetailDelete != null) BtnDetailDelete.IsEnabled = canEdit && hasSelection;
        if (BtnDetailClearMemory != null) BtnDetailClearMemory.IsEnabled = canEdit && hasSelection;
    }

    public void Refresh()
    {
        _ = RefreshCoreAsync();
    }

    private async Task RefreshCoreAsync()
    {
        var preferredId = _lastSelectedSubKeyId ?? GetSelectedRow()?.Id;
        await Dispatcher.InvokeAsync(() => SetRefreshStatus(true));

        try
        {
            var snapshot = await Task.Run(() =>
            {
                var list = _deps.GetAllSubKeys();
                var stats = _deps.GetStatsBySubKeyForCurrentMonth();
                var statsByProvider = _deps.GetStatsBySubKeyAndProviderForCurrentMonth();
                var providersList = _deps.GetAllProviders();
                var currentMonth = DateTime.Now.ToString("yyyy-MM");
                return SubKeysViewLogic.BuildSnapshot(list, stats, statsByProvider, providersList, _resolveProviderName, currentMonth);
            });

            await Dispatcher.InvokeAsync(() =>
            {
                var l = LocalizedStrings.Instance;
                TxtTotalCount.Text = l.TotalGenerated + ": " + snapshot.Total;
                TxtActiveCount.Text = l.Active + ": " + snapshot.Active;
                TxtMonthUsage.Text = l.MonthUsageTotal + ": " + snapshot.MonthUsage.ToString("F2") + " USD";
                TxtOverQuotaCount.Text = l.OverQuota + ": " + snapshot.OverQuota;

                QuickProviderList.ItemsSource = null;
                QuickProviderList.ItemsSource = snapshot.Providers;

                ApplyRows(snapshot.Rows);

                ApplyFilter(preferredId);
                _hasLoadedOnce = true;
                SetRefreshStatus(false);
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                SetRefreshStatus(false);
                MessageBox.Show(ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Error);
            });
        }
    }

    private void ApplyFilter(string? preferredId = null)
    {
        _rowsView.Refresh();
        var filtered = _rowsView.Cast<SubKeyRow>().ToList();
        TxtFilteredCount.Text = string.Format(
            LocalizedStrings.Instance.FilteredSubKeysFormat,
            filtered.Count,
            _allRows.Count);

        var selected = filtered.FirstOrDefault(row => string.Equals(row.Id, preferredId, StringComparison.OrdinalIgnoreCase))
            ?? filtered.FirstOrDefault();
        SubKeysGrid.SelectedItem = selected;
        _lastSelectedSubKeyId = selected?.Id;
        UpdateSelectionDetails();
    }

    private void ApplyRows(IReadOnlyList<SubKeyRow> rows)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            var incoming = rows[index];
            if (index >= _allRows.Count)
            {
                _allRows.Add(incoming);
                continue;
            }

            if (string.Equals(_allRows[index].Id, incoming.Id, StringComparison.OrdinalIgnoreCase))
            {
                _allRows[index] = incoming;
                continue;
            }

            var existingIndex = FindRowIndex(incoming.Id, index + 1);
            if (existingIndex >= 0)
            {
                _allRows.Move(existingIndex, index);
                _allRows[index] = incoming;
                continue;
            }

            _allRows.Insert(index, incoming);
        }

        while (_allRows.Count > rows.Count)
            _allRows.RemoveAt(_allRows.Count - 1);
    }

    private int FindRowIndex(string id, int startIndex)
    {
        for (var index = startIndex; index < _allRows.Count; index++)
        {
            if (string.Equals(_allRows[index].Id, id, StringComparison.OrdinalIgnoreCase))
                return index;
        }

        return -1;
    }

    private bool FilterRow(object item)
    {
        if (item is not SubKeyRow row) return false;
        var keyword = (TxtSearch?.Text ?? string.Empty).Trim();
        var status = (CmbStatusFilter?.SelectedValue as string) ?? "all";
        return MatchesKeyword(row, keyword) && MatchesStatus(row, status);
    }

    private void SetRefreshStatus(bool isRefreshing)
    {
        if (isRefreshing)
        {
            TxtRefreshStatus.Visibility = Visibility.Visible;
            TxtRefreshStatus.Text = LocalizedStrings.Instance.SubKeyRefreshingStatus;
            return;
        }

        if (!_hasLoadedOnce)
        {
            TxtRefreshStatus.Visibility = Visibility.Collapsed;
            TxtRefreshStatus.Text = string.Empty;
            return;
        }

        TxtRefreshStatus.Visibility = Visibility.Visible;
        TxtRefreshStatus.Text = string.Format(
            CultureInfo.CurrentCulture,
            LocalizedStrings.Instance.SubKeyUpdatedAtFormat,
            DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture));
    }

    private static bool MatchesKeyword(SubKeyRow row, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return true;
        return (row.Name?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
            || (row.KeyPrefix?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
            || (row.AllowedProvidersInlineDisplay?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
            || (row.RoutingDisplay?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
            || (row.StatusDisplay?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static bool MatchesStatus(SubKeyRow row, string status)
    {
        return status switch
        {
            "active" => row.SubKey.IsActive && !row.HasProblem,
            "problem" => row.HasProblem,
            "disabled" => !row.SubKey.IsActive,
            _ => true
        };
    }

    private void UpdateSelectionDetails()
    {
        var row = GetSelectedRow();
        EmptySelectionState.Visibility = row != null ? Visibility.Collapsed : Visibility.Visible;
        SelectedDetailState.Visibility = row != null ? Visibility.Visible : Visibility.Collapsed;
        SelectedStatusBadge.Visibility = row != null ? Visibility.Visible : Visibility.Collapsed;

        if (row is null)
        {
            TxtSelectedStatusBadge.Text = string.Empty;
            TxtSelectedName.Text = string.Empty;
            TxtSelectedKeyPrefix.Text = string.Empty;
            TxtSelectedSummary.Text = string.Empty;
            TxtSelectedCreatedAt.Text = string.Empty;
            TxtSelectedProviders.Text = string.Empty;
            TxtSelectedRouting.Text = string.Empty;
            TxtSelectedUsage.Text = string.Empty;
            TxtSelectedTokens.Text = string.Empty;
            TxtSelectedIssue.Text = string.Empty;
            BtnDetailEdit.Tag = null;
            BtnDetailToggle.Tag = null;
            BtnDetailResetUsage.Tag = null;
            BtnDetailDelete.Tag = null;
            BtnDetailClearMemory.Tag = null;
            UpdateLockedState();
            return;
        }

        TxtSelectedName.Text = row.Name;
        TxtSelectedKeyPrefix.Text = row.KeyPrefix;
        TxtSelectedSummary.Text = row.DetailSummary;
        TxtSelectedCreatedAt.Text = row.CreatedAtDisplay;
        TxtSelectedProviders.Text = row.AllowedProvidersInlineDisplay;
        TxtSelectedRouting.Text = row.RoutingDisplay;
        TxtSelectedUsage.Text = row.MonthlyQuotaSummary;
        TxtSelectedTokens.Text = row.TokenUsageSummary + " | " + row.TokenQuotaSummary;
        TxtSelectedIssue.Text = LocalizedStrings.Instance.SubKeyIssueLabel + ": " + row.ProblemReason;

        TxtSelectedStatusBadge.Text = row.StatusDisplay;
        SelectedStatusBadge.Background = row.SubKey.IsActive
            ? (row.HasProblem ? GetBrush("ErrorBrush") : GetBrush("SuccessBrush"))
            : GetBrush("SecondaryTextBrush");

        BtnDetailEdit.Tag = row;
        BtnDetailToggle.Tag = row;
        BtnDetailResetUsage.Tag = row;
        BtnDetailDelete.Tag = row;
        BtnDetailClearMemory.Tag = row;
        BtnDetailToggle.Content = row.ToggleButtonText;

        UpdateLockedState();
    }

    private SolidColorBrush GetBrush(string key)
    {
        return (SolidColorBrush)FindResource(key);
    }

    private SubKeyRow? GetSelectedRow()
    {
        return SubKeysGrid?.SelectedItem as SubKeyRow;
    }

    private void TxtSearch_OnTextChanged(object sender, TextChangedEventArgs e) => ApplyFilter(_lastSelectedSubKeyId);

    private void CmbStatusFilter_OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter(_lastSelectedSubKeyId);

    private void SubKeysGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _lastSelectedSubKeyId = GetSelectedRow()?.Id;
        UpdateSelectionDetails();
    }

    private void SubKeysGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GetSelectedRow() != null)
            BtnEditSubKey_OnClick(sender, e);
    }

    private void BtnAdd_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var win = _deps.CreateSubKeyGenerateWindow();
        win.Owner = Window.GetWindow(this);
        if (win.ShowDialog() == true && win.GeneratedKey != null && win.GeneratedEntity != null)
        {
            var resultWindow = _deps.CreateSubKeyResultWindow(win.GeneratedKey);
            resultWindow.Owner = Window.GetWindow(this);
            resultWindow.ShowDialog();
            Refresh();
        }
    }

    private void BtnQuickGenerate_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var name = (TxtQuickName.Text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterName, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var quotaText = TxtQuickQuota.Text?.Trim();
        var quota = 0m;
        if (!string.IsNullOrEmpty(quotaText) && (!decimal.TryParse(quotaText, out quota) || quota < 0))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterQuota, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        long dailyTokenQuota = 0;
        long monthlyTokenQuota = 0;
        if (!string.IsNullOrWhiteSpace(TxtQuickDailyTokenQuota.Text) &&
            (!long.TryParse(TxtQuickDailyTokenQuota.Text.Trim(), out dailyTokenQuota) || dailyTokenQuota < 0))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterQuota, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!string.IsNullOrWhiteSpace(TxtQuickMonthlyTokenQuota.Text) &&
            (!long.TryParse(TxtQuickMonthlyTokenQuota.Text.Trim(), out monthlyTokenQuota) || monthlyTokenQuota < 0))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterQuota, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var selectedProviders = QuickProviderList.SelectedItems.Cast<Provider>().Select(p => p.Id).ToList();
        if (selectedProviders.Count == 0)
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseSelectPlatform, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var key = _deps.GenerateNewKey(name, quota, dailyTokenQuota, monthlyTokenQuota, selectedProviders);
        var resultWindow = _deps.CreateSubKeyResultWindow(key);
        resultWindow.Owner = Window.GetWindow(this);
        resultWindow.ShowDialog();

        TxtQuickName.Clear();
        TxtQuickQuota.Clear();
        TxtQuickDailyTokenQuota.Clear();
        TxtQuickMonthlyTokenQuota.Clear();
        QuickProviderList.UnselectAll();
        Refresh();
    }

    private void BtnEditSubKey_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = ResolveRow(sender);
        if (row == null) return;

        var win = _deps.CreateSubKeyEditWindow(row.SubKey);
        win.Owner = Window.GetWindow(this);
        if (win.ShowDialog() == true)
            Refresh();
    }

    private void BtnToggleActive_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = ResolveRow(sender);
        if (row == null) return;

        row.SubKey.IsActive = !row.SubKey.IsActive;
        _deps.SaveSubKey(row.SubKey);
        Refresh();
    }

    private void BtnResetUsage_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = ResolveRow(sender);
        if (row == null) return;

        if (MessageBox.Show(LocalizedStrings.Instance.ConfirmResetUsage, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var subKey = row.SubKey;
        var now = DateTime.Now;
        subKey.MonthlyUsage = 0;
        subKey.MonthlyTokenUsage = 0;
        subKey.DailyTokenUsage = 0;
        subKey.UsageMonth = now.ToString("yyyy-MM");
        subKey.UsageDay = now.ToString("yyyy-MM-dd");
        _deps.SaveSubKey(subKey);

        MessageBox.Show(LocalizedStrings.Instance.UsageResetDone, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        Refresh();
    }

    private void BtnDelete_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = ResolveRow(sender);
        if (row == null) return;

        if (MessageBox.Show(LocalizedStrings.Instance.DeleteSubKeyConfirm, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.DeleteSubKey(row.SubKey.Id);
        _lastSelectedSubKeyId = null;
        Refresh();
    }

    private void BtnClearRowMemory_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (sender is not Button btn || btn.Tag is not SubKeyRow row)
            return;

        ClearProxyMemoryForSubKey(row);
    }

    private void BtnClearSubKeyMemory_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = ResolveRow(sender);
        if (row == null) return;

        ClearProxyMemoryForSubKey(row);
    }

    private void ClearProxyMemoryForSubKey(SubKeyRow row)
    {
        var name = string.IsNullOrWhiteSpace(row.Name) ? row.KeyPrefix : row.Name;
        var msg = string.Format(LocalizedStrings.Instance.MemoryBankClearThisSubKeyConfirm, name);
        if (MessageBox.Show(msg, LocalizedStrings.Instance.Tip, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            var n = _deps.DeleteProxyMemory(row.Id);
            var done = string.Format(LocalizedStrings.Instance.MemoryBankClearThisSubKeyDone, n);
            MessageBox.Show(done, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private SubKeyRow? ResolveRow(object sender)
    {
        if (sender is Button button && button.Tag is SubKeyRow row)
            return row;

        return GetSelectedRow();
    }
}
