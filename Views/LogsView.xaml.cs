using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ApiCargo.Helpers;
using ApiCargo.Resources;
using ApiCargo.ViewModels;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo.Views;

public partial class LogsView : System.Windows.Controls.UserControl, ApiCargo.IRefreshablePage
{
    private readonly LogsViewDependencies _deps;
    private readonly UsageLogFilterRequest? _initialUsageFilter;
    private readonly Func<string, string> _resolveSubKeyName;
    private readonly Func<string, string> _resolveProviderName;
    private ObservableCollection<UsageLogRow> _usageRows = new();
    private ObservableCollection<RoutingLogRow> _routingRows = new();
    private ObservableCollection<CompressionLogRow> _compressionRows = new();
    private RoutingLogRow? _selectedRoutingLog;
    private CompressionLogRow? _selectedCompressionLog;
    private string? _usageProviderFilterId;
    private string? _usageSubKeyFilterId;
    private const int PageSize = 200;
    private DispatcherTimer? _usageDebounceTimer;
    private DispatcherTimer? _routingDebounceTimer;
    private DispatcherTimer? _compressionDebounceTimer;

    public LogsView(UsageLogFilterRequest? initialUsageFilter = null)
        : this(initialUsageFilter, LogsViewDependencies.CreateRuntime())
    {
    }

    internal LogsView(UsageLogFilterRequest? initialUsageFilter, LogsViewDependencies dependencies)
    {
        _deps = dependencies;
        _initialUsageFilter = initialUsageFilter;
        _resolveSubKeyName = _deps.ResolveSubKeyName;
        _resolveProviderName = _deps.ResolveProviderName;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyLocalizedChrome();
        ApplyInitialUsageFilter();
        Refresh();
        _deps.AddRequestAdded(OnUsageAdded);
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _deps.AddRoutingAdded(OnRoutingAdded);
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _deps.AddCompressionAdded(OnCompressionAdded);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _deps.RemoveRequestAdded(OnUsageAdded);
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _deps.RemoveRoutingAdded(OnRoutingAdded);
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _deps.RemoveCompressionAdded(OnCompressionAdded);
        _usageDebounceTimer?.Stop();
        _routingDebounceTimer?.Stop();
        _compressionDebounceTimer?.Stop();
    }

    private void OnUsageAdded(object? sender, EventArgs e)
        => DebounceRefresh(ref _usageDebounceTimer, LoadUsageLogsAsync);

    private void OnRoutingAdded(object? sender, EventArgs e)
        => DebounceRefresh(ref _routingDebounceTimer, LoadRoutingLogsAsync);

    private void OnCompressionAdded(object? sender, EventArgs e)
        => DebounceRefresh(ref _compressionDebounceTimer, LoadCompressionLogsAsync);

    public void Refresh()
    {
        ApplyLocalizedChrome();
        _ = LoadUsageLogsAsync();
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _ = LoadRoutingLogsAsync();
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
            _ = LoadCompressionLogsAsync();
    }

    private void ApplyLocalizedChrome()
    {
        var l = LocalizedStrings.Instance;
        CompressionLogsTab.Header = l.CompressionLogsTitle;
        CompressionLogsTab.Visibility = RetailUiPolicy.AdvancedDiagnosticsEnabled ? Visibility.Visible : Visibility.Collapsed;
        RoutingLogsTab.Visibility = RetailUiPolicy.AdvancedDiagnosticsEnabled ? Visibility.Visible : Visibility.Collapsed;

        if (UsageLogsGrid.Columns.Count >= 7)
        {
            UsageLogsGrid.Columns[5].Header = l.CacheSourceLabel;
            UsageLogsGrid.Columns[6].Header = l.CacheScopeLabel;
            var usageDiagnosticVisibility = RetailUiPolicy.AdvancedDiagnosticsEnabled ? Visibility.Visible : Visibility.Collapsed;
            UsageLogsGrid.Columns[5].Visibility = usageDiagnosticVisibility;
            UsageLogsGrid.Columns[6].Visibility = usageDiagnosticVisibility;
        }

        if (CompressionLogsGrid.Columns.Count >= 9)
        {
            CompressionLogsGrid.Columns[3].Header = l.CompressionLogDecisionLabel;
            CompressionLogsGrid.Columns[4].Header = l.CompressionFinalAppliedLabel;
            CompressionLogsGrid.Columns[5].Header = l.CompressionOriginalEstimatedLabel;
            CompressionLogsGrid.Columns[6].Header = l.CompressionActualPromptLabel;
            CompressionLogsGrid.Columns[7].Header = l.CompressionActualSavedLabel;
            CompressionLogsGrid.Columns[8].Header = l.CompressionDriftLabel;
        }

        ApplyCompressionTextOverrides();
    }

    private void ApplyCompressionTextOverrides()
    {
        if (CompressionLogsTab.Content is not DependencyObject root) return;

        foreach (var textBlock in FindVisualChildren<TextBlock>(root))
        {
            textBlock.Text = textBlock.Text switch
            {
                "压缩与真实 usage 对比" => LocalizedStrings.Instance.CompressionUsageCompareTitle,
                "压缩详情" => LocalizedStrings.Instance.CompressionDetailTitle,
                "决策" => LocalizedStrings.Instance.CompressionLogDecisionLabel,
                "最终压缩" => LocalizedStrings.Instance.CompressionFinalAppliedLabel,
                "请求模型" => LocalizedStrings.Instance.RequestedModelLabel,
                "实际模型" => LocalizedStrings.Instance.ActualModelLabel,
                "压缩前估算" => LocalizedStrings.Instance.CompressionOriginalEstimatedLabel,
                "压缩稿估算" => LocalizedStrings.Instance.CompressionCompressedEstimatedLabel,
                "真实 Prompt" => LocalizedStrings.Instance.CompressionActualPromptLabel,
                "真实 Completion" => LocalizedStrings.Instance.CompressionActualCompletionLabel,
                "真实 Total" => LocalizedStrings.Instance.CompressionActualTotalLabel,
                "引用数" => LocalizedStrings.Instance.CompressionReferencesLabel,
                "估算节省" => LocalizedStrings.Instance.CompressionEstimatedSavedLabel,
                "真实反推节省" => LocalizedStrings.Instance.CompressionActualSavedLabel,
                "估算误差" => LocalizedStrings.Instance.CompressionDriftLabel,
                "状态/ 流式 / 耗时" => LocalizedStrings.Instance.CompressionStatusSummaryLabel,
                "状态 / 流式 / 耗时" => LocalizedStrings.Instance.CompressionStatusSummaryLabel,
                _ => textBlock.Text
            };
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;

            foreach (var nested in FindVisualChildren<T>(child))
                yield return nested;
        }
    }

    private void LogsTabs_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || e.Source != LogsTabs)
            return;

        if (RetailUiPolicy.AdvancedDiagnosticsEnabled && LogsTabs.SelectedItem == RoutingLogsTab)
            _ = LoadRoutingLogsAsync();
        else if (RetailUiPolicy.AdvancedDiagnosticsEnabled && LogsTabs.SelectedItem == CompressionLogsTab)
            _ = LoadCompressionLogsAsync();
    }

    private void DebounceRefresh(ref DispatcherTimer? timer, Func<System.Threading.Tasks.Task> refreshAction)
    {
        timer?.Stop();
        var currentTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        currentTimer.Tick += async (_, _) =>
        {
            currentTimer.Stop();
            await refreshAction();
        };
        timer = currentTimer;
        currentTimer.Start();
    }

    private async System.Threading.Tasks.Task LoadUsageLogsAsync()
    {
        var fullList = await System.Threading.Tasks.Task.Run(() =>
        {
            var logs = _deps.GetRequestLogsPaged(0, PageSize);
            return logs.Select(l => new UsageLogRow(l, _resolveSubKeyName, _resolveProviderName)).ToList();
        }).ConfigureAwait(false);

        await Dispatcher.InvokeAsync(() =>
        {
            var newRows = new ObservableCollection<UsageLogRow>(fullList);
            _usageRows = newRows;
            ApplyUsageFilter();
        }, DispatcherPriority.Normal);
    }

    private async System.Threading.Tasks.Task LoadRoutingLogsAsync()
    {
        var routingEnabled = _deps.AreRoutingLogsEnabled();
        var fullList = await System.Threading.Tasks.Task.Run(() =>
        {
            var logs = _deps.GetRoutingLogsPaged(0, PageSize);
            return logs.Select(l => new RoutingLogRow(l, _resolveSubKeyName, _resolveProviderName)).ToList();
        }).ConfigureAwait(false);

        await Dispatcher.InvokeAsync(() =>
        {
            TxtRoutingHint.Text = routingEnabled ? string.Empty : LocalizedStrings.Instance.RoutingLogsDisabledHint;
            TxtRoutingHint.Visibility = routingEnabled ? Visibility.Collapsed : Visibility.Visible;

            var newRows = new ObservableCollection<RoutingLogRow>(fullList);
            RoutingLogsGrid.ItemsSource = newRows;
            _routingRows = newRows;

            if (newRows.Count > 0)
            {
                RoutingLogsGrid.SelectedIndex = 0;
            }
            else
            {
                _selectedRoutingLog = null;
                RoutingLogsGrid.SelectedItem = null;
                UpdateRoutingDetail(null);
            }
        }, DispatcherPriority.Normal);
    }

    private async System.Threading.Tasks.Task LoadCompressionLogsAsync()
    {
        var fullList = await System.Threading.Tasks.Task.Run(() =>
        {
            var logs = _deps.GetCompressionLogsPaged(0, PageSize);
            return logs.Select(l => new CompressionLogRow(l, _resolveSubKeyName, _resolveProviderName)).ToList();
        }).ConfigureAwait(false);

        await Dispatcher.InvokeAsync(() =>
        {
            var newRows = new ObservableCollection<CompressionLogRow>(fullList);
            CompressionLogsGrid.ItemsSource = newRows;
            _compressionRows = newRows;

            if (newRows.Count > 0)
            {
                CompressionLogsGrid.SelectedIndex = 0;
            }
            else
            {
                _selectedCompressionLog = null;
                CompressionLogsGrid.SelectedItem = null;
                UpdateCompressionDetail(null);
            }
        }, DispatcherPriority.Normal);
    }

    private void BtnClear_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(LocalizedStrings.Instance.ConfirmClearLogs, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.ClearRequestLogs();
        _usageRows.Clear();
        Refresh();
    }

    private void BtnExport_OnClick(object sender, RoutedEventArgs e)
    {
        var rows = UsageLogsGrid.ItemsSource?.Cast<UsageLogRow>().ToList()
            ?? _deps.GetRequestLogsPaged(0, 10000).Select(log => new UsageLogRow(log, _resolveSubKeyName, _resolveProviderName)).ToList();
        var sb = new StringBuilder();
        if (RetailUiPolicy.AdvancedDiagnosticsEnabled)
        {
            sb.AppendLine("Time,SubKey,Target,Model,Status,Cache Source,Cache Scope,Duration(ms),Cost");
            foreach (var row in rows)
                sb.AppendLine($"{row.CreatedAtDisplay},{row.SubKeyName},{row.ProviderName},{row.Model},{row.Status},\"{row.CacheSourceDisplay}\",\"{row.CacheScopeDisplay}\",{row.DurationMs},{row.CostDisplay}");
        }
        else
        {
            sb.AppendLine("Time,SubKey,Target,Model,Status,Duration(ms),Cost");
            foreach (var row in rows)
                sb.AppendLine($"{row.CreatedAtDisplay},{row.SubKeyName},{row.ProviderName},{row.Model},{row.Status},{row.DurationMs},{row.CostDisplay}");
        }

        ExportCsv(sb, "ApiCargo_Logs_");
    }

    private void BtnRefreshRouting_OnClick(object sender, RoutedEventArgs e)
        => _ = LoadRoutingLogsAsync();

    private void BtnClearRouting_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(LocalizedStrings.Instance.ConfirmClearRoutingLogs, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.ClearRoutingLogs();
        _routingRows.Clear();
        UpdateRoutingDetail(null);
        _ = LoadRoutingLogsAsync();
    }

    private void BtnExportRouting_OnClick(object sender, RoutedEventArgs e)
    {
        var logs = _deps.GetRoutingLogsPaged(0, 10000).Select(l => new RoutingLogRow(l, _resolveSubKeyName, _resolveProviderName)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("时间,子Key,路由类型,选中服务商,结果,耗时(ms),策略,请求模型,选中模型,实际模型,候选数,选中分数,候选摘要");
        foreach (var row in logs)
        {
            var topCandidates = string.Join(" | ", row.Candidates.Take(3).Select(c => $"#{c.Rank} {c.ProviderName}/{c.ModelName}:{c.Score:F3}"));
            sb.AppendLine($"{row.CreatedAtDisplay},{row.SubKeyName},{row.ClassifiedType},{row.SelectedProviderName},{row.ResultDisplay},{row.LatencyMs},{row.Strategy},{row.RequestedModel},{row.SelectedModel},{row.ActualModel},{row.CandidateCount},{row.SelectedScore},\"{topCandidates}\"");
        }

        ExportCsv(sb, "ApiCargo_RoutingLogs_");
    }

    private void BtnRefreshCompression_OnClick(object sender, RoutedEventArgs e)
        => _ = LoadCompressionLogsAsync();

    private void BtnClearCompression_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("确定要清空所有压缩日志吗？", LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.ClearCompressionLogs();
        _compressionRows.Clear();
        UpdateCompressionDetail(null);
        _ = LoadCompressionLogsAsync();
    }

    private void BtnExportCompression_OnClick(object sender, RoutedEventArgs e)
    {
        var logs = _deps.GetCompressionLogsPaged(0, 10000).Select(l => new CompressionLogRow(l, _resolveSubKeyName, _resolveProviderName)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("时间,子Key,平台,决策,最终压缩,请求模型,实际模型,压缩前估算,压缩稿估算,真实Prompt,真实Completion,真实Total,估算节省,真实反推节省,估算误差,引用数,状态,流式,耗时(ms)");
        foreach (var row in logs)
        {
            sb.AppendLine($"{row.CreatedAtDisplay},{row.SubKeyName},{row.ProviderName},{row.DecisionDisplay},{row.WasCompressedDisplay},{row.RequestedModel},{row.ActualModel},{row.OriginalEstimatedDisplay},{row.CompressedEstimatedDisplay},{row.ActualPromptDisplay},{row.ActualCompletionDisplay},{row.ActualTotalDisplay},{row.EstimatedSavedDisplay},{row.ActualSavedDisplay},{row.EstimationDriftDisplay},{row.ReferencesUsedDisplay},{row.StatusDisplay},{row.StreamingDisplay},{row.DurationDisplay}");
        }

        ExportCsv(sb, "ApiCargo_CompressionLogs_");
    }

    private void RoutingLogsGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedRoutingLog = RoutingLogsGrid.SelectedItem as RoutingLogRow;
        UpdateRoutingDetail(_selectedRoutingLog);
    }

    private void CompressionLogsGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedCompressionLog = CompressionLogsGrid.SelectedItem as CompressionLogRow;
        UpdateCompressionDetail(_selectedCompressionLog);
    }

    private void UpdateRoutingDetail(RoutingLogRow? row)
    {
        if (row == null)
        {
            TxtRoutingSelectedSummary.Text = "-";
            TxtRoutingRequestedModel.Text = "-";
            TxtRoutingStrategy.Text = "-";
            TxtRoutingTaskType.Text = "-";
            TxtRoutingComplexity.Text = "-";
            TxtRoutingEstimatedTokens.Text = "-";
            TxtRoutingCompressed.Text = "-";
            TxtRoutingStreaming.Text = "-";
            TxtRoutingSelectedModel.Text = "-";
            TxtRoutingActualModel.Text = "-";
            RoutingCandidatesGrid.ItemsSource = null;
            TxtRoutingCandidatesEmpty.Visibility = Visibility.Visible;
            return;
        }

        TxtRoutingSelectedSummary.Text = $"{row.SelectedProviderName} / {row.SelectedModel} / {row.ResultDisplay} / {row.SelectedScore}";
        TxtRoutingRequestedModel.Text = row.RequestedModel;
        TxtRoutingStrategy.Text = row.Strategy;
        TxtRoutingTaskType.Text = row.TaskType;
        TxtRoutingComplexity.Text = row.Complexity;
        TxtRoutingEstimatedTokens.Text = row.EstimatedTokens;
        TxtRoutingCompressed.Text = row.PromptCompressed;
        TxtRoutingStreaming.Text = row.IsStreaming;
        TxtRoutingSelectedModel.Text = row.SelectedModel;
        TxtRoutingActualModel.Text = row.ActualModel;
        RefreshCandidateGrid(row);
    }

    private void CmbRoutingCandidateSort_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;

        RefreshCandidateGrid(_selectedRoutingLog);
    }

    private void RefreshCandidateGrid(RoutingLogRow? row)
    {
        if (row == null)
        {
            RoutingCandidatesGrid.ItemsSource = null;
            TxtRoutingCandidatesEmpty.Visibility = Visibility.Visible;
            return;
        }

        var sorted = GetSortedCandidates(row).ToList();
        RoutingCandidatesGrid.ItemsSource = sorted;
        TxtRoutingCandidatesEmpty.Visibility = sorted.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<RoutingCandidateScoreRow> GetSortedCandidates(RoutingLogRow row)
    {
        var sortKey = (CmbRoutingCandidateSort.SelectedItem as ComboBoxItem)?.Tag as string ?? "rank";
        var candidates = row.Candidates;

        return LogsViewLogic.SortCandidates(candidates, sortKey);
    }

    private void UpdateCompressionDetail(CompressionLogRow? row)
    {
        if (row == null)
        {
            TxtCompressionSummary.Text = "-";
            TxtCompressionDecision.Text = "-";
            TxtCompressionApplied.Text = "-";
            TxtCompressionRequestedModel.Text = "-";
            TxtCompressionActualModel.Text = "-";
            TxtCompressionOriginalEstimated.Text = "-";
            TxtCompressionCompressedEstimated.Text = "-";
            TxtCompressionActualPrompt.Text = "-";
            TxtCompressionActualCompletion.Text = "-";
            TxtCompressionActualTotal.Text = "-";
            TxtCompressionEstimatedSaved.Text = "-";
            TxtCompressionActualSaved.Text = "-";
            TxtCompressionDrift.Text = "-";
            TxtCompressionReferences.Text = "-";
            TxtCompressionStatus.Text = "-";
            return;
        }

        TxtCompressionSummary.Text = string.Format(
            LocalizedStrings.Instance.CompressionSummaryFormat,
            row.ProviderName,
            row.DecisionDisplay,
            row.EstimatedSavedDisplay,
            row.ActualSavedDisplay);
        TxtCompressionDecision.Text = row.DecisionDisplay;
        TxtCompressionApplied.Text = row.WasCompressedDisplay;
        TxtCompressionRequestedModel.Text = row.RequestedModel;
        TxtCompressionActualModel.Text = row.ActualModel;
        TxtCompressionOriginalEstimated.Text = row.OriginalEstimatedDisplay;
        TxtCompressionCompressedEstimated.Text = row.CompressedEstimatedDisplay;
        TxtCompressionActualPrompt.Text = row.ActualPromptDisplay;
        TxtCompressionActualCompletion.Text = row.ActualCompletionDisplay;
        TxtCompressionActualTotal.Text = row.ActualTotalDisplay;
        TxtCompressionEstimatedSaved.Text = $"{row.EstimatedSavedDisplay} ({row.EstimatedSavedRateDisplay})";
        TxtCompressionActualSaved.Text = $"{row.ActualSavedDisplay} ({row.ActualSavedRateDisplay})";
        TxtCompressionDrift.Text = row.EstimationDriftDisplay;
        TxtCompressionReferences.Text = row.ReferencesUsedDisplay;
        TxtCompressionStatus.Text = $"{row.StatusDisplay} / {row.StreamingDisplay} / {row.DurationDisplay} ms";
    }

    private static void ExportCsv(StringBuilder sb, string filePrefix)
    {
        var path = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            filePrefix + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");

        try
        {
            System.IO.File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            MessageBox.Show(LocalizedStrings.Instance.ExportedTo + ":\n" + path, LocalizedStrings.Instance.Export, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.ExportFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplyInitialUsageFilter()
    {
        if (_initialUsageFilter == null)
            return;

        _usageProviderFilterId = _initialUsageFilter.ProviderId;
        _usageSubKeyFilterId = _initialUsageFilter.SubKeyId;
        TxtUsageProviderFilter.Text = _initialUsageFilter.ProviderName ?? string.Empty;
        TxtUsageSubKeyFilter.Text = _initialUsageFilter.SubKeyName ?? string.Empty;
        TxtUsageSearch.Text = _initialUsageFilter.SearchText ?? string.Empty;
        LogsTabs.SelectedIndex = 0;
    }

    private void TxtUsageSearch_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyUsageFilter();
    }

    private void BtnClearUsageFilters_OnClick(object sender, RoutedEventArgs e)
    {
        _usageProviderFilterId = null;
        _usageSubKeyFilterId = null;
        TxtUsageProviderFilter.Text = string.Empty;
        TxtUsageSubKeyFilter.Text = string.Empty;
        TxtUsageSearch.Text = string.Empty;
        ApplyUsageFilter();
    }

    private void ApplyUsageFilter()
    {
        var keyword = (TxtUsageSearch?.Text ?? string.Empty).Trim();
        UsageLogsGrid.ItemsSource = LogsViewLogic.FilterUsageRows(_usageRows, _usageProviderFilterId, _usageSubKeyFilterId, keyword).ToList();
        BtnClearUsageFilters.IsEnabled = !string.IsNullOrWhiteSpace(_usageProviderFilterId)
            || !string.IsNullOrWhiteSpace(_usageSubKeyFilterId)
            || !string.IsNullOrWhiteSpace(keyword);
    }
}
