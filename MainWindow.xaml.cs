using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ApiCargo.Helpers;
using ApiCargo.Resources;
using ApiCargo.Views;
using ApiCargo.ViewModels;
using System.IO;
using System.Drawing;
using System.Text.Json;
using System.Diagnostics;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo;

public partial class MainWindow : Window
{
    private readonly MainWindowDependencies _deps;
    private static readonly HttpClient HealthClient = new() { Timeout = TimeSpan.FromSeconds(3) };
    private DispatcherTimer? _apiHealthTimer;
    private DispatcherTimer? _refreshTimer;
    private Action<bool>? _proxyStateChangedHandler;
    private EventHandler? _lockStateChangedHandler;
    
    // 系统托盘
    private System.Windows.Forms.NotifyIcon? _notifyIcon;

    public MainWindow() : this(MainWindowDependencies.CreateRuntime())
    {
    }

    internal MainWindow(MainWindowDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        ContentArea.Content = _deps.Navigation.NavigateTo("Providers");
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        Closed += MainWindow_Closed;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        InitializeTrayIcon();
        var port = _deps.LoadSettings().Port;
        try
        {
            _deps.StartProxy(port);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.ProxyStartFailed + "\n\n" + ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        SetRunning(_deps.IsProxyRunning());
        _proxyStateChangedHandler = _ => Dispatcher.Invoke(() =>
        {
            SetRunning(_deps.IsProxyRunning());
            if (_deps.IsProxyRunning()) StartApiHealthCheck(); else StopApiHealthCheck();
        });
        _deps.AddProxyStateChanged(_proxyStateChangedHandler);
        if (_deps.IsProxyRunning()) StartApiHealthCheck();
        _lockStateChangedHandler = (_, _) => Dispatcher.Invoke(UpdateLockButton);
        _deps.AddLockStateChanged(_lockStateChangedHandler);
        UpdateLockButton();
        StartRefreshTimer();
        
        // 延迟 3 秒后检查更新（避免启动时卡顿）
        _ = Task.Run(async () =>
        {
            await Task.Delay(3000);
            await Dispatcher.InvokeAsync(async () => await CheckForUpdateAsync());
        });
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        if (_proxyStateChangedHandler != null)
            _deps.RemoveProxyStateChanged(_proxyStateChangedHandler);
        if (_lockStateChangedHandler != null)
            _deps.RemoveLockStateChanged(_lockStateChangedHandler);
        _apiHealthTimer?.Stop();
        _refreshTimer?.Stop();
    }

    /// <summary>初始化系统托盘图标</summary>
    private void InitializeTrayIcon()
    {
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "ApiCargo - AI 智能路由",
            Visible = true
        };
        
        // 加载图标
        try
        {
            var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "apicargo.ico");
            if (System.IO.File.Exists(iconPath))
            {
                using var stream = System.IO.File.OpenRead(iconPath);
                _notifyIcon.Icon = new System.Drawing.Icon(stream);
            }
            else
            {
                _notifyIcon.Icon = System.Drawing.SystemIcons.Application;
            }
        }
        catch
        {
            _notifyIcon.Icon = System.Drawing.SystemIcons.Application;
        }
        
        // 双击显示窗口
        _notifyIcon.DoubleClick += (_, _) => ShowFromTray();
        
        // 右键菜单
        var contextMenu = new System.Windows.Forms.ContextMenuStrip();
        var showItem = new System.Windows.Forms.ToolStripMenuItem("显示 ApiCargo", null, (_, _) => ShowFromTray());
        var exitItem = new System.Windows.Forms.ToolStripMenuItem("退出", null, (_, _) => ExitApp());
        contextMenu.Items.Add(showItem);
        contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        contextMenu.Items.Add(exitItem);
        _notifyIcon.ContextMenuStrip = contextMenu;
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApp()
    {
        _notifyIcon?.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>
    /// 在程式呼叫 <see cref="System.Windows.Application.Shutdown"/> 等流程關閉主視窗時，主視窗可能已不再符合 WPF 對 Owner「必須曾顯示過」的要求，直接設 Owner 會拋錯。
    /// </summary>
    private static void SafeSetDialogOwner(Window dialog, Window? owner)
    {
        if (owner == null) return;
        try
        {
            dialog.Owner = owner;
        }
        catch (InvalidOperationException)
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var s = _deps.LoadSettings();
        var closeBehavior = MainWindowLogic.GetCloseBehavior(s);
        if (!string.IsNullOrEmpty(closeBehavior))
        {
            if (closeBehavior == "Exit")
                DoExit();
            else
            {
                e.Cancel = true;
                Hide();
                _notifyIcon?.ShowBalloonTip(2000, "ApiCargo", "程序已最小化到托盘", System.Windows.Forms.ToolTipIcon.Info);
            }
            return;
        }

        var dlg = _deps.CreateCloseChoiceWindow();
        SafeSetDialogOwner(dlg, this);
        if (dlg.ShowDialog() != true)
        {
            e.Cancel = true;
            return;
        }

        if (dlg.DontAskAgain)
        {
            s.CloseWindowDontAskAgain = true;
            s.CloseWindowAction = dlg.ChosenExit ? "Exit" : "MinimizeToTray";
            _deps.SaveSettings(s);
        }

        if (dlg.ChosenExit)
            DoExit();
        else
        {
            e.Cancel = true;
            Hide();
            _notifyIcon?.ShowBalloonTip(2000, "ApiCargo", "程序已最小化到托盘", System.Windows.Forms.ToolTipIcon.Info);
        }
    }

    private void DoExit()
    {
        _notifyIcon?.Dispose();
        _notifyIcon = null;
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>定时刷新当前页数据（间隔较长，主要兜底；实时依赖 UsageAdded 事件）。</summary>
    private void StartRefreshTimer()
    {
        _refreshTimer?.Stop();
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(8) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (ContentArea?.Content is IRefreshablePage page)
                page.Refresh();
        };
        _refreshTimer.Start();
    }

    /// <summary>供设置页在设置/变更密码后更新锁定按钮显示。</summary>
    public void UpdateLockButton()
    {
        var s = _deps.LoadSettings();
        var showLock = MainWindowLogic.ShouldShowLockButton(s);
        if (BtnLockUnlock == null) return;
        BtnLockUnlock.Visibility = showLock ? Visibility.Visible : Visibility.Collapsed;
        BtnLockUnlock.Content = _deps.IsLocked() ? LocalizedStrings.Instance.Unlock : LocalizedStrings.Instance.Lock;
    }

    private void BtnStartProxy_OnClick(object sender, RoutedEventArgs e)
    {
        var port = _deps.LoadSettings().Port;
        try
        {
            _deps.StartProxy(port);
            SetRunning(true);
            StartApiHealthCheck();
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.ProxyStartFailed + "\n\n" + ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            SetRunning(false);
        }
    }

    private void BtnLockUnlock_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked())
        {
            var dlg = _deps.CreateUnlockWindow();
            SafeSetDialogOwner(dlg, this);
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.EnteredPassword)) return;
            var s = _deps.LoadSettings();
            if (!ApiCargo.Helpers.PasswordHashHelper.VerifyPassword(dlg.EnteredPassword!, s.LockPasswordSalt ?? "", s.LockPasswordHash ?? ""))
            {
                MessageBox.Show(LocalizedStrings.Instance.WrongPassword, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _deps.SetLocked(false);
        }
        else
        {
            _deps.SetLocked(true);
        }
        UpdateLockButton();
    }

    private void StartApiHealthCheck()
    {
        _apiHealthTimer?.Stop();
        _apiHealthTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _apiHealthTimer.Tick += async (_, _) => await ProbeApiAsync();
        _apiHealthTimer.Start();
        _ = ProbeApiAsync(); // 立即探一次
    }

    private void StopApiHealthCheck()
    {
        _apiHealthTimer?.Stop();
        _apiHealthTimer = null;
        SetApiStatus(null, null);
    }

    private async Task ProbeApiAsync()
    {
        var port = _deps.LoadSettings().Port;
        if (!_deps.IsProxyRunning())
        {
            SetApiStatus(null, null);
            return;
        }
        Dispatcher.Invoke(() => SetApiStatus(LocalizedStrings.Instance.ApiStatusChecking, isOk: null));
        try
        {
            var resp = await HealthClient.GetAsync($"http://localhost:{port}/health").ConfigureAwait(false);
            var ok = resp.IsSuccessStatusCode;
            await Dispatcher.InvokeAsync(() => SetApiStatus(ok ? LocalizedStrings.Instance.ApiStatusOk : LocalizedStrings.Instance.ApiStatusFail, ok));
        }
        catch
        {
            await Dispatcher.InvokeAsync(() => SetApiStatus(LocalizedStrings.Instance.ApiStatusFail, false));
        }
    }

    private void SetApiStatus(string? text, bool? isOk)
    {
        if (ApiStatusBadge == null || ApiStatusText == null) return;
        var gray = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
        if (text == null) { ApiStatusText.Text = LocalizedStrings.Instance.ApiStatusOff; ApiStatusBadge.Background = gray; return; }
        ApiStatusText.Text = text;
        ApiStatusBadge.Background = isOk == true
            ? (System.Windows.Media.Brush)FindResource("SuccessBrush")
            : isOk == false
                ? (System.Windows.Media.Brush)FindResource("ErrorBrush")
                : gray;
    }

    private void NavButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag)
            NavigateTo(tag);
    }

    private void NavigateTo(string page)
    {
        ContentArea.Content = _deps.Navigation.NavigateTo(page);
    }

    /// <summary>從用量頁帶篩選條件跳轉到日誌頁。</summary>
    public void NavigateToLogs(UsageLogFilterRequest filter)
    {
        ContentArea.Content = _deps.Navigation.NavigateToLogs(filter);
    }

    /// <summary>重新加载当前页（切换语言后调用以使整页文案更新）</summary>
    public void RefreshCurrentPage()
    {
        NavigateTo(_deps.Navigation.CurrentPage);
        SetRunning(_deps.IsProxyRunning()); // 右上角「运行中/已停止」随语言更新
    }

    private void BtnFeedback_OnClick(object sender, RoutedEventArgs e)
    {
        var issueUrl = RepositoryLinks.NewIssue;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(issueUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                (LocalizedStrings.Instance.IsEnglish
                    ? $"Could not open the browser. Please report issues at:\n{issueUrl}"
                    : $"无法打开浏览器，请在以下地址反馈问题：\n{issueUrl}") + "\n\n" + ex.Message,
                LocalizedStrings.Instance.Tip,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private void BtnAbout_OnClick(object sender, RoutedEventArgs e)
    {
        var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        var L = LocalizedStrings.Instance;
        MessageBox.Show(
            $"{L.AppName}\n{L.VersionLabel} {ver?.ToString(3) ?? "1.0.0"}\n\n{L.AboutMessage}\n\n{L.AboutTrademarkDisclaimer}",
            L.About,
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    /// <summary>供服务控制更新状态列</summary>
    public void SetRunning(bool running)
    {
        if (StatusBadge != null && StatusText != null)
        {
            StatusBadge.Background = running ? (System.Windows.Media.Brush)FindResource("SuccessBrush") : (System.Windows.Media.Brush)FindResource("SecondaryTextBrush");
            StatusText.Text = running ? LocalizedStrings.Instance.StatusRunning : LocalizedStrings.Instance.StatusStopped;
        }
        if (BtnStartProxy != null)
        {
            BtnStartProxy.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
            BtnStartProxy.Content = LocalizedStrings.Instance.StartProxy;
        }
        if (!running) StopApiHealthCheck();
    }

    /// <summary>检查 GitHub 更新</summary>
    private async Task CheckForUpdateAsync()
    {
        try
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "ApiCargo/1.0.1");
            client.Timeout = TimeSpan.FromSeconds(5);

            var json = await client.GetStringAsync(RepositoryLinks.LatestReleaseApi);

            var doc = JsonDocument.Parse(json);
            var tagName = doc.RootElement.GetProperty("tag_name").GetString() ?? "v1.0.0";
            var htmlUrl = doc.RootElement.GetProperty("html_url").GetString() ?? "";
            var body = doc.RootElement.GetProperty("body").GetString() ?? "";

            var latest = Version.Parse(tagName.TrimStart('v'));
            var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

            if (latest > current)
            {
                var L = LocalizedStrings.Instance;
                var result = MessageBox.Show(
                    $"{L.AppName}\n\n{L.NewVersionAvailable}: {tagName}\n\n" +
                    $"{body.Substring(0, Math.Min(150, body.Length))}...\n\n" +
                    L.GoToDownload,
                    L.UpdateCheck,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information
                );

                if (result == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(htmlUrl) { UseShellExecute = true });
                }
            }
        }
        catch
        {
            // 静默失败，不影响用户使用
        }
    }
}
