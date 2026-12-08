using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Markup;
using ApiCargo.Helpers;
using ApiCargo.Services;
using ApiCargo.Views;
using Microsoft.Extensions.DependencyInjection;
using MessageBox = System.Windows.MessageBox;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;

namespace ApiCargo;

public partial class App : System.Windows.Application
{
    private AppCompositionRoot? _compositionRoot;

    private static IServiceProvider? _rootServiceProvider;

    /// <summary>根容器；设计器/无宿主路径下为 null，<see cref="MainWindowDependencies.CreateRuntime"/> 等可回退到静态投影。</summary>
    internal static IServiceProvider? RootServiceProvider => _rootServiceProvider;

    internal static void SetRootServiceProvider(IServiceProvider? provider) => _rootServiceProvider = provider;

    public App()
    {
        Exit += (_, _) =>
        {
            StopHostsOnExit();
            try { _compositionRoot?.Dispose(); } catch { }
            SetRootServiceProvider(null);
            _startupContext = null;
        };
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            DiagnosticLog.WriteException("Crash", "未处理异常 (UI 线程)", e.Exception);
            ShowCrashMessage(e.Exception);
            Shutdown(1);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                DiagnosticLog.WriteException("Crash", "未处理异常 (非 UI，IsTerminating=" + e.IsTerminating + ")", ex);
                ShowCrashMessage(ex);
            }
            else
                try { MessageBox.Show("程序发生异常，请重启。详情见 diagnostic.log。", "ApiCargo 错误", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
            StopHostsOnExit();
            Environment.Exit(1);
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            try { DiagnosticLog.WriteException("Crash", "未观察到的 Task 异常", e.Exception); } catch { }
        };
    }

    private static void ShowCrashMessage(Exception ex)
    {
        try
        {
            var logPath = DiagnosticLog.GetLogFilePath();
            var msg = ex.GetType().Name + ": " + ex.Message;
            if (ex.InnerException != null)
                msg += "\n内部: " + ex.InnerException.Message;
            msg += "\n\n完整堆栈已写入: " + logPath;
            MessageBox.Show(msg, "ApiCargo 遇到错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            try { MessageBox.Show("程序发生异常，请重启。请查看 diagnostic.log（exe 同目录或 %LocalAppData%\\ApiCargo）", "ApiCargo 错误", MessageBoxButton.OK, MessageBoxImage.Error); } catch { }
        }
    }

    // Compatibility projection: single snapshot + forwarding properties (CreateRuntime / designer). Production uses DI.
    private static AppStartupContext? _startupContext;

    /// <summary>与根容器一致的启动快照；未启动或未应用时为 null。</summary>
    public static AppStartupContext? StartupContext => _startupContext;

    public static DatabaseService Database => _startupContext!.Database;
    public static ProviderRepository ProviderRepo => _startupContext!.ProviderRepo;
    public static ProviderModelRepository ModelRepo => _startupContext!.ModelRepo;
    public static SubKeyRepository SubKeyRepo => _startupContext!.SubKeyRepo;
    public static ProxyMemoryBankRepository ProxyMemoryBankRepo => _startupContext!.ProxyMemoryBankRepo;
    public static ProxyMemoryBankService ProxyMemoryBankService => _startupContext!.ProxyMemoryBankService;
    public static MemoryBankSidecarStatsRepository MemoryBankSidecarStatsRepo => _startupContext!.MemoryBankSidecarStatsRepo;
    public static UsageLogRepository UsageLogRepo => _startupContext!.UsageLogRepo;
    public static RequestLogRepository RequestLogRepo => _startupContext!.RequestLogRepo;
    public static CompressionLogRepository CompressionLogRepo => _startupContext!.CompressionLogRepo;
    public static SettingsService SettingsService => _startupContext!.SettingsService;
    public static ProxyService ProxyService => _startupContext!.ProxyService;
    public static BackupService BackupService => _startupContext!.BackupService;
    public static RoutingLogRepository RoutingLogRepo => _startupContext!.RoutingLogRepo;
    public static CompressionSettingsRepository CompressionSettingsRepo => _startupContext!.CompressionSettingsRepo;
    public static ProviderCooldownService CooldownService => _startupContext!.CooldownService;
    public static CircuitBreakerService CircuitBreakerService => _startupContext!.CircuitBreakerService;
    public static ProviderHealthService ProviderHealthService => _startupContext!.ProviderHealthService;
    public static ProviderLoadTracker LoadTracker => _startupContext!.LoadTracker;
    public static ProviderRpmTracker RpmTracker => _startupContext!.RpmTracker;
    public static ResponseCacheService SmartCache => _startupContext!.SmartCache;
    public static AlertService AlertService => _startupContext!.AlertService;
    public static TokenRateLimitService TokenRateLimitService => _startupContext!.TokenRateLimitService;
    public static RetryPolicyService RetryPolicyService => _startupContext!.RetryPolicyService;
    public static TokenMonitorService TokenMonitor => _startupContext!.TokenMonitor;
    public static PromptCompressionService PromptCompression => _startupContext!.PromptCompression;
    /// <summary>管理 API 宿主，端口可配置，默认 8082，供 MCP Server 等调用。</summary>
    public static ManagementApiHost? ManagementApiHost => _startupContext?.ManagementApiHost;

    public static ApiCargo.Services.AgentHub.AgentRegistry? AgentRegistry => _startupContext?.AgentRegistry;
    public static ApiCargo.Services.AgentHub.TaskRepository? TaskRepository => _startupContext?.TaskRepository;
    public static ApiCargo.Services.AgentHub.TaskScheduler? TaskScheduler => _startupContext?.TaskScheduler;
    public static ApiCargo.Services.AgentHub.MentionRouter? MentionRouter => _startupContext?.MentionRouter;

    /// <summary>兼容投影：锁状态真正归属 ILockStateService。</summary>
    public static bool IsLocked => TryGetLockStateService()?.IsLocked ?? false;

    /// <summary>兼容投影：锁事件真正归属 ILockStateService。</summary>
    public static event EventHandler? LockStateChanged
    {
        add
        {
            var lockState = TryGetLockStateService();
            if (lockState != null && value != null)
                lockState.LockStateChanged += value;
        }
        remove
        {
            var lockState = TryGetLockStateService();
            if (lockState != null && value != null)
                lockState.LockStateChanged -= value;
        }
    }

    public static void SetLocked(bool locked)
    {
        TryGetLockStateService()?.SetLocked(locked);
    }

    private static ILockStateService? TryGetLockStateService()
        => (Current as App)?._compositionRoot?.Services.GetService<ILockStateService>();

    /// <summary>在启动早期同步加载主题，再创建窗口，避免 PrimaryBgBrush 等资源尚未就绪。</summary>
    private void LoadTheme()
    {
        var rd = (ResourceDictionary)Resources;
        ResourceDictionary? theme = null;
        try
        {
            var baseDir = AppContext.BaseDirectory ?? ".";
            var themePath = Path.GetFullPath(Path.Combine(baseDir, "Themes", "Colors.xaml"));
            if (File.Exists(themePath))
            {
                var xaml = File.ReadAllText(themePath);
                theme = (ResourceDictionary)XamlReader.Parse(xaml);
            }
        }
        catch (Exception ex) { try { DiagnosticLog.Write("Theme", "Load from file failed: " + ex.Message, ex); } catch { } }
        if (theme == null)
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var name = asm.GetName().Name + ".Themes.Colors.xaml";
                using var stream = asm.GetManifestResourceStream(name);
                if (stream != null)
                    theme = (ResourceDictionary)XamlReader.Load(stream);
            }
            catch (Exception ex) { try { DiagnosticLog.Write("Theme", "Load from resource failed: " + ex.Message, ex); } catch { } }
        }
        try
        {
            if (theme != null)
                rd.MergedDictionaries.Add(theme);
            else
                rd.MergedDictionaries.Add(CreateFallbackTheme());
        }
        catch (Exception ex)
        {
            try { DiagnosticLog.Write("Theme", "Add theme failed: " + ex.Message, ex); } catch { }
            try { rd.MergedDictionaries.Add(CreateFallbackTheme()); } catch { }
        }
    }

    /// <summary>当外部主题文件和嵌入资源都不可用时，提供最小可用的兜底主题。</summary>
    private static ResourceDictionary CreateFallbackTheme()
    {
        var d = new ResourceDictionary();
        d["PrimaryBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF7));
        d["CardBgBrush"] = new SolidColorBrush(Colors.White);
        d["BorderBrush"] = new SolidColorBrush(Color.FromRgb(0xD1, 0xD1, 0xD6));
        d["PrimaryTextBrush"] = new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F));
        d["SecondaryTextBrush"] = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x73));
        d["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x71, 0xE3));
        d["SuccessBrush"] = new SolidColorBrush(Color.FromRgb(0x34, 0xC7, 0x59));
        d["ErrorBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30));
        d["WarningBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0x95, 0x00));
        d["TableHeaderBrush"] = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xED));
        d["ProblemRowBgBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0xEE));
        d["ProblemRowBorderBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xCD, 0xD2));
        return d;
    }

    /// <summary>显示启动阶段错误，并附带诊断日志位置。</summary>
    private static void ShowStartupError(string stage, Exception ex)
    {
        try { DiagnosticLog.WriteException("Startup", stage, ex); } catch { }
        var logPath = "";
        try { logPath = DiagnosticLog.GetLogFilePath(); } catch { logPath = "exe 同目录或 %LocalAppData%\\ApiCargo 下的 diagnostic.log"; }
        var msg = $"{ex.GetType().Name}: {ex.Message}";
        if (ex.InnerException != null)
            msg += $"\n内部: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";
        msg += $"\n\n完整堆栈已写入:\n{logPath}";
        MessageBox.Show(msg, "ApiCargo 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void StopHostsOnExit()
    {
        try
        {
            var rootHost = _compositionRoot?.Host;
            if (rootHost == null)
            {
                return;
            }

            Task.Run(() => rootHost.StopAsync()).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            try { DiagnosticLog.WriteException("Shutdown", "停止本地 Host 失败", ex); } catch { }
        }
    }

    /// <summary>供无 <see cref="RootServiceProvider"/> 的 CreateRuntime 回退与设计器路径；生产启动逻辑应使用 <see cref="AppStartupContext"/> / DI。</summary>
    private static void ApplyStartupContext(AppStartupContext context) => _startupContext = context;

    private async void App_OnStartup(object sender, StartupEventArgs e)
    {
        try
        {
            LoadTheme();
            AppCompositionRoot compositionRoot;
            AppStartupContext startupContext;
            try
            {
                AppStartupComposer.PrepareEnvironment();
            }
            catch (Exception ex)
            {
                ShowStartupError("应用数据目录初始化失败", ex);
                Shutdown(1);
                return;
            }
            try
            {
                compositionRoot = AppStartupComposer.ComposeRoot();
                _compositionRoot = compositionRoot;
                SetRootServiceProvider(compositionRoot.Services);
                startupContext = compositionRoot.StartupContext;
                ApplyStartupContext(startupContext);
            }
            catch (Exception ex)
            {
                ShowStartupError("数据库/服务初始化失败", ex);
                Shutdown(1);
                return;
            }

            var settings = startupContext.Settings;
            ApiCargo.Resources.LocalizedStrings.Instance.Language = settings.Language ?? "zh-CN";
            if (!settings.EulaAccepted)
            {
                var eulaWindow = compositionRoot.Services.GetRequiredService<EulaWindow>();
                eulaWindow.ShowDialog();
                if (eulaWindow.UserAccepted != true)
                {
                    Shutdown();
                    return;
                }
                settings.EulaAccepted = true;
                startupContext.SettingsService.Save(settings);
            }

            try
            {
                var main = compositionRoot.Services.GetRequiredService<MainWindow>();
                MainWindow = main;
                main.Show();
                // 延迟置前：EULA 关闭后立即 Activate 在部分系统上可能无效，延后一帧并用 Topmost 强制弹出。
                main.Loaded += (_, _) =>
                {
                    main.Activate();
                    main.Topmost = true;
                    main.Topmost = false;
                };
                main.Activate();
                await compositionRoot.Host.StartAsync();
                startupContext.BackupService.RefreshAutoBackup();
            }
            catch (Exception ex)
            {
                ShowStartupError("启动主窗口失败", ex);
                Shutdown(1);
            }
        }
        catch (Exception ex)
        {
            ShowStartupError("启动过程未捕获异常", ex);
            Shutdown(1);
        }
    }
}


