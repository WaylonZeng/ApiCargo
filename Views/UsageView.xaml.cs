using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ApiCargo.Helpers;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace ApiCargo.Views;

public partial class UsageView : System.Windows.Controls.UserControl, ApiCargo.IRefreshablePage
{
    private readonly UsageViewDependencies _deps;
    private sealed class UsageSnapshot
    {
        public decimal Cost { get; init; }
        public int Requests { get; init; }
        public long InputTokens { get; init; }
        public long OutputTokens { get; init; }
        public int SuccessCount { get; init; }
        public int CacheHitCount { get; init; }
        public int ErrorCount { get; init; }
        public int TimeoutCount { get; init; }
        public double AvgLatencyMs { get; init; }
        public decimal AvgCostPerRequest { get; init; }
        public double RequestsPerHour { get; init; }
        public long AvgTokensPerRequest { get; init; }
        public string RangeSummary { get; init; } = string.Empty;
        public List<ISeries> LineSeries { get; init; } = new();
        public Axis XAxis { get; init; } = new();
        public Axis YAxis { get; init; } = new();
        public bool TrendEmpty { get; init; }
        public int TrendCurrentIndex { get; init; }
        public int TrendPointCount { get; init; }
        public List<ISeries> PieSeries { get; init; } = new();
        public bool PieEmpty { get; init; }
        public List<UsageBreakdownRow> ProviderRows { get; init; } = new();
        public List<UsageBreakdownRow> SubKeyRows { get; init; } = new();
    }

    private readonly ObservableCollection<UsageBreakdownRow> _providerRows = new();
    private readonly ObservableCollection<UsageBreakdownRow> _subKeyRows = new();
    private List<UsageBreakdownRow> _providerRowsSnapshot = new();
    private List<UsageBreakdownRow> _subKeyRowsSnapshot = new();
    private string _currentRange = "today";
    private DateTime _lastUpdate = DateTime.MinValue;
    private System.Windows.Threading.DispatcherTimer? _usageDebounceTimer;
    private int _trendCurrentIndex;
    private int _trendPointCount;
    private double _trendContentWidth = 420;

    public UsageView() : this(UsageViewDependencies.CreateRuntime())
    {
    }

    internal UsageView(UsageViewDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        ProvidersGrid.ItemsSource = _providerRows;
        SubKeysGrid.ItemsSource = _subKeyRows;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Refresh();
        _deps.AddUsageAdded(OnUsageAdded);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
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
            _lastUpdate = DateTime.MinValue;
            Refresh();
        };
        _usageDebounceTimer.Start();
    }

    private void Range_OnChecked(object sender, RoutedEventArgs e)
    {
        _lastUpdate = DateTime.MinValue;
        Refresh();
    }

    private void CmbProviderSort_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplySortedRows(_providerRows, _providerRowsSnapshot, GetSortKey(CmbProviderSort));
    }

    private void CmbSubKeySort_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplySortedRows(_subKeyRows, _subKeyRowsSnapshot, GetSortKey(CmbSubKeySort));
    }

    public void Refresh()
    {
        if (TxtCost == null || TxtRequests == null || TxtInputTokens == null || TxtOutputTokens == null)
            return;

        _ = RefreshCoreAsync();
    }

    private async System.Threading.Tasks.Task RefreshCoreAsync()
    {
        var nowLocal = DateTime.Now;
        var range = GetCurrentRange();
        if (range == _currentRange && (nowLocal - _lastUpdate).TotalSeconds < 5)
            return;

        _currentRange = range;
        _lastUpdate = nowLocal;

        var (fromLocal, toLocal, groupBy, rangeLabel) = GetRangeSettings(nowLocal, range);
        var effectiveToLocal = nowLocal < toLocal ? nowLocal : toLocal;
        var fromUtc = fromLocal.ToUniversalTime();
        var toUtc = toLocal.ToUniversalTime();

        UsageSnapshot snapshot;
        try
        {
            snapshot = await System.Threading.Tasks.Task.Run(() =>
                BuildSnapshot(fromUtc, toUtc, fromLocal, toLocal, effectiveToLocal, groupBy, rangeLabel));
        }
        catch (Exception ex)
        {
            DiagnosticLog.WriteException("UsageView", "Usage stats refresh failed", ex);
            await Dispatcher.InvokeAsync(ApplyErrorState);
            return;
        }

        await Dispatcher.InvokeAsync(() => ApplySnapshot(snapshot, nowLocal));
    }

    private static (DateTime FromLocal, DateTime ToLocal, string GroupBy, string RangeLabel) GetRangeSettings(DateTime nowLocal, string range)
    {
        if (range == "today")
        {
            var start = nowLocal.Date;
            return (start, start.AddDays(1), "hour", LocalizedStrings.Instance.Today);
        }

        if (range == "week")
        {
            var dayOfWeek = (int)nowLocal.DayOfWeek;
            if (dayOfWeek == 0) dayOfWeek = 7;
            var start = nowLocal.Date.AddDays(-dayOfWeek + 1);
            return (start, start.AddDays(7), "day", LocalizedStrings.Instance.ThisWeek);
        }

        var monthStart = new DateTime(nowLocal.Year, nowLocal.Month, 1, 0, 0, 0, DateTimeKind.Local);
        return (monthStart, monthStart.AddMonths(1), "day", LocalizedStrings.Instance.ThisMonth);
    }

    private UsageSnapshot BuildSnapshot(
        DateTime fromUtc,
        DateTime toUtc,
        DateTime fromLocal,
        DateTime toLocal,
        DateTime effectiveToLocal,
        string groupBy,
        string rangeLabel)
    {
        var logs = _deps.GetUsageLogsForRange(fromUtc, toUtc);
        var (cost, requests, inputTokens, outputTokens) = _deps.GetUsageStatsForRange(fromUtc, toUtc);

        var successCount = logs.Count(log => IsSuccessStatus(log.Status));
        var cacheHitCount = logs.Count(log => IsCacheHitStatus(log.Status));
        var timeoutCount = logs.Count(log => string.Equals(log.Status, "timeout", StringComparison.OrdinalIgnoreCase));
        var errorCount = Math.Max(0, requests - successCount - timeoutCount);

        var latencySamples = logs
            .Where(log => log.DurationMs > 0 && !IsCacheHitStatus(log.Status))
            .Select(log => (double)log.DurationMs)
            .ToList();
        var avgLatencyMs = latencySamples.Count > 0 ? latencySamples.Average() : 0;
        var avgCostPerRequest = requests > 0 ? cost / requests : 0;
        var avgTokensPerRequest = requests > 0 ? (inputTokens + outputTokens) / requests : 0;
        var effectiveHours = Math.Max((effectiveToLocal - fromLocal).TotalHours, 1d / 60d);
        var requestsPerHour = requests / effectiveHours;

        BuildChartData(logs, fromLocal, toLocal, effectiveToLocal, groupBy, out var lineSeries, out var xAxis, out var yAxis, out var trendEmpty, out var trendCurrentIndex, out var trendPointCount);
        var providers = _deps.GetProviderCatalog();
        BuildPieData(logs, providers, out var pieSeries, out var pieEmpty);

        var subKeys = _deps.GetSubKeyCatalog();

        return new UsageSnapshot
        {
            Cost = cost,
            Requests = requests,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            SuccessCount = successCount,
            CacheHitCount = cacheHitCount,
            ErrorCount = errorCount,
            TimeoutCount = timeoutCount,
            AvgLatencyMs = avgLatencyMs,
            AvgCostPerRequest = avgCostPerRequest,
            RequestsPerHour = requestsPerHour,
            AvgTokensPerRequest = avgTokensPerRequest,
            RangeSummary = string.Format(LocalizedStrings.Instance.UsageRangeSummary, rangeLabel, requests, successCount, cacheHitCount),
            LineSeries = lineSeries,
            XAxis = xAxis,
            YAxis = yAxis,
            TrendEmpty = trendEmpty,
            TrendCurrentIndex = trendCurrentIndex,
            TrendPointCount = trendPointCount,
            PieSeries = pieSeries,
            PieEmpty = pieEmpty,
            ProviderRows = UsageViewLogic.BuildProviderRows(logs, providers),
            SubKeyRows = UsageViewLogic.BuildSubKeyRows(logs, subKeys)
        };
    }

    private void ApplySnapshot(UsageSnapshot snapshot, DateTime nowLocal)
    {
        TxtRangeSummary.Text = snapshot.RangeSummary;
        TxtLastUpdateTime.Text = nowLocal.ToString("HH:mm:ss");

        TxtCost.Text = snapshot.Cost.ToString("F2");
        TxtCostSub.Text = LocalizedStrings.Instance.AvgCostPerRequestLabel + ": " + FormatCurrency(snapshot.AvgCostPerRequest);

        TxtRequests.Text = snapshot.Requests.ToString("N0");
        TxtRequestsSub.Text = LocalizedStrings.Instance.RequestsPerMinuteLabel + ": " + snapshot.RequestsPerHour.ToString("F1", CultureInfo.InvariantCulture);

        TxtInputTokens.Text = FormatTokenCount(snapshot.InputTokens);
        TxtInputTokensSub.Text = LocalizedStrings.Instance.CacheHitRateLabel + ": " + FormatPercent(snapshot.CacheHitCount, snapshot.Requests);

        TxtOutputTokens.Text = FormatTokenCount(snapshot.OutputTokens);
        TxtOutputTokensSub.Text = LocalizedStrings.Instance.AvgTokens + " " + FormatTokenCount(snapshot.AvgTokensPerRequest);

        TxtSuccessRate.Text = FormatPercent(snapshot.SuccessCount, snapshot.Requests);
        TxtCacheHitRate.Text = FormatPercent(snapshot.CacheHitCount, snapshot.Requests);
        TxtErrorRequests.Text = snapshot.ErrorCount.ToString("N0");
        TxtTimeoutRequests.Text = snapshot.TimeoutCount.ToString("N0");
        TxtAvgLatency.Text = FormatLatency(snapshot.AvgLatencyMs);
        TxtAvgCostPerRequest.Text = FormatCurrency(snapshot.AvgCostPerRequest);

        ApplyTrendChart(snapshot);
        ApplyPieChart(snapshot);
        _providerRowsSnapshot = snapshot.ProviderRows;
        _subKeyRowsSnapshot = snapshot.SubKeyRows;
        ApplySortedRows(_providerRows, _providerRowsSnapshot, GetSortKey(CmbProviderSort));
        ApplySortedRows(_subKeyRows, _subKeyRowsSnapshot, GetSortKey(CmbSubKeySort));

        ProvidersGrid.Visibility = snapshot.ProviderRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtNoProviderRows.Visibility = snapshot.ProviderRows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        SubKeysGrid.Visibility = snapshot.SubKeyRows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtNoSubKeyRows.Visibility = snapshot.SubKeyRows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyErrorState()
    {
        TxtRangeSummary.Text = LocalizedStrings.Instance.NoUsageRowsHint;
        TxtLastUpdateTime.Text = "failed";
        TxtCost.Text = "--";
        TxtCostSub.Text = "--";
        TxtRequests.Text = "--";
        TxtRequestsSub.Text = "--";
        TxtInputTokens.Text = "--";
        TxtInputTokensSub.Text = "--";
        TxtOutputTokens.Text = "--";
        TxtOutputTokensSub.Text = "--";
        TxtSuccessRate.Text = "--";
        TxtCacheHitRate.Text = "--";
        TxtErrorRequests.Text = "--";
        TxtTimeoutRequests.Text = "--";
        TxtAvgLatency.Text = "--";
        TxtAvgCostPerRequest.Text = "--";

        ShowEmptyTrendChart();
        ProviderPieChart.Series = new List<ISeries>();
        TxtNoPieData.Visibility = Visibility.Visible;
        _providerRowsSnapshot = new List<UsageBreakdownRow>();
        _subKeyRowsSnapshot = new List<UsageBreakdownRow>();
        ApplySortedRows(_providerRows, _providerRowsSnapshot, GetSortKey(CmbProviderSort));
        ApplySortedRows(_subKeyRows, _subKeyRowsSnapshot, GetSortKey(CmbSubKeySort));
        ProvidersGrid.Visibility = Visibility.Collapsed;
        SubKeysGrid.Visibility = Visibility.Collapsed;
        TxtNoProviderRows.Visibility = Visibility.Visible;
        TxtNoSubKeyRows.Visibility = Visibility.Visible;
    }

    private void ApplyTrendChart(UsageSnapshot snapshot)
    {
        _trendCurrentIndex = snapshot.TrendCurrentIndex;
        _trendPointCount = snapshot.TrendPointCount;

        if (snapshot.TrendEmpty)
        {
            ShowEmptyTrendChart();
            TxtNoTrendData.Visibility = Visibility.Visible;
            TrendChartContent.Width = 420;
            _trendContentWidth = 420;
            Dispatcher.BeginInvoke(new Action(() => TrendChartScrollViewer?.ScrollToHorizontalOffset(0)), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }

        TxtNoTrendData.Visibility = Visibility.Collapsed;
        TokenChart.Series = snapshot.LineSeries;
        TokenChart.XAxes = new List<Axis> { snapshot.XAxis };
        TokenChart.YAxes = new List<Axis> { snapshot.YAxis };
        var pointCount = snapshot.XAxis.Labels?.Count ?? 0;
        _trendContentWidth = pointCount > 0 ? Math.Max(420, pointCount * 52) : 420;
        TrendChartContent.Width = _trendContentWidth;
        TokenChart.LegendPosition = LiveChartsCore.Measure.LegendPosition.Hidden;
        TokenChart.TooltipBackgroundPaint = new SolidColorPaint(SKColor.Parse("#1F2937"));
        TokenChart.TooltipTextPaint = new SolidColorPaint(SKColor.Parse("#E5E7EB"));
        TokenChart.TooltipTextSize = 12;
        CenterTrendOnCurrentTime();
    }

    private void ApplyPieChart(UsageSnapshot snapshot)
    {
        if (snapshot.PieEmpty)
        {
            ProviderPieChart.Series = new List<ISeries>();
            TxtNoPieData.Visibility = Visibility.Visible;
            return;
        }

        TxtNoPieData.Visibility = Visibility.Collapsed;
        ProviderPieChart.Series = snapshot.PieSeries;
        ProviderPieChart.TooltipBackgroundPaint = new SolidColorPaint(SKColor.Parse("#1F2937"));
        ProviderPieChart.TooltipTextPaint = new SolidColorPaint(SKColor.Parse("#E5E7EB"));
        ProviderPieChart.TooltipTextSize = 12;
        ProviderPieChart.LegendTextPaint = new SolidColorPaint(SKColor.Parse("#1D1D1F"));
        ProviderPieChart.LegendTextSize = 14;
        ProviderPieChart.LegendBackgroundPaint = new SolidColorPaint(SKColor.Parse("#F5F5F7"));
        ProviderPieChart.LegendPosition = LiveChartsCore.Measure.LegendPosition.Right;
    }

    private static void ApplyRows(ObservableCollection<UsageBreakdownRow> target, IReadOnlyList<UsageBreakdownRow> source)
    {
        target.Clear();
        foreach (var row in source)
            target.Add(row);
    }

    private static void ApplySortedRows(ObservableCollection<UsageBreakdownRow> target, IReadOnlyList<UsageBreakdownRow> source, string sortKey)
    {
        IEnumerable<UsageBreakdownRow> ordered = sortKey switch
        {
            "requests" => source.OrderByDescending(row => row.RequestCountValue).ThenByDescending(row => row.CostValue),
            "tokens" => source.OrderByDescending(row => row.TokenValue).ThenByDescending(row => row.CostValue),
            _ => source.OrderByDescending(row => row.CostValue).ThenByDescending(row => row.RequestCountValue)
        };

        var ranked = ordered.Select((row, index) => new UsageBreakdownRow
        {
            Rank = index + 1,
            TargetId = row.TargetId,
            Name = row.Name,
            Subtitle = row.Subtitle,
            RequestCountValue = row.RequestCountValue,
            TokenValue = row.TokenValue,
            CostValue = row.CostValue,
            ShareValue = row.ShareValue,
            ShareDisplay = row.ShareDisplay,
            RequestCountDisplay = row.RequestCountDisplay,
            TokenDisplay = row.TokenDisplay,
            CostDisplay = row.CostDisplay
        }).ToList();

        ApplyRows(target, ranked);
    }

    private void BtnProviderLogs_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: UsageBreakdownRow row }) return;
        NavigateToLogs(new UsageLogFilterRequest
        {
            ProviderId = row.TargetId,
            ProviderName = row.Name
        });
    }

    private void BtnSubKeyLogs_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: UsageBreakdownRow row }) return;
        NavigateToLogs(new UsageLogFilterRequest
        {
            SubKeyId = row.TargetId,
            SubKeyName = row.Name
        });
    }

    private void NavigateToLogs(UsageLogFilterRequest filter)
    {
        if (Window.GetWindow(this) is MainWindow mainWindow)
            mainWindow.NavigateToLogs(filter);
    }

    private static string GetSortKey(System.Windows.Controls.ComboBox? comboBox)
    {
        return (comboBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? "cost";
    }

    private static void BuildChartData(
        IReadOnlyList<UsageLog> logs,
        DateTime fromLocal,
        DateTime toLocal,
        DateTime effectiveToLocal,
        string groupBy,
        out List<ISeries> lineSeries,
        out Axis xAxis,
        out Axis yAxis,
        out bool trendEmpty,
        out int trendCurrentIndex,
        out int trendPointCount)
    {
        var timePoints = new List<DateTime>();
        var current = fromLocal;
        while (current < toLocal)
        {
            timePoints.Add(current);
            current = groupBy == "hour" ? current.AddHours(1) : current.AddDays(1);
        }

        var grouped = logs
            .GroupBy(log => groupBy == "hour"
                ? new DateTime(log.CreatedAt.ToLocalTime().Year, log.CreatedAt.ToLocalTime().Month, log.CreatedAt.ToLocalTime().Day, log.CreatedAt.ToLocalTime().Hour, 0, 0)
                : log.CreatedAt.ToLocalTime().Date)
            .ToDictionary(group => group.Key, group => new
            {
                Input = group.Sum(item => item.InputTokens),
                Output = group.Sum(item => item.OutputTokens)
            });

        var inputValues = new List<double>();
        var outputValues = new List<double>();
        var labels = new List<string>();
        trendPointCount = timePoints.Count;
        foreach (var point in timePoints)
        {
            var key = groupBy == "hour" ? point : point.Date;
            if (grouped.TryGetValue(key, out var value))
            {
                inputValues.Add(value.Input);
                outputValues.Add(value.Output);
            }
            else
            {
                inputValues.Add(0);
                outputValues.Add(0);
            }

            labels.Add(groupBy == "hour" ? point.ToString("HH:00") : point.ToString("MM-dd"));
        }

        trendCurrentIndex = 0;
        if (timePoints.Count > 0)
        {
            var currentBucket = groupBy == "hour"
                ? new DateTime(effectiveToLocal.Year, effectiveToLocal.Month, effectiveToLocal.Day, effectiveToLocal.Hour, 0, 0)
                : effectiveToLocal.Date;
            trendCurrentIndex = timePoints.FindIndex(point => point == currentBucket);
            if (trendCurrentIndex < 0)
                trendCurrentIndex = Math.Min(timePoints.Count - 1, Math.Max(0, groupBy == "hour"
                    ? (int)Math.Floor((effectiveToLocal - fromLocal).TotalHours)
                    : (int)Math.Floor((effectiveToLocal.Date - fromLocal.Date).TotalDays)));
        }

        if (inputValues.Count == 0 || (inputValues.All(value => value == 0) && outputValues.All(value => value == 0)))
        {
            lineSeries = new List<ISeries>();
            xAxis = new Axis
            {
                Labels = new[] { LocalizedStrings.Instance.NoData },
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#6B7280"))
            };
            yAxis = new Axis { MinLimit = 0, MaxLimit = 100 };
            trendEmpty = true;
            return;
        }

        lineSeries = new List<ISeries>
        {
            new LineSeries<double>
            {
                Values = inputValues,
                Fill = new LinearGradientPaint(new SKColor(52, 199, 89, 80), new SKColor(52, 199, 89, 10), new SKPoint(0.5f, 0), new SKPoint(0.5f, 1)),
                Stroke = new SolidColorPaint(SKColor.Parse("#34C759")) { StrokeThickness = 2 },
                GeometrySize = 0,
                LineSmoothness = 0.25
            },
            new LineSeries<double>
            {
                Values = outputValues,
                Fill = new LinearGradientPaint(new SKColor(255, 149, 0, 80), new SKColor(255, 149, 0, 10), new SKPoint(0.5f, 0), new SKPoint(0.5f, 1)),
                Stroke = new SolidColorPaint(SKColor.Parse("#FF9500")) { StrokeThickness = 2 },
                GeometrySize = 3,
                GeometryStroke = new SolidColorPaint(SKColor.Parse("#FF9500")) { StrokeThickness = 2 },
                GeometryFill = new SolidColorPaint(SKColor.Parse("#FFFFFF")),
                LineSmoothness = 0.25
            }
        };

        var maxValue = Math.Max(inputValues.DefaultIfEmpty(0).Max(), outputValues.DefaultIfEmpty(0).Max());
        if (maxValue <= 0) maxValue = 100;

        xAxis = new Axis
        {
            Labels = labels,
            LabelsRotation = groupBy == "hour" ? 0 : 24,
            TextSize = 12,
            Padding = new LiveChartsCore.Drawing.Padding(6, 0, 6, 18),
            LabelsPaint = new SolidColorPaint(SKColor.Parse("#4B5563")),
            SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#E5E7EB")) { StrokeThickness = 1 }
        };

        yAxis = new Axis
        {
            TextSize = 10,
            Padding = new LiveChartsCore.Drawing.Padding(0, 0, 8, 0),
            LabelsPaint = new SolidColorPaint(SKColor.Parse("#9CA3AF")),
            SeparatorsPaint = new SolidColorPaint(SKColor.Parse("#E5E7EB")) { StrokeThickness = 1 },
            Labeler = value => FormatTokenCount((long)value),
            MinLimit = 0,
            MaxLimit = maxValue * 1.1
        };

        trendEmpty = false;
    }

    private static void BuildPieData(
        IReadOnlyList<UsageLog> logs,
        IReadOnlyDictionary<string, Provider> providers,
        out List<ISeries> pieSeries,
        out bool pieEmpty)
    {
        var grouped = logs
            .GroupBy(log => log.ProviderId)
            .Select(group => new
            {
                ProviderId = group.Key,
                Requests = group.Count()
            })
            .Where(item => item.Requests > 0)
            .OrderByDescending(item => item.Requests)
            .ToList();

        if (grouped.Count == 0)
        {
            pieSeries = new List<ISeries>();
            pieEmpty = true;
            return;
        }

        var palette = new[] { "#34C759", "#0071E3", "#FF9500", "#6366F1", "#F43F5E", "#14B8A6", "#A855F7", "#F59E0B" };
        var total = grouped.Sum(item => item.Requests);
        pieSeries = new List<ISeries>();
        for (var index = 0; index < grouped.Count; index++)
        {
            var item = grouped[index];
            var color = SKColor.Parse(palette[index % palette.Length]);
            pieSeries.Add(new PieSeries<double>
            {
                Name = providers.TryGetValue(item.ProviderId, out var provider) ? provider.Name : item.ProviderId,
                Values = new[] { (double)item.Requests },
                Fill = new SolidColorPaint(color),
                Stroke = new SolidColorPaint(SKColor.Parse("#FFFFFF")) { StrokeThickness = 2 },
                OuterRadiusOffset = 3,
                DataLabelsSize = 11,
                DataLabelsPaint = new SolidColorPaint(SKColor.Parse("#1D1D1F")),
                DataLabelsFormatter = point => total > 0 ? $"{point.Coordinate.PrimaryValue / total * 100:F1}%" : "0%"
            });
        }

        pieEmpty = false;
    }

    private void ShowEmptyTrendChart()
    {
        TokenChart.Series = new List<ISeries>();
        TokenChart.XAxes = new List<Axis>
        {
            new Axis
            {
                Labels = new[] { LocalizedStrings.Instance.NoData },
                LabelsPaint = new SolidColorPaint(SKColor.Parse("#6B7280"))
            }
        };
        TokenChart.YAxes = new List<Axis> { new Axis { MinLimit = 0, MaxLimit = 100 } };
    }

    private void CenterTrendOnCurrentTime()
    {
        if (TrendChartScrollViewer == null)
            return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            var viewportWidth = TrendChartScrollViewer.ViewportWidth;
            if (viewportWidth <= 0)
                viewportWidth = TrendChartScrollViewer.ActualWidth;

            if (viewportWidth <= 0 || _trendPointCount <= 0 || _trendContentWidth <= viewportWidth)
            {
                TrendChartScrollViewer.ScrollToHorizontalOffset(0);
                return;
            }

            var slotWidth = _trendContentWidth / Math.Max(1, _trendPointCount);
            var targetCenter = ((_trendCurrentIndex + 0.5) * slotWidth);
            var maxOffset = Math.Max(0, _trendContentWidth - viewportWidth);
            var targetOffset = Math.Max(0, Math.Min(maxOffset, targetCenter - (viewportWidth / 2)));
            TrendChartScrollViewer.ScrollToHorizontalOffset(targetOffset);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void TrendChartScrollViewer_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer scrollViewer)
            return;

        if (scrollViewer.ExtentWidth <= scrollViewer.ViewportWidth)
            return;

        scrollViewer.ScrollToHorizontalOffset(scrollViewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private string GetCurrentRange()
    {
        if (RbToday?.IsChecked == true) return "today";
        if (RbWeek?.IsChecked == true) return "week";
        return "month";
    }

    private static bool IsSuccessStatus(string status)
    {
        return string.Equals(status, "success", StringComparison.OrdinalIgnoreCase)
            || IsCacheHitStatus(status);
    }

    private static bool IsCacheHitStatus(string status)
    {
        return string.Equals(status, "cache-hit", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatTokenCount(long tokens)
    {
        if (tokens >= 1_000_000) return (tokens / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture) + "M";
        if (tokens >= 1_000) return (tokens / 1_000.0).ToString("F1", CultureInfo.InvariantCulture) + "K";
        return tokens.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string FormatPercent(int value, int total)
    {
        return total > 0 ? FormatPercent(value / (double)total) : "0%";
    }

    private static string FormatPercent(double value)
    {
        return (value * 100).ToString("F1", CultureInfo.InvariantCulture) + "%";
    }

    private static string FormatLatency(double milliseconds)
    {
        return milliseconds > 0 ? Math.Round(milliseconds).ToString(CultureInfo.InvariantCulture) + " ms" : "--";
    }

    private static string FormatCurrency(decimal value)
    {
        return "$" + value.ToString("F4", CultureInfo.InvariantCulture);
    }
}
