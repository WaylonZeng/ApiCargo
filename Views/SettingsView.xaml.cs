using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Navigation;
using ApiCargo.Helpers;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.Services;
using Microsoft.Win32;
using MessageBox = System.Windows.MessageBox;
using Application = System.Windows.Application;
using FolderBrowserDialog = System.Windows.Forms.FolderBrowserDialog;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace ApiCargo.Views;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    private readonly SettingsViewDependencies _deps;
    private bool _managementTokenVisible;
    private bool _isApplyingSettings;
    private string _defaultBackupFolder = "";

    public SettingsView() : this(SettingsViewDependencies.CreateRuntime())
    {
    }

    internal SettingsView(SettingsViewDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // 在背景线程加载设置（避免 DB 读取阻塞 UI），再回到 UI 线程套用
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                var s = _deps.LoadSettings();
                var comp = _deps.GetCompressionSettings();
                var defaultBackupFolder = _deps.GetDefaultBackupFolder();
                Dispatcher.Invoke(() =>
                {
                    ApplySettings(s, comp, defaultBackupFolder);
                    CheckMcpStatus();
                });
            });
        };
        _deps.AddLockStateChanged(OnLockStateChanged);
        Unloaded += (_, _) => _deps.RemoveLockStateChanged(OnLockStateChanged);
    }

    private void OnLockStateChanged(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(UpdateLockedState);
    }

    private void UpdateLockedState()
    {
        var canEdit = !_deps.IsLocked();
        if (PanelGeneralSettings != null) PanelGeneralSettings.IsEnabled = canEdit;
        if (PanelRoutingSettings != null) PanelRoutingSettings.IsEnabled = canEdit;
        if (PanelCacheSettings != null) PanelCacheSettings.IsEnabled = canEdit;
        if (PanelManagementApiSettings != null) PanelManagementApiSettings.IsEnabled = canEdit;
        if (PanelLockSettings != null) PanelLockSettings.IsEnabled = canEdit;
        if (PanelDataSettings != null) PanelDataSettings.IsEnabled = canEdit;
        RefreshMemoryBankControlsEnabled();
        if (BtnDownloadMcpInstall != null) BtnDownloadMcpInstall.IsEnabled = canEdit;
        if (LinkMcpDoc != null) LinkMcpDoc.IsEnabled = true;
        UpdateCloseActionState();
        UpdateBackupFolderControlsState();
    }

    /// <summary>
    /// 在 UI 线程上套用已加载的设置（由背景线程加载后调用，避免载入卡顿）。
    /// </summary>
    private void ApplySettings(AppSettings s, CompressionSettings comp, string defaultBackupFolder)
    {
        _defaultBackupFolder = defaultBackupFolder;
        _isApplyingSettings = true;
        try
        {
            TxtPort.Text = s.Port.ToString();
            TxtTimeoutSeconds.Text = Math.Max(1, s.TimeoutSeconds).ToString();
            UpdateTimeoutRetryLabel(Math.Max(1, s.TimeoutSeconds));
            ChkTimeoutEnabled.IsChecked = s.TimeoutEnabled;
            ChkTimeoutRetry.IsChecked = s.TimeoutRetry;
            ChkAutoFailover.IsChecked = s.AutoFailover;
            ChkRunAtStartup.IsChecked = s.RunAtStartup;
            ChkSkipSsl.IsChecked = s.SkipSslCertificateValidation;
            ChkWhitelistEnabled.IsChecked = s.WhitelistEnabled;
            ChkCloseRemember.IsChecked = s.CloseWindowDontAskAgain;
            SelectComboItemByTag(CmbCloseAction, s.CloseWindowAction, 0);

            if (TxtManagementApiPort != null) TxtManagementApiPort.Text = s.ManagementApiPort.ToString();
            if (ChkManagementApiEnabled != null) ChkManagementApiEnabled.IsChecked = s.ManagementApiEnabled;
            _managementTokenVisible = false;
            RefreshManagementTokenDisplay();
            if (RunMcpViewDoc != null) RunMcpViewDoc.Text = LocalizedStrings.Instance.McpViewDoc;
            if (ChkManagementApiAuthEnabled != null) ChkManagementApiAuthEnabled.IsChecked = s.ManagementApiAuthEnabled;

            SelectComboItemByTag(CmbDefaultRoutingStrategy, s.DefaultRoutingStrategy, 0);
            ChkLoadBalance.IsChecked = s.LoadBalance;
            ChkStableRouting.IsChecked = s.StableRouting;
            ChkSimpleRouting.IsChecked = s.SimpleRouting;
            ChkRoutingOverridesClientModel.IsChecked = s.RoutingOverridesClientModel;
            ChkUsePriorityWithRouting.IsChecked = s.UsePriorityWithRouting;
            ChkEnableRoutingLogs.IsChecked = s.EnableRoutingLogs;
            TxtModelFallbackChain.Text = s.ModelFallbackChain ?? "";
            TxtRoutingPresetName.Text = s.RoutingPresetName ?? "";
            TxtRoutingPresetDescription.Text = s.RoutingPresetDescription ?? "";
            TxtRoutingWeightTaskFit.Text = FormatRoutingWeight(s.RoutingWeightTaskFit);
            TxtRoutingWeightQuality.Text = FormatRoutingWeight(s.RoutingWeightQuality);
            TxtRoutingWeightReliability.Text = FormatRoutingWeight(s.RoutingWeightReliability);
            TxtRoutingWeightDelivery.Text = FormatRoutingWeight(s.RoutingWeightDelivery);
            TxtRoutingWeightCost.Text = FormatRoutingWeight(s.RoutingWeightCost);
            TxtRoutingWeightContext.Text = FormatRoutingWeight(s.RoutingWeightContext);
            TxtRoutingWeightLoad.Text = FormatRoutingWeight(s.RoutingWeightLoad);
            TxtRoutingWeightRpm.Text = FormatRoutingWeight(s.RoutingWeightRpm);
            TxtCooldownTime.Text = s.CooldownTimeSeconds.ToString();
            TxtAllowedFails.Text = s.AllowedFailsPerMinute.ToString();

            TxtCacheTtl.Text = s.CacheTtlMinutes.ToString();
            TxtAlertWebhook.Text = s.AlertWebhookUrl ?? "";
            ChkAlertOnRateLimit.IsChecked = s.AlertOnRateLimit;
            ChkAlertOnCooldown.IsChecked = s.AlertOnCooldown;
            ChkCacheEnabled.IsChecked = s.CacheEnabled;

            ChkAutoBackup.IsChecked = s.AutoBackupEnabled;
            SelectComboItemByTag(CmbBackupInterval, Math.Clamp(s.AutoBackupIntervalMinutes, 15, 120).ToString(), 1);
            TxtBackupFolder.Text = s.BackupFolder ?? "";
            UpdateBackupFolderEffectiveText(s.BackupFolder);
            if (ChkAutoRefreshProviderModels != null) ChkAutoRefreshProviderModels.IsChecked = s.AutoRefreshProviderModels;
            if (TxtProviderModelRefreshStartupDelaySeconds != null) TxtProviderModelRefreshStartupDelaySeconds.Text = Math.Clamp(s.ProviderModelRefreshStartupDelaySeconds, 0, 300).ToString();
            if (TxtProviderModelRefreshIntervalHours != null) TxtProviderModelRefreshIntervalHours.Text = Math.Clamp(s.ProviderModelRefreshIntervalHours, 1, 24 * 30).ToString();

            ChkLockFeatureEnabled.IsChecked = s.LockFeatureEnabled;
            RefreshLockPanels(s);

            if (ChkCompressionEnabled != null) ChkCompressionEnabled.IsChecked = comp.Enabled;
            if (TxtCompressionThreshold != null) TxtCompressionThreshold.Text = comp.Threshold.ToString();
            if (TxtCompressionMinBlock != null) TxtCompressionMinBlock.Text = comp.MinBlockSize.ToString();
            if (TxtCompressionMinSavings != null) TxtCompressionMinSavings.Text = comp.MinSavings.ToString();
            if (ChkCompressionUseShortRef != null) ChkCompressionUseShortRef.IsChecked = comp.UseShortRef;

            ApplyMemoryBankSettingsUi(s);

            TxtVersion.Text = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            SelectComboItemByTag(CmbLanguage, s.Language ?? "zh-CN", 0);
        }
        finally
        {
            _isApplyingSettings = false;
        }

        UpdateCloseActionState();
        UpdateLockedState();
    }

    private static void SelectComboItemByTag(System.Windows.Controls.ComboBox? comboBox, string? tag, int fallbackIndex)
    {
        if (comboBox == null) return;
        for (var i = 0; i < comboBox.Items.Count; i++)
        {
            if (comboBox.Items[i] is ComboBoxItem item && string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedIndex = i;
                return;
            }
        }

        if (comboBox.Items.Count > fallbackIndex && fallbackIndex >= 0)
            comboBox.SelectedIndex = fallbackIndex;
    }

    private void UpdateCloseActionState()
    {
        if (CmbCloseAction == null || ChkCloseRemember == null) return;
        CmbCloseAction.IsEnabled = !_deps.IsLocked() && ChkCloseRemember.IsChecked == true;
    }

    private void UpdateTimeoutRetryLabel(int seconds)
    {
        if (ChkTimeoutRetry != null)
            ChkTimeoutRetry.Content = string.Format(LocalizedStrings.Instance.TimeoutRetryFormat, Math.Max(1, seconds));
    }

    private void UpdateBackupFolderEffectiveText(string? configuredFolder)
    {
        if (TxtBackupFolderEffective != null)
        {
            var effective = string.IsNullOrWhiteSpace(configuredFolder) ? _defaultBackupFolder : configuredFolder.Trim();
            TxtBackupFolderEffective.Text = string.Format(LocalizedStrings.Instance.BackupFolderEffectiveFormat, effective);
        }

        UpdateBackupFolderControlsState();
    }

    private void UpdateBackupFolderControlsState()
    {
        if (BtnResetBackupFolder != null)
            BtnResetBackupFolder.IsEnabled = !_deps.IsLocked() && !string.IsNullOrWhiteSpace(TxtBackupFolder?.Text);
    }

    private static string NormalizeBackupFolderPath(string? raw)
    {
        var path = raw?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(path))
            return "";
        if (path.Length == 2 && path[1] == ':' && char.IsLetter(path[0]))
            path += Path.DirectorySeparatorChar;
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private void CmbLanguage_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (CmbLanguage.SelectedItem is not ComboBoxItem item || item.Tag is not string code) return;
        if (code == LocalizedStrings.Instance.Language) return; // 避免加载时重复保存
        var s = _deps.LoadSettings();
        s.Language = code;
        _deps.SaveSettings(s);
        LocalizedStrings.Instance.Language = code;
        RefreshManagementTokenDisplay();
        if (RunMcpViewDoc != null) RunMcpViewDoc.Text = LocalizedStrings.Instance.McpViewDoc;
        CheckMcpStatus();
        UpdateTimeoutRetryLabel(Math.Max(1, s.TimeoutSeconds));
        // 重新加载当前页，使表格、概览等非绑定文案也切换语言
        if (Application.Current.MainWindow is MainWindow mw)
            mw.RefreshCurrentPage();
    }

    private void ChkRunAtStartup_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.RunAtStartup = ChkRunAtStartup.IsChecked == true;
        _deps.SaveSettings(s);
        ApiCargo.Helpers.StartupHelper.SetRunAtStartup(s.RunAtStartup);
    }

    private void CloseBehavior_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveWindowBehaviorSettings();
    }

    private void CloseAction_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveWindowBehaviorSettings();
    }

    private void SaveWindowBehaviorSettings()
    {
        var s = _deps.LoadSettings();
        s.CloseWindowDontAskAgain = ChkCloseRemember?.IsChecked == true;
        if (CmbCloseAction?.SelectedItem is ComboBoxItem item && item.Tag is string action)
            s.CloseWindowAction = action;
        _deps.SaveSettings(s);
        UpdateCloseActionState();
    }

    private void CmbDefaultRoutingStrategy_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveRoutingModeSettings();
    }

    private void RoutingMode_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveRoutingModeSettings();
    }

    private void TxtTimeoutSeconds_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveRoutingModeSettings();
    }

    private void SaveRoutingModeSettings()
    {
        var s = _deps.LoadSettings();
        if (CmbDefaultRoutingStrategy?.SelectedItem is ComboBoxItem item && item.Tag is string strategy)
            s.DefaultRoutingStrategy = strategy;
        if (int.TryParse(TxtTimeoutSeconds.Text?.Trim(), out var timeout) && timeout >= 1)
            s.TimeoutSeconds = Math.Clamp(timeout, 1, 3600);

        TxtTimeoutSeconds.Text = Math.Max(1, s.TimeoutSeconds).ToString();
        UpdateTimeoutRetryLabel(s.TimeoutSeconds);

        s.TimeoutEnabled = ChkTimeoutEnabled?.IsChecked == true;
        s.TimeoutRetry = ChkTimeoutRetry?.IsChecked == true;
        s.AutoFailover = ChkAutoFailover?.IsChecked == true;
        s.LoadBalance = ChkLoadBalance?.IsChecked == true;
        s.StableRouting = ChkStableRouting?.IsChecked == true;
        s.SimpleRouting = ChkSimpleRouting?.IsChecked == true;
        s.RoutingOverridesClientModel = ChkRoutingOverridesClientModel?.IsChecked == true;
        s.UsePriorityWithRouting = ChkUsePriorityWithRouting?.IsChecked == true;
        _deps.SaveSettings(s);
    }

    private void ChkManagementApi_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.ManagementApiEnabled = ChkManagementApiEnabled?.IsChecked == true;
        _deps.SaveSettings(s);
        MessageBox.Show(LocalizedStrings.Instance.RestartApiCargoToApply, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnSaveManagementApiPort_OnClick(object sender, RoutedEventArgs e)
    {
        var s = _deps.LoadSettings();
        var ok = int.TryParse(TxtManagementApiPort?.Text?.Trim(), out var port) && port >= 1024 && port <= 65535;
        if (ok)
        {
            s.ManagementApiPort = port;
            _deps.SaveSettings(s);
            MessageBox.Show(LocalizedStrings.Instance.PortSavedRestartHint, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
            MessageBox.Show(LocalizedStrings.Instance.EnterPortRange, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void RefreshManagementTokenDisplay()
    {
        if (TxtManagementApiToken == null) return;
        var s = _deps.LoadSettings();
        var token = s.ManagementApiToken ?? "";
        TxtManagementApiToken.Text = _managementTokenVisible ? token : ManagementApiTokenHelper.Mask(token);
        if (BtnShowManagementToken != null) BtnShowManagementToken.Content = _managementTokenVisible ? LocalizedStrings.Instance.HideLabel : LocalizedStrings.Instance.ShowLabel;
    }

    private void BtnShowManagementToken_OnClick(object sender, RoutedEventArgs e)
    {
        _managementTokenVisible = !_managementTokenVisible;
        RefreshManagementTokenDisplay();
    }

    private void BtnCopyManagementToken_OnClick(object sender, RoutedEventArgs e)
    {
        var token = _deps.LoadSettings().ManagementApiToken ?? "";
        if (string.IsNullOrEmpty(token))
        {
            MessageBox.Show(LocalizedStrings.Instance.NoTokenClickRegenerate, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            System.Windows.Clipboard.SetText(token);
            MessageBox.Show(LocalizedStrings.Instance.CopySuccess, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.CopyFailed + ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnRegenerateManagementToken_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;
        if (MessageBox.Show(LocalizedStrings.Instance.RegenerateTokenConfirm, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        var s = _deps.LoadSettings();
        s.ManagementApiToken = ManagementApiTokenHelper.Generate();
        _deps.SaveSettings(s);
        _managementTokenVisible = false;
        RefreshManagementTokenDisplay();
        MessageBox.Show(LocalizedStrings.Instance.TokenRegenerated, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ChkManagementApiAuth_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.ManagementApiAuthEnabled = ChkManagementApiAuthEnabled?.IsChecked == true;
        _deps.SaveSettings(s);
    }

    private async void BtnDownloadMcpInstall_OnClick(object sender, RoutedEventArgs e)
    {
        var s = _deps.LoadSettings();
        var token = s.ManagementApiToken ?? "";
        if (string.IsNullOrEmpty(token))
        {
            MessageBox.Show(LocalizedStrings.Instance.ConfigureTokenFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var scriptContent = GenerateMcpInstallScript(token, s.ManagementApiPort);
        var saveDialog = new SaveFileDialog
        {
            FileName = "apicargo-openclaw-plugin-install.bat",
            Filter = "Batch files (*.bat)|*.bat|All files (*.*)|*.*",
            Title = LocalizedStrings.Instance.SaveMcpScriptTitle
        };
        if (saveDialog.ShowDialog() != true) return;
        try
        {
            // Batch files are parsed by cmd.exe; keep the installer ASCII-only to avoid UTF-8/BOM parsing issues.
            await File.WriteAllTextAsync(saveDialog.FileName, scriptContent, System.Text.Encoding.ASCII);
            if (TxtMcpStatus != null)
            {
                TxtMcpStatus.Text = LocalizedStrings.Instance.ScriptDownloaded;
                TxtMcpStatus.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Green);
            }
            MessageBox.Show(
                string.Format(LocalizedStrings.Instance.ScriptSavedMessage, saveDialog.FileName),
                LocalizedStrings.Instance.DownloadSuccess,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.DownloadFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string GenerateMcpInstallScript(string token, int apiPort)
    {
        var apiBase = "http://localhost:" + apiPort;
        var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var bundleDir = Path.Combine(appDir, "OpenClawPlugin", "ApiCargo");
        return @"@echo off
setlocal
title ApiCargo OpenClaw Plugin Installer

set ""APICARGO_PLUGIN_BUNDLE=" + bundleDir + @"""
set PLUGIN_SRC_DIR=%USERPROFILE%\.apicargo\openclaw-plugin\apicargo
set OPENCLAW_DIR=%USERPROFILE%\.openclaw
set OPENCLAW_CONFIG=%OPENCLAW_DIR%\openclaw.json
set TOKEN=" + token + @"""
set API_BASE=" + apiBase + @"""

echo ============================================
echo   ApiCargo OpenClaw Plugin Installer
echo ============================================
echo.
echo Token: %TOKEN:~0,8%****
echo.

where openclaw >nul 2>&1
if %errorLevel% neq 0 (
    echo OpenClaw CLI was not found. Install OpenClaw first.
    pause
    exit /b 1
)

where node >nul 2>&1
if %errorLevel% neq 0 (
    echo Node.js was not found. OpenClaw plugins need Node.js in PATH.
    pause
    exit /b 1
)

if not exist ""%APICARGO_PLUGIN_BUNDLE%\package.json"" (
    echo Bundled OpenClaw plugin was not found.
    pause
    exit /b 1
)

if not exist ""%PLUGIN_SRC_DIR%"" mkdir ""%PLUGIN_SRC_DIR%""

echo Copying bundled OpenClaw plugin...
xcopy /E /I /Y ""%APICARGO_PLUGIN_BUNDLE%\*"" ""%PLUGIN_SRC_DIR%\\"" >nul 2>&1
if errorlevel 1 (
    echo Failed to copy the OpenClaw plugin bundle.
    pause
    exit /b 1
)

if not exist ""%OPENCLAW_DIR%"" mkdir ""%OPENCLAW_DIR%""

echo Linking plugin into OpenClaw...
openclaw plugins install --link ""%PLUGIN_SRC_DIR%""
if errorlevel 1 (
    echo OpenClaw plugin install failed.
    pause
    exit /b 1
)

set CFG_JS=%TEMP%\apicargo-openclaw-plugin-config.js
> ""%CFG_JS%"" echo const fs = require('fs');
>> ""%CFG_JS%"" echo const path = require('path');
>> ""%CFG_JS%"" echo const [configPath, pluginSource, apiBase, token] = process.argv.slice(2);
>> ""%CFG_JS%"" echo function ensureObject(parent, key) { if (!parent[key] || typeof parent[key] !== 'object' || Array.isArray(parent[key])) parent[key] = {}; return parent[key]; }
>> ""%CFG_JS%"" echo const configDir = path.dirname(configPath);
>> ""%CFG_JS%"" echo fs.mkdirSync(configDir, { recursive: true });
>> ""%CFG_JS%"" echo let data = {};
>> ""%CFG_JS%"" echo if (fs.existsSync(configPath)) { try { const raw = fs.readFileSync(configPath, 'utf8'); data = raw.trim() ? JSON.parse(raw) : {}; } catch { data = {}; } }
>> ""%CFG_JS%"" echo if (!data || typeof data !== 'object' || Array.isArray(data)) data = {};
>> ""%CFG_JS%"" echo const plugins = ensureObject(data, 'plugins');
>> ""%CFG_JS%"" echo const entries = ensureObject(plugins, 'entries');
>> ""%CFG_JS%"" echo const entry = ensureObject(entries, 'apicargo');
>> ""%CFG_JS%"" echo entry.enabled = true;
>> ""%CFG_JS%"" echo const entryConfig = ensureObject(entry, 'config');
>> ""%CFG_JS%"" echo entryConfig.apiBase = apiBase;
>> ""%CFG_JS%"" echo entryConfig.adminToken = token;
>> ""%CFG_JS%"" echo if (typeof entryConfig.timeoutMs !== 'number') entryConfig.timeoutMs = 15000;
>> ""%CFG_JS%"" echo if (!Array.isArray(plugins.allow)) plugins.allow = [];
>> ""%CFG_JS%"" echo if (!plugins.allow.includes('apicargo')) plugins.allow.push('apicargo');
>> ""%CFG_JS%"" echo const load = ensureObject(plugins, 'load');
>> ""%CFG_JS%"" echo if (!Array.isArray(load.paths)) load.paths = [];
>> ""%CFG_JS%"" echo const pluginSourceFull = path.resolve(pluginSource);
>> ""%CFG_JS%"" echo load.paths = load.paths.filter((item, index, arr) =^> { try { const resolved = path.resolve(String(item)); return arr.findIndex((other) =^> { try { return path.resolve(String(other)) === resolved; } catch { return false; } }) === index; } catch { return false; } });
>> ""%CFG_JS%"" echo if (!load.paths.some((item) =^> { try { return path.resolve(String(item)) === pluginSourceFull; } catch { return false; } })) load.paths.push(pluginSourceFull);
>> ""%CFG_JS%"" echo const acpx = entries.acpx && typeof entries.acpx === 'object' && !Array.isArray(entries.acpx) ? entries.acpx : null;
>> ""%CFG_JS%"" echo if (acpx && acpx.config && typeof acpx.config === 'object' && !Array.isArray(acpx.config) && acpx.config.mcpServers && typeof acpx.config.mcpServers === 'object') {
>> ""%CFG_JS%"" echo   delete acpx.config.mcpServers.apicargo;
>> ""%CFG_JS%"" echo   if (Object.keys(acpx.config.mcpServers).length === 0) delete acpx.config.mcpServers;
>> ""%CFG_JS%"" echo   if (Object.keys(acpx.config).length === 0 && acpx.enabled !== true) delete entries.acpx;
>> ""%CFG_JS%"" echo }
>> ""%CFG_JS%"" echo if (fs.existsSync(configPath)) { try { fs.copyFileSync(configPath, configPath + '.apicargo-plugin.bak'); } catch {} }
>> ""%CFG_JS%"" echo fs.writeFileSync(configPath, JSON.stringify(data, null, 2), 'utf8');

echo Writing OpenClaw plugin config...
node ""%CFG_JS%"" ""%OPENCLAW_CONFIG%"" ""%PLUGIN_SRC_DIR%"" ""%API_BASE%"" ""%TOKEN%""
if errorlevel 1 (
    echo Failed to update OpenClaw config.
    del ""%CFG_JS%"" >nul 2>&1
    pause
    exit /b 1
)

del ""%CFG_JS%"" >nul 2>&1

echo.
echo Install completed.
echo Restart OpenClaw to load the ApiCargo plugin.
pause
";
    }

    private static string? GetManagementApiDocPath()
    {
        var candidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "docs", "MANAGEMENT_API.md"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "MANAGEMENT_API.md"),
            Path.Combine(Environment.CurrentDirectory, "docs", "MANAGEMENT_API.md")
        };

        return candidatePaths
            .Select(path => Path.GetFullPath(path))
            .FirstOrDefault(File.Exists);
    }

    private void CheckMcpStatus()
    {
        try
        {
            var pluginDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".apicargo", "openclaw-plugin", "apicargo");
            var openClawDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".openclaw");
            var openClawConfigPath = Path.Combine(openClawDir, "openclaw.json");
            var hasBundle = File.Exists(Path.Combine(pluginDir, "package.json")) && File.Exists(Path.Combine(pluginDir, "index.js"));
            var hasPluginConfig = HasOpenClawPluginConfig(openClawConfigPath);
            var isConfigured = hasBundle && hasPluginConfig;
            if (TxtMcpStatus != null)
            {
                TxtMcpStatus.Text = isConfigured ? LocalizedStrings.Instance.McpConfigured : LocalizedStrings.Instance.McpNotInstalled;
                TxtMcpStatus.Foreground = isConfigured
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Green)
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6E, 0x6E, 0x73));
            }
            if (BtnDownloadMcpInstall != null)
                BtnDownloadMcpInstall.Content = isConfigured ? LocalizedStrings.Instance.McpRedownloadScript : LocalizedStrings.Instance.McpDownloadScript;
        }
        catch { /* 忽略检查错误 */ }
    }

    private static bool HasOpenClawPluginConfig(string configPath)
    {
        if (!File.Exists(configPath)) return false;
        var root = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject;
        var plugin = root?["plugins"]?["entries"]?["apicargo"] as JsonObject;
        var enabled = plugin?["enabled"]?.GetValue<bool>() == true;
        var config = plugin?["config"] as JsonObject;
        var apiBase = config?["apiBase"]?.GetValue<string>();
        var adminToken = config?["adminToken"]?.GetValue<string>();
        var allow = root?["plugins"]?["allow"] as JsonArray;
        var allowlistOk = allow == null || allow.Count == 0 || allow.Any(item => string.Equals(item?.GetValue<string>(), "apicargo", StringComparison.OrdinalIgnoreCase));
        return enabled && allowlistOk && !string.IsNullOrWhiteSpace(apiBase) && !string.IsNullOrWhiteSpace(adminToken);
    }

    private void HyperlinkMcpDoc_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try
        {
            var localDocPath = GetManagementApiDocPath();
            if (!string.IsNullOrWhiteSpace(localDocPath))
            {
                Process.Start(new ProcessStartInfo(localDocPath) { UseShellExecute = true });
                return;
            }

            MessageBox.Show(LocalizedStrings.Instance.CannotOpenLink + LocalizedStrings.Instance.FileNotFound, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.CannotOpenLink + ex.Message, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ChkSkipSsl_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.SkipSslCertificateValidation = ChkSkipSsl.IsChecked == true;
        _deps.SaveSettings(s);
    }

    private void ChkWhitelist_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.WhitelistEnabled = ChkWhitelistEnabled.IsChecked == true;
        _deps.SaveSettings(s);
    }

    private void ChkEnableRoutingLogs_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.EnableRoutingLogs = ChkEnableRoutingLogs.IsChecked == true;
        _deps.SaveSettings(s);
    }

    private async void BtnSavePort_OnClick(object sender, RoutedEventArgs e)
    {
        var s = _deps.LoadSettings();
        var originalPort = s.Port;
        var portOk = int.TryParse(TxtPort.Text?.Trim(), out var port) && port > 0 && port < 65536;
        if (CmbDefaultRoutingStrategy?.SelectedItem is ComboBoxItem strategyItem && strategyItem.Tag is string strategy)
            s.DefaultRoutingStrategy = strategy;
        if (int.TryParse(TxtTimeoutSeconds.Text?.Trim(), out var timeoutSeconds) && timeoutSeconds >= 1)
            s.TimeoutSeconds = Math.Clamp(timeoutSeconds, 1, 3600);
        UpdateTimeoutRetryLabel(s.TimeoutSeconds);
        s.TimeoutEnabled = ChkTimeoutEnabled?.IsChecked == true;
        s.TimeoutRetry = ChkTimeoutRetry?.IsChecked == true;
        s.AutoFailover = ChkAutoFailover?.IsChecked == true;
        s.LoadBalance = ChkLoadBalance?.IsChecked == true;
        s.StableRouting = ChkStableRouting?.IsChecked == true;
        s.SimpleRouting = ChkSimpleRouting?.IsChecked == true;
        s.RoutingOverridesClientModel = ChkRoutingOverridesClientModel?.IsChecked == true;
        s.UsePriorityWithRouting = ChkUsePriorityWithRouting?.IsChecked == true;
        if (int.TryParse(TxtCooldownTime.Text?.Trim(), out var cooldown) && cooldown >= 1) s.CooldownTimeSeconds = cooldown;
        if (int.TryParse(TxtAllowedFails.Text?.Trim(), out var allowed) && allowed >= 1) s.AllowedFailsPerMinute = allowed;
        s.CacheEnabled = ChkCacheEnabled.IsChecked == true;
        if (int.TryParse(TxtCacheTtl.Text?.Trim(), out var ttl) && ttl >= 1) s.CacheTtlMinutes = Math.Min(1440, ttl);
        s.AlertWebhookUrl = TxtAlertWebhook.Text?.Trim() ?? "";
        s.AlertOnRateLimit = ChkAlertOnRateLimit.IsChecked != false;
        s.AlertOnCooldown = ChkAlertOnCooldown.IsChecked != false;
        ApplyRoutingWeights(s);
        var proxyWasRunning = _deps.IsProxyRunning();
        var portChanged = portOk && port != originalPort;
        var portApplied = false;
        Exception? restartException = null;

        if (portOk)
            s.Port = port;

        if (portChanged && proxyWasRunning)
        {
            try
            {
                await _deps.StopProxyAsync();
                _deps.StartProxy(port);
                portApplied = true;
            }
            catch (Exception ex)
            {
                restartException = ex;
                s.Port = originalPort;
                try
                {
                    if (!_deps.IsProxyRunning())
                        _deps.StartProxy(originalPort);
                }
                catch
                {
                    // 淇濈暀鍘熷寮傚父浣滀负鎻愮ず锛岄噸鍚洖閫€澶辫触鏃朵氦缁欑敤鎴锋墜鍔ㄥ勭悊
                }
            }
        }

        _deps.SaveSettings(s);
        _deps.ConfigureCooldown(s.CooldownTimeSeconds, s.AllowedFailsPerMinute);
        _deps.ConfigureSmartCache(s.CacheEnabled, s.CacheTtlMinutes);
        TxtPort.Text = s.Port.ToString();

        if (!portOk)
            System.Windows.MessageBox.Show(LocalizedStrings.Instance.InvalidPort, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (restartException != null)
            System.Windows.MessageBox.Show(
                LocalizedStrings.Instance.PortChangeFailedReverted + Environment.NewLine + restartException.Message,
                LocalizedStrings.Instance.Error,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        else if (portApplied)
            System.Windows.MessageBox.Show(LocalizedStrings.Instance.PortSavedAndApplied, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        else if (portChanged && !proxyWasRunning)
            System.Windows.MessageBox.Show(LocalizedStrings.Instance.PortSaved, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            System.Windows.MessageBox.Show(
                proxyWasRunning ? LocalizedStrings.Instance.PortSavedAndApplied : LocalizedStrings.Instance.PortSaved,
                LocalizedStrings.Instance.Tip,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
    }

    private void ChkCache_OnChanged(object sender, RoutedEventArgs e) => SaveCacheAndAlert();

    private void CacheOrAlert_OnLostFocus(object sender, RoutedEventArgs e) => SaveCacheAndAlert();

    private void TxtModelFallbackChain_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.ModelFallbackChain = TxtModelFallbackChain.Text?.Trim() ?? "";
        _deps.SaveSettings(s);
    }

    private void RoutingPresetMetadata_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (_deps.IsLocked()) return;
        var s = _deps.LoadSettings();
        ApplyRoutingPresetMetadata(s);
        _deps.SaveSettings(s);
    }

    private void RoutingWeights_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (_deps.IsLocked()) return;
        var s = _deps.LoadSettings();
        ApplyRoutingWeights(s);
        _deps.SaveSettings(s);
    }

    private void RoutingPreset_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;
        if (sender is not System.Windows.Controls.Button button || button.Tag is not string presetKey) return;

        var preset = presetKey switch
        {
            "quality" => (1.15, 1.55, 1.20, 0.90, 0.65, 1.10, 0.85, 0.85),
            "speed" => (1.00, 0.90, 1.10, 1.70, 0.80, 0.90, 1.20, 1.00),
            "cost" => (0.95, 0.85, 1.00, 0.85, 1.85, 0.90, 1.00, 1.15),
            "reliable" => (1.00, 1.00, 1.90, 0.90, 0.80, 1.05, 1.20, 1.20),
            _ => (1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00, 1.00)
        };

        SetRoutingWeightTextBoxes(
            preset.Item1, preset.Item2, preset.Item3, preset.Item4,
            preset.Item5, preset.Item6, preset.Item7, preset.Item8);

        var s = _deps.LoadSettings();
        ApplyRoutingPresetMetadata(s);
        ApplyRoutingWeights(s);
        _deps.SaveSettings(s);
    }

    private async void BtnRoutingPresetExport_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;

        var saveDialog = new SaveFileDialog
        {
            FileName = "ApiCargo_RoutingWeights_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".routing-preset.json",
            Filter = LocalizedStrings.Instance.RoutingPresetFileFilter,
            Title = LocalizedStrings.Instance.RoutingPresetExportTitle
        };
        if (saveDialog.ShowDialog() != true) return;

        try
        {
            var settings = _deps.LoadSettings();
            ApplyRoutingPresetMetadata(settings);
            ApplyRoutingWeights(settings);
            _deps.SaveSettings(settings);

            var document = RoutingWeightPresetFile.FromSettings(settings);
            var json = JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(saveDialog.FileName, json);
            MessageBox.Show(LocalizedStrings.Instance.ExportedTo + ":\n" + saveDialog.FileName, LocalizedStrings.Instance.Export, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.RoutingPresetExportFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BtnRoutingPresetImport_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;

        var openDialog = new OpenFileDialog
        {
            Filter = LocalizedStrings.Instance.RoutingPresetFileFilter,
            Title = LocalizedStrings.Instance.RoutingPresetImportTitle,
            CheckFileExists = true
        };
        if (openDialog.ShowDialog() != true) return;

        try
        {
            var json = await File.ReadAllTextAsync(openDialog.FileName);
            var preset = JsonSerializer.Deserialize<RoutingWeightPresetFile>(json);
            if (preset == null || !preset.HasAnyWeight())
            {
                MessageBox.Show(LocalizedStrings.Instance.RoutingPresetInvalidFile, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var settings = _deps.LoadSettings();
            preset.ApplyTo(settings);
            _deps.SaveSettings(settings);
            TxtRoutingPresetName.Text = settings.RoutingPresetName ?? "";
            TxtRoutingPresetDescription.Text = settings.RoutingPresetDescription ?? "";
            SetRoutingWeightTextBoxes(
                settings.RoutingWeightTaskFit,
                settings.RoutingWeightQuality,
                settings.RoutingWeightReliability,
                settings.RoutingWeightDelivery,
                settings.RoutingWeightCost,
                settings.RoutingWeightContext,
                settings.RoutingWeightLoad,
                settings.RoutingWeightRpm);

            MessageBox.Show(LocalizedStrings.Instance.RoutingPresetImportSuccess, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (JsonException)
        {
            MessageBox.Show(LocalizedStrings.Instance.RoutingPresetInvalidFile, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.RoutingPresetImportFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RoutingReliability_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (_deps.IsLocked()) return;
        var s = _deps.LoadSettings();
        if (int.TryParse(TxtCooldownTime.Text?.Trim(), out var cooldown) && cooldown >= 1 && cooldown <= 3600)
            s.CooldownTimeSeconds = cooldown;
        if (int.TryParse(TxtAllowedFails.Text?.Trim(), out var allowed) && allowed >= 1 && allowed <= 9999)
            s.AllowedFailsPerMinute = allowed;
        _deps.SaveSettings(s);
        _deps.ConfigureCooldown(s.CooldownTimeSeconds, s.AllowedFailsPerMinute);
    }

    private void SaveCacheAndAlert()
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.CacheEnabled = ChkCacheEnabled.IsChecked == true;
        if (int.TryParse(TxtCacheTtl.Text?.Trim(), out var ttl) && ttl >= 1) s.CacheTtlMinutes = Math.Min(1440, ttl);
        s.AlertOnRateLimit = ChkAlertOnRateLimit.IsChecked != false;
        s.AlertOnCooldown = ChkAlertOnCooldown.IsChecked != false;
        s.AlertWebhookUrl = TxtAlertWebhook.Text?.Trim() ?? "";
        _deps.SaveSettings(s);
        _deps.ConfigureSmartCache(s.CacheEnabled, s.CacheTtlMinutes);
    }

    private void ApplyRoutingWeights(AppSettings settings)
    {
        settings.RoutingWeightTaskFit = ParseRoutingWeight(TxtRoutingWeightTaskFit?.Text, settings.RoutingWeightTaskFit);
        settings.RoutingWeightQuality = ParseRoutingWeight(TxtRoutingWeightQuality?.Text, settings.RoutingWeightQuality);
        settings.RoutingWeightReliability = ParseRoutingWeight(TxtRoutingWeightReliability?.Text, settings.RoutingWeightReliability);
        settings.RoutingWeightDelivery = ParseRoutingWeight(TxtRoutingWeightDelivery?.Text, settings.RoutingWeightDelivery);
        settings.RoutingWeightCost = ParseRoutingWeight(TxtRoutingWeightCost?.Text, settings.RoutingWeightCost);
        settings.RoutingWeightContext = ParseRoutingWeight(TxtRoutingWeightContext?.Text, settings.RoutingWeightContext);
        settings.RoutingWeightLoad = ParseRoutingWeight(TxtRoutingWeightLoad?.Text, settings.RoutingWeightLoad);
        settings.RoutingWeightRpm = ParseRoutingWeight(TxtRoutingWeightRpm?.Text, settings.RoutingWeightRpm);
    }

    private void ApplyRoutingPresetMetadata(AppSettings settings)
    {
        settings.RoutingPresetName = TxtRoutingPresetName.Text?.Trim() ?? "";
        settings.RoutingPresetDescription = TxtRoutingPresetDescription.Text?.Trim() ?? "";
    }

    private void SetRoutingWeightTextBoxes(
        double taskFit,
        double quality,
        double reliability,
        double delivery,
        double cost,
        double context,
        double load,
        double rpm)
    {
        TxtRoutingWeightTaskFit.Text = FormatRoutingWeight(taskFit);
        TxtRoutingWeightQuality.Text = FormatRoutingWeight(quality);
        TxtRoutingWeightReliability.Text = FormatRoutingWeight(reliability);
        TxtRoutingWeightDelivery.Text = FormatRoutingWeight(delivery);
        TxtRoutingWeightCost.Text = FormatRoutingWeight(cost);
        TxtRoutingWeightContext.Text = FormatRoutingWeight(context);
        TxtRoutingWeightLoad.Text = FormatRoutingWeight(load);
        TxtRoutingWeightRpm.Text = FormatRoutingWeight(rpm);
    }

    private static double ParseRoutingWeight(string? raw, double fallback)
    {
        if (!double.TryParse(raw?.Trim(), out var value))
            return Math.Clamp(fallback, 0, 3);
        return Math.Clamp(value, 0, 3);
    }

    private static string FormatRoutingWeight(double value) => Math.Clamp(value, 0, 3).ToString("0.##");

    private sealed class RoutingWeightPresetFile
    {
        public int Version { get; set; } = 1;
        public string? Name { get; set; }
        public string? Description { get; set; }
        public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
        public double? TaskFit { get; set; }
        public double? Quality { get; set; }
        public double? Reliability { get; set; }
        public double? Delivery { get; set; }
        public double? Cost { get; set; }
        public double? Context { get; set; }
        public double? Load { get; set; }
        public double? Rpm { get; set; }

        public static RoutingWeightPresetFile FromSettings(AppSettings settings) => new()
        {
            Name = string.IsNullOrWhiteSpace(settings.RoutingPresetName) ? "Current Routing Weights" : settings.RoutingPresetName.Trim(),
            Description = settings.RoutingPresetDescription?.Trim(),
            ExportedAtUtc = DateTime.UtcNow,
            TaskFit = settings.RoutingWeightTaskFit,
            Quality = settings.RoutingWeightQuality,
            Reliability = settings.RoutingWeightReliability,
            Delivery = settings.RoutingWeightDelivery,
            Cost = settings.RoutingWeightCost,
            Context = settings.RoutingWeightContext,
            Load = settings.RoutingWeightLoad,
            Rpm = settings.RoutingWeightRpm
        };

        public bool HasAnyWeight()
            => TaskFit.HasValue || Quality.HasValue || Reliability.HasValue || Delivery.HasValue || Cost.HasValue || Context.HasValue || Load.HasValue || Rpm.HasValue;

        public void ApplyTo(AppSettings settings)
        {
            if (Name != null)
                settings.RoutingPresetName = Name.Trim();
            if (Description != null)
                settings.RoutingPresetDescription = Description.Trim();
            settings.RoutingWeightTaskFit = TaskFit.HasValue ? Math.Clamp(TaskFit.Value, 0, 3) : settings.RoutingWeightTaskFit;
            settings.RoutingWeightQuality = Quality.HasValue ? Math.Clamp(Quality.Value, 0, 3) : settings.RoutingWeightQuality;
            settings.RoutingWeightReliability = Reliability.HasValue ? Math.Clamp(Reliability.Value, 0, 3) : settings.RoutingWeightReliability;
            settings.RoutingWeightDelivery = Delivery.HasValue ? Math.Clamp(Delivery.Value, 0, 3) : settings.RoutingWeightDelivery;
            settings.RoutingWeightCost = Cost.HasValue ? Math.Clamp(Cost.Value, 0, 3) : settings.RoutingWeightCost;
            settings.RoutingWeightContext = Context.HasValue ? Math.Clamp(Context.Value, 0, 3) : settings.RoutingWeightContext;
            settings.RoutingWeightLoad = Load.HasValue ? Math.Clamp(Load.Value, 0, 3) : settings.RoutingWeightLoad;
            settings.RoutingWeightRpm = Rpm.HasValue ? Math.Clamp(Rpm.Value, 0, 3) : settings.RoutingWeightRpm;
        }
    }

    private void ChkAutoBackup_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveBackupSettings();
        _deps.RefreshAutoBackup();
    }

    private void CmbBackupInterval_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (CmbBackupInterval.SelectedItem is not ComboBoxItem item || item.Tag is not string tagStr) return;
        if (!int.TryParse(tagStr, out var min)) return;
        var settings = _deps.LoadSettings();
        if (settings.AutoBackupIntervalMinutes == min) return; // 避免加载时设 ComboBox 触发重复写入
        SaveBackupSettings();
        _deps.RefreshAutoBackup();
    }

    private void SaveBackupSettings()
    {
        var s = _deps.LoadSettings();
        s.AutoBackupEnabled = ChkAutoBackup.IsChecked == true;
        if (CmbBackupInterval.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var min))
            s.AutoBackupIntervalMinutes = min;
        s.BackupFolder = NormalizeBackupFolderPath(TxtBackupFolder?.Text);
        _deps.SaveSettings(s);
        UpdateBackupFolderEffectiveText(s.BackupFolder);
    }

    private void TxtBackupFolder_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveBackupSettings();
        _deps.RefreshAutoBackup();
    }

    private void BtnBrowseBackupFolder_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;

        using var dialog = new FolderBrowserDialog
        {
            Description = LocalizedStrings.Instance.BackupFolderLabel,
            ShowNewFolderButton = true,
            SelectedPath = string.IsNullOrWhiteSpace(TxtBackupFolder?.Text) ? _defaultBackupFolder : TxtBackupFolder.Text.Trim()
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            return;

        if (TxtBackupFolder != null)
            TxtBackupFolder.Text = NormalizeBackupFolderPath(dialog.SelectedPath);
        SaveBackupSettings();
        _deps.RefreshAutoBackup();
    }

    private void BtnResetBackupFolder_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;
        if (TxtBackupFolder != null)
            TxtBackupFolder.Text = "";
        SaveBackupSettings();
        _deps.RefreshAutoBackup();
    }

    private void BtnBackup_OnClick(object sender, RoutedEventArgs e)
    {
        SaveBackupSettings();
        try
        {
            var folder = string.IsNullOrWhiteSpace(TxtBackupFolder?.Text) ? null : TxtBackupFolder.Text.Trim();
            var path = _deps.CreateEncryptedBackup(folder);
            if (path != null)
                ShowBackupSuccessToast(path);
            else
                System.Windows.MessageBox.Show(LocalizedStrings.Instance.BackupFailed, LocalizedStrings.Instance.Backup, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(LocalizedStrings.Instance.BackupFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 显示备份成功提示，含路径，5 秒后自动关闭。
    /// </summary>
    private void ShowBackupSuccessToast(string backupPath)
    {
        var msg = LocalizedStrings.Instance.BackupTo + ":\n" + backupPath;
        var toast = new System.Windows.Window
        {
            Title = LocalizedStrings.Instance.BackupSuccess,
            Width = 420,
            Height = 140,
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
            Owner = System.Windows.Application.Current.MainWindow,
            ResizeMode = System.Windows.ResizeMode.NoResize,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = msg,
                TextWrapping = System.Windows.TextWrapping.Wrap,
                Margin = new System.Windows.Thickness(16),
                VerticalAlignment = System.Windows.VerticalAlignment.Center
            }
        };
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            toast.Close();
        };
        toast.Loaded += (_, _) => timer.Start();
        toast.Show();
    }

    private void RefreshLockPanels(AppSettings s)
    {
        var enabled = s.LockFeatureEnabled;
        var hasPassword = !string.IsNullOrEmpty(s.LockPasswordSalt) && !string.IsNullOrEmpty(s.LockPasswordHash);
        PanelLockSetPassword.Visibility = enabled && !hasPassword ? Visibility.Visible : Visibility.Collapsed;
        PanelLockChangePassword.Visibility = enabled && hasPassword ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChkLockFeature_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (_deps.IsLocked()) return;
        var s = _deps.LoadSettings();
        s.LockFeatureEnabled = ChkLockFeatureEnabled.IsChecked == true;
        if (!s.LockFeatureEnabled) { s.LockPasswordSalt = ""; s.LockPasswordHash = ""; }
        _deps.SaveSettings(s);
        RefreshLockPanels(s);
    }

    private void BtnSetPassword_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) { MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var pwd = TxtSetPassword.Password;
        var confirm = TxtConfirmPassword.Password;
        if (string.IsNullOrEmpty(pwd)) { MessageBox.Show(LocalizedStrings.Instance.PleaseEnterPassword, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (pwd.Length < 6) { MessageBox.Show(LocalizedStrings.Instance.PasswordMinLength, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (pwd != confirm) { MessageBox.Show(LocalizedStrings.Instance.PasswordMismatch, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var (salt, hash) = PasswordHashHelper.HashPassword(pwd);
        var s = _deps.LoadSettings();
        s.LockPasswordSalt = salt;
        s.LockPasswordHash = hash;
        _deps.SaveSettings(s);
        TxtSetPassword.Password = "";
        TxtConfirmPassword.Password = "";
        RefreshLockPanels(s);
        if (Application.Current.MainWindow is MainWindow mw) mw.UpdateLockButton();
        MessageBox.Show(LocalizedStrings.Instance.PasswordSetSuccess, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnChangePassword_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) { MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var s = _deps.LoadSettings();
        var oldPwd = TxtOldPassword.Password;
        if (!PasswordHashHelper.VerifyPassword(oldPwd, s.LockPasswordSalt ?? "", s.LockPasswordHash ?? ""))
        { MessageBox.Show(LocalizedStrings.Instance.WrongPassword, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var newPwd = TxtNewPassword.Password;
        var confirm = TxtNewPasswordConfirm.Password;
        if (string.IsNullOrEmpty(newPwd)) { MessageBox.Show(LocalizedStrings.Instance.PleaseEnterPassword, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (newPwd.Length < 6) { MessageBox.Show(LocalizedStrings.Instance.PasswordMinLength, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (newPwd != confirm) { MessageBox.Show(LocalizedStrings.Instance.PasswordMismatch, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var (salt, hash) = PasswordHashHelper.HashPassword(newPwd);
        s.LockPasswordSalt = salt;
        s.LockPasswordHash = hash;
        _deps.SaveSettings(s);
        TxtOldPassword.Password = "";
        TxtNewPassword.Password = "";
        TxtNewPasswordConfirm.Password = "";
        MessageBox.Show(LocalizedStrings.Instance.PasswordChangedSuccess, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnLocalUpdate_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) { MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var dlg = new OpenFileDialog
        {
            Title = LocalizedStrings.Instance.LocalUpdateSelectFile,
            Filter = LocalizedStrings.Instance.InstallerFilter
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
            MessageBox.Show(LocalizedStrings.Instance.LocalUpdateStarted, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.LocalUpdateStarted + "\n" + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnOnlineUpdate_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) { MessageBox.Show(LocalizedStrings.Instance.PleaseUnlockFirst, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        
        var L = LocalizedStrings.Instance;
        
        try
        {
            using var client = new System.Net.Http.HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "ApiCargo/1.0.0");
            client.Timeout = System.TimeSpan.FromSeconds(5);

            var json = await client.GetStringAsync(Helpers.RepositoryLinks.LatestReleaseApi);

            var doc = System.Text.Json.JsonDocument.Parse(json);
            var tagName = doc.RootElement.GetProperty("tag_name").GetString() ?? "v1.0.0";
            var htmlUrl = doc.RootElement.GetProperty("html_url").GetString() ?? "";
            var body = doc.RootElement.GetProperty("body").GetString() ?? "";

            var latest = System.Version.Parse(tagName.TrimStart('v'));
            var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new System.Version(1, 0, 0);

            if (latest > current)
            {
                var result = MessageBox.Show(
                    $"{L.AppName}\n\n{L.NewVersionAvailable}: {tagName}\n\n" +
                    $"{body.Substring(0, System.Math.Min(150, body.Length))}...\n\n" +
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
            else
            {
                MessageBox.Show(
                    $"{L.AppName}\n\n{L.AlreadyLatestVersion}\n\n{L.CurrentVersion}: v{current}",
                    L.UpdateCheck,
                    MessageBoxButton.OK,
                    MessageBoxImage.Information
                );
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"{L.UpdateCheckFailed}\n\n{ex.Message}",
                L.Error,
                MessageBoxButton.OK,
                MessageBoxImage.Warning
            );
        }
    }

    private void BtnRestore_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = LocalizedStrings.Instance.BackupFileFilter,
            Title = LocalizedStrings.Instance.SelectBackupFile
        };
        if (dlg.ShowDialog() != true) return;
        if (MessageBox.Show(LocalizedStrings.Instance.RestoreConfirm, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        var restoreResult = _deps.RestoreFromBackup(dlg.FileName);
        if (!restoreResult.Success)
        {
            System.Windows.MessageBox.Show(LocalizedStrings.Instance.RestoreFailed + ": " + (restoreResult.ErrorMessage ?? ""), LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        MessageBox.Show(LocalizedStrings.Instance.RestoreDone, LocalizedStrings.Instance.Restore, MessageBoxButton.OK, MessageBoxImage.Information);
        System.Windows.Application.Current.Shutdown();
    }

    private void BtnClearAllUsage_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(LocalizedStrings.Instance.ConfirmClearLogs, LocalizedStrings.Instance.Confirm, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        _deps.ClearUsageLogs();
        MessageBox.Show(LocalizedStrings.Instance.UsageResetDone, LocalizedStrings.Instance.ClearAllUsageLogs, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ModelCatalogRefresh_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveModelCatalogRefreshSettings();
    }

    private void ModelCatalogRefresh_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        SaveModelCatalogRefreshSettings();
    }

    private void SaveModelCatalogRefreshSettings()
    {
        var settings = _deps.LoadSettings();
        settings.AutoRefreshProviderModels = ChkAutoRefreshProviderModels?.IsChecked != false;
        if (int.TryParse(TxtProviderModelRefreshStartupDelaySeconds?.Text?.Trim(), out var startupDelay))
            settings.ProviderModelRefreshStartupDelaySeconds = Math.Clamp(startupDelay, 0, 300);
        if (int.TryParse(TxtProviderModelRefreshIntervalHours?.Text?.Trim(), out var intervalHours))
            settings.ProviderModelRefreshIntervalHours = Math.Clamp(intervalHours, 1, 24 * 30);
        _deps.SaveSettings(settings);
        if (TxtProviderModelRefreshStartupDelaySeconds != null) TxtProviderModelRefreshStartupDelaySeconds.Text = settings.ProviderModelRefreshStartupDelaySeconds.ToString();
        if (TxtProviderModelRefreshIntervalHours != null) TxtProviderModelRefreshIntervalHours.Text = settings.ProviderModelRefreshIntervalHours.ToString();
    }

    private async void BtnRefreshProviderModelsNow_OnClick(object sender, RoutedEventArgs e)
    {
        if (_deps.IsLocked()) return;
        if (BtnRefreshProviderModelsNow != null)
            BtnRefreshProviderModelsNow.IsEnabled = false;
        try
        {
            await _deps.RefreshProviderCatalogNowAsync();
            MessageBox.Show(LocalizedStrings.Instance.RefreshProviderModelsNowSuccess, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(LocalizedStrings.Instance.RefreshProviderModelsNowFailed + ": " + ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (BtnRefreshProviderModelsNow != null)
                BtnRefreshProviderModelsNow.IsEnabled = !_deps.IsLocked();
        }
    }

    private void ChkCompression_OnChanged(object sender, RoutedEventArgs e) => SaveCompressionSettings();

    private void Compression_OnLostFocus(object sender, RoutedEventArgs e) => SaveCompressionSettings();

    private void SaveCompressionSettings()
    {
        if (_isApplyingSettings) return;
        if (TxtCompressionThreshold == null || TxtCompressionMinBlock == null || TxtCompressionMinSavings == null) return;
        var comp = _deps.GetCompressionSettings();
        comp.Enabled = ChkCompressionEnabled?.IsChecked == true;
        if (int.TryParse(TxtCompressionThreshold.Text?.Trim(), out var t) && t >= 0)
        {
            comp.Threshold = Math.Clamp(t, CompressionSettings.MinThreshold, CompressionSettings.MaxThreshold);
            TxtCompressionThreshold.Text = comp.Threshold.ToString();
        }
        if (int.TryParse(TxtCompressionMinBlock.Text?.Trim(), out var mb) && mb >= 1)
        {
            comp.MinBlockSize = Math.Clamp(mb, CompressionSettings.MinBlockSizeLimit, CompressionSettings.MaxBlockSizeLimit);
            TxtCompressionMinBlock.Text = comp.MinBlockSize.ToString();
        }
        if (int.TryParse(TxtCompressionMinSavings.Text?.Trim(), out var ms) && ms >= 0)
        {
            comp.MinSavings = Math.Clamp(ms, CompressionSettings.MinSavingsLimit, CompressionSettings.MaxSavingsLimit);
            TxtCompressionMinSavings.Text = comp.MinSavings.ToString();
        }
        comp.UseShortRef = ChkCompressionUseShortRef?.IsChecked != false;
        _deps.SaveCompressionSettings(comp);
    }

    private void BtnSaveCompression_OnClick(object sender, RoutedEventArgs e)
    {
        SaveCompressionSettings();
        MessageBox.Show(LocalizedStrings.Instance.CompressionSettingsSaved, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BtnRestoreCompressionDefault_OnClick(object sender, RoutedEventArgs e)
    {
        var comp = new CompressionSettings();
        _deps.SaveCompressionSettings(comp);
        _isApplyingSettings = true;
        try
        {
            ChkCompressionEnabled.IsChecked = comp.Enabled;
            TxtCompressionThreshold.Text = comp.Threshold.ToString();
            TxtCompressionMinBlock.Text = comp.MinBlockSize.ToString();
            TxtCompressionMinSavings.Text = comp.MinSavings.ToString();
            ChkCompressionUseShortRef.IsChecked = comp.UseShortRef;
        }
        finally
        {
            _isApplyingSettings = false;
        }
        MessageBox.Show(LocalizedStrings.Instance.CompressionSettingsSaved, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ApplyMemoryBankSettingsUi(AppSettings s)
    {
        if (TryMigrateMemoryBankSidecarModelRefs(s))
            _deps.SaveSettings(s);

        var multi = _deps.IsMultiSubKeyDeployment();
        var pendingAck = _deps.NeedsMultiUserRiskAcknowledgement(s);

        if (TxtMemoryBankMultiUser != null)
            TxtMemoryBankMultiUser.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
        if (TxtMemoryBankPendingAck != null)
            TxtMemoryBankPendingAck.Visibility = pendingAck ? Visibility.Visible : Visibility.Collapsed;
        if (BtnMemoryBankAckRisk != null)
            BtnMemoryBankAckRisk.Visibility = pendingAck ? Visibility.Visible : Visibility.Collapsed;

        if (ChkMemoryBank != null)
            ChkMemoryBank.IsChecked = s.MemoryBankEnabled;

        if (TxtMemoryBankModels != null) TxtMemoryBankModels.Text = s.MemoryBankRetrievalModelsRaw ?? "";
        if (TxtMemoryBankRetainDays != null) TxtMemoryBankRetainDays.Text = s.MemoryBankRetainDays.ToString();
        if (TxtMemoryBankMaxPerDay != null) TxtMemoryBankMaxPerDay.Text = s.MemoryBankMaxEntriesPerDay.ToString();
        if (TxtMemoryBankSnippetChars != null) TxtMemoryBankSnippetChars.Text = s.MemoryBankMaxSnippetChars.ToString();
        if (TxtMemoryBankInjectionChars != null) TxtMemoryBankInjectionChars.Text = s.MemoryBankMaxInjectionChars.ToString();
        if (TxtMemoryBankInjectionEntries != null) TxtMemoryBankInjectionEntries.Text = s.MemoryBankInjectionMaxEntries.ToString();
        if (TxtMemoryBankInjectIfMessagesAtMost != null) TxtMemoryBankInjectIfMessagesAtMost.Text = s.MemoryBankInjectIfMessagesAtMost.ToString();
        if (TxtMemoryBankPoolSize != null) TxtMemoryBankPoolSize.Text = s.MemoryBankRetrievalPoolSize.ToString();
        if (TxtMemoryBankDispatcherMaxTokens != null) TxtMemoryBankDispatcherMaxTokens.Text = s.MemoryBankDispatcherMaxTokens.ToString();

        var pickList = BuildMemoryBankModelPickList();

        _isApplyingSettings = true;
        try
        {
            if (CmbMemoryBankEmbeddingModel != null)
            {
                CmbMemoryBankEmbeddingModel.ItemsSource = pickList;
                var embId = s.MemoryBankEmbeddingProviderModelId ?? "";
                if (!pickList.Exists(x => x.ProviderModelId == embId))
                    embId = "";
                CmbMemoryBankEmbeddingModel.SelectedValue = embId;
            }

            if (CmbMemoryBankDispatcherModel != null)
            {
                CmbMemoryBankDispatcherModel.ItemsSource = pickList;
                var dId = s.MemoryBankDispatcherProviderModelId ?? "";
                if (!pickList.Exists(x => x.ProviderModelId == dId))
                    dId = "";
                CmbMemoryBankDispatcherModel.SelectedValue = dId;
            }

            SelectMemoryBankModeCombo(s.MemoryBankRetrievalMode);
            if (ChkMemoryBankVector != null) ChkMemoryBankVector.IsChecked = s.MemoryBankVectorEnabled;
            if (ChkMemoryBankDispatcher != null) ChkMemoryBankDispatcher.IsChecked = s.MemoryBankDispatcherEnabled;
        }
        finally
        {
            _isApplyingSettings = false;
        }

        RefreshMemoryBankControlsEnabled();
        RefreshMemoryBankSidecarStatsDisplay();
    }

    private List<MemoryBankModelPickItem> BuildMemoryBankModelPickList()
    {
        var loc = LocalizedStrings.Instance;
        var providers = _deps.GetAllProviders().Where(p => p.IsEnabled).ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var list = new List<MemoryBankModelPickItem>
        {
            new() { ProviderModelId = "", Display = loc.MemoryBankModelPickNone }
        };
        foreach (var m in _deps.GetAllModels()
                     .Where(m => m.IsEnabled && providers.ContainsKey(m.ProviderId))
                     .OrderBy(m => providers[m.ProviderId].Name, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(m => m.Priority)
                     .ThenBy(m => m.ModelName, StringComparer.OrdinalIgnoreCase))
        {
            var p = providers[m.ProviderId];
            list.Add(new MemoryBankModelPickItem
            {
                ProviderModelId = m.Id,
                Display = $"{p.Name} / {m.ModelName}"
            });
        }

        return list;
    }

    private bool TryMigrateMemoryBankSidecarModelRefs(AppSettings s)
    {
        var changed = false;
        if (string.IsNullOrWhiteSpace(s.MemoryBankEmbeddingProviderModelId) &&
            !string.IsNullOrWhiteSpace(s.MemoryBankEmbeddingProviderId) &&
            !string.IsNullOrWhiteSpace(s.MemoryBankEmbeddingModel))
        {
            var m = _deps.GetModelsByProviderId(s.MemoryBankEmbeddingProviderId.Trim())
                .FirstOrDefault(x => x.ModelName.Equals(s.MemoryBankEmbeddingModel.Trim(), StringComparison.OrdinalIgnoreCase));
            if (m != null)
            {
                s.MemoryBankEmbeddingProviderModelId = m.Id;
                changed = true;
            }
        }

        if (string.IsNullOrWhiteSpace(s.MemoryBankDispatcherProviderModelId) &&
            !string.IsNullOrWhiteSpace(s.MemoryBankDispatcherProviderId) &&
            !string.IsNullOrWhiteSpace(s.MemoryBankDispatcherModel))
        {
            var m = _deps.GetModelsByProviderId(s.MemoryBankDispatcherProviderId.Trim())
                .FirstOrDefault(x => x.ModelName.Equals(s.MemoryBankDispatcherModel.Trim(), StringComparison.OrdinalIgnoreCase));
            if (m != null)
            {
                s.MemoryBankDispatcherProviderModelId = m.Id;
                changed = true;
            }
        }

        return changed;
    }

    private void SyncLegacyFieldsFromProviderModelSelection(AppSettings s, string? providerModelId, bool embedding)
    {
        if (string.IsNullOrWhiteSpace(providerModelId))
        {
            if (embedding)
            {
                s.MemoryBankEmbeddingProviderId = "";
                s.MemoryBankEmbeddingModel = "";
            }
            else
            {
                s.MemoryBankDispatcherProviderId = "";
                s.MemoryBankDispatcherModel = "";
            }

            return;
        }

        var m = _deps.GetModelById(providerModelId.Trim());
        if (m == null) return;
        if (embedding)
        {
            s.MemoryBankEmbeddingProviderId = m.ProviderId;
            s.MemoryBankEmbeddingModel = m.ModelName;
        }
        else
        {
            s.MemoryBankDispatcherProviderId = m.ProviderId;
            s.MemoryBankDispatcherModel = m.ModelName;
        }
    }

    private void RefreshMemoryBankSidecarStatsDisplay()
    {
        if (TxtMemoryBankSidecarStats == null) return;
        try
        {
            var t = _deps.GetMemoryBankSidecarTotals();
            var dispTotal = t.DispatchPromptTokens + t.DispatchCompletionTokens;
            var loc = LocalizedStrings.Instance;
            var zh = loc.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            TxtMemoryBankSidecarStats.Text = zh
                ? $"嵌入 API：{t.EmbedCalls} 次，累计 prompt tokens ≈ {t.EmbedPromptTokens:N0}\n调度 API：{t.DispatchCalls} 次，prompt {t.DispatchPromptTokens:N0}，completion {t.DispatchCompletionTokens:N0}，合计 {dispTotal:N0}"
                : $"Embeddings: {t.EmbedCalls} calls, ~{t.EmbedPromptTokens:N0} prompt tokens\nDispatcher: {t.DispatchCalls} calls, prompt {t.DispatchPromptTokens:N0}, completion {t.DispatchCompletionTokens:N0}, total {dispTotal:N0}";
        }
        catch (Exception ex)
        {
            TxtMemoryBankSidecarStats.Text = ex.Message;
        }
    }

    private void BtnMemoryBankSidecarStatsRefresh_OnClick(object sender, RoutedEventArgs e) => RefreshMemoryBankSidecarStatsDisplay();

    private static void SelectMemoryBankModeCombo(System.Windows.Controls.ComboBox? combo, string? modeRaw)
    {
        if (combo == null) return;
        var norm = (modeRaw ?? "Recent").Trim();
        if (norm.Equals("Keyword", StringComparison.OrdinalIgnoreCase)) norm = "Keyword";
        else if (norm.Equals("Vector", StringComparison.OrdinalIgnoreCase)) norm = "Vector";
        else if (norm.Equals("Hybrid", StringComparison.OrdinalIgnoreCase)) norm = "Hybrid";
        else norm = "Recent";

        foreach (var item in combo.Items.OfType<System.Windows.Controls.ComboBoxItem>())
        {
            if (item.Tag is string st && st.Equals(norm, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void SelectMemoryBankModeCombo(string? modeRaw) => SelectMemoryBankModeCombo(CmbMemoryBankRetrievalMode, modeRaw);

    private void RefreshMemoryBankControlsEnabled()
    {
        var canEdit = !_deps.IsLocked();
        var s = _deps.LoadSettings();
        var pendingAck = _deps.NeedsMultiUserRiskAcknowledgement(s);
        var vecOn = ChkMemoryBankVector?.IsChecked == true;
        var dispOn = ChkMemoryBankDispatcher?.IsChecked == true;
        if (TxtMemoryBankModels != null) TxtMemoryBankModels.IsEnabled = canEdit;
        if (TxtMemoryBankRetainDays != null) TxtMemoryBankRetainDays.IsEnabled = canEdit;
        if (TxtMemoryBankMaxPerDay != null) TxtMemoryBankMaxPerDay.IsEnabled = canEdit;
        if (TxtMemoryBankSnippetChars != null) TxtMemoryBankSnippetChars.IsEnabled = canEdit;
        if (TxtMemoryBankInjectionChars != null) TxtMemoryBankInjectionChars.IsEnabled = canEdit;
        if (TxtMemoryBankInjectionEntries != null) TxtMemoryBankInjectionEntries.IsEnabled = canEdit;
        if (TxtMemoryBankInjectIfMessagesAtMost != null) TxtMemoryBankInjectIfMessagesAtMost.IsEnabled = canEdit;
        if (CmbMemoryBankRetrievalMode != null) CmbMemoryBankRetrievalMode.IsEnabled = canEdit;
        if (TxtMemoryBankPoolSize != null) TxtMemoryBankPoolSize.IsEnabled = canEdit;
        if (ChkMemoryBankVector != null) ChkMemoryBankVector.IsEnabled = canEdit;
        if (CmbMemoryBankEmbeddingModel != null) CmbMemoryBankEmbeddingModel.IsEnabled = canEdit && vecOn;
        if (ChkMemoryBankDispatcher != null) ChkMemoryBankDispatcher.IsEnabled = canEdit;
        if (CmbMemoryBankDispatcherModel != null) CmbMemoryBankDispatcherModel.IsEnabled = canEdit && dispOn;
        if (TxtMemoryBankDispatcherMaxTokens != null) TxtMemoryBankDispatcherMaxTokens.IsEnabled = canEdit && dispOn;
        if (BtnMemoryBankSidecarStatsRefresh != null) BtnMemoryBankSidecarStatsRefresh.IsEnabled = true;
        if (BtnClearMemoryBank != null) BtnClearMemoryBank.IsEnabled = canEdit;
        if (ChkMemoryBank != null) ChkMemoryBank.IsEnabled = canEdit;
        if (BtnMemoryBankAckRisk != null) BtnMemoryBankAckRisk.IsEnabled = canEdit && pendingAck;
    }

    private static bool ShowMemoryBankMultiUserConfirmDialog()
        => MessageBox.Show(
               LocalizedStrings.Instance.MemoryBankMultiUserConfirmBody,
               LocalizedStrings.Instance.MemoryBankMultiUserConfirmTitle,
               MessageBoxButton.YesNo,
               MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private void ChkMemoryBank_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        if (ChkMemoryBank?.IsChecked == true)
        {
            if (_deps.IsMultiSubKeyDeployment() && !s.MemoryBankMultiUserRiskAccepted)
            {
                if (!ShowMemoryBankMultiUserConfirmDialog())
                {
                    _isApplyingSettings = true;
                    try
                    {
                        if (ChkMemoryBank != null) ChkMemoryBank.IsChecked = false;
                    }
                    finally
                    {
                        _isApplyingSettings = false;
                    }

                    return;
                }

                s.MemoryBankMultiUserRiskAccepted = true;
            }

            s.MemoryBankEnabled = true;
        }
        else
        {
            s.MemoryBankEnabled = false;
            s.MemoryBankMultiUserRiskAccepted = false;
        }

        _deps.SaveSettings(s);
        ApplyMemoryBankSettingsUi(s);
    }

    private void BtnMemoryBankAckRisk_OnClick(object sender, RoutedEventArgs e)
    {
        if (!ShowMemoryBankMultiUserConfirmDialog())
            return;
        var s = _deps.LoadSettings();
        s.MemoryBankMultiUserRiskAccepted = true;
        _deps.SaveSettings(s);
        ApplyMemoryBankSettingsUi(s);
    }

    private void TxtMemoryBankNumericOrModels_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.MemoryBankRetrievalModelsRaw = TxtMemoryBankModels?.Text?.Trim() ?? "";
        if (int.TryParse(TxtMemoryBankRetainDays?.Text?.Trim(), out var rd)) s.MemoryBankRetainDays = Math.Clamp(rd, 1, 365);
        if (int.TryParse(TxtMemoryBankMaxPerDay?.Text?.Trim(), out var md)) s.MemoryBankMaxEntriesPerDay = Math.Clamp(md, 1, 50_000);
        if (int.TryParse(TxtMemoryBankSnippetChars?.Text?.Trim(), out var sc)) s.MemoryBankMaxSnippetChars = Math.Clamp(sc, 256, 100_000);
        if (int.TryParse(TxtMemoryBankInjectionChars?.Text?.Trim(), out var ic)) s.MemoryBankMaxInjectionChars = Math.Clamp(ic, 512, 500_000);
        if (int.TryParse(TxtMemoryBankInjectionEntries?.Text?.Trim(), out var ie)) s.MemoryBankInjectionMaxEntries = Math.Clamp(ie, 1, 100);
        if (int.TryParse(TxtMemoryBankInjectIfMessagesAtMost?.Text?.Trim(), out var im)) s.MemoryBankInjectIfMessagesAtMost = Math.Clamp(im, 0, 500);
        if (int.TryParse(TxtMemoryBankPoolSize?.Text?.Trim(), out var ps)) s.MemoryBankRetrievalPoolSize = Math.Clamp(ps, 10, 2000);
        if (int.TryParse(TxtMemoryBankDispatcherMaxTokens?.Text?.Trim(), out var dt)) s.MemoryBankDispatcherMaxTokens = Math.Clamp(dt, 64, 4096);
        _deps.SaveSettings(s);
        ApplyMemoryBankSettingsUi(s);
    }

    private void CmbMemoryBankRetrievalMode_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        if (CmbMemoryBankRetrievalMode?.SelectedItem is not System.Windows.Controls.ComboBoxItem it || it.Tag is not string tag) return;
        var s = _deps.LoadSettings();
        s.MemoryBankRetrievalMode = tag;
        _deps.SaveSettings(s);
    }

    private void ChkMemoryBankVector_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.MemoryBankVectorEnabled = ChkMemoryBankVector?.IsChecked == true;
        _deps.SaveSettings(s);
        RefreshMemoryBankControlsEnabled();
    }

    private void ChkMemoryBankDispatcher_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var s = _deps.LoadSettings();
        s.MemoryBankDispatcherEnabled = ChkMemoryBankDispatcher?.IsChecked == true;
        _deps.SaveSettings(s);
        RefreshMemoryBankControlsEnabled();
    }

    private void CmbMemoryBankEmbeddingModel_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var id = CmbMemoryBankEmbeddingModel?.SelectedValue as string ?? "";
        var s = _deps.LoadSettings();
        s.MemoryBankEmbeddingProviderModelId = id;
        SyncLegacyFieldsFromProviderModelSelection(s, id, embedding: true);
        _deps.SaveSettings(s);
    }

    private void CmbMemoryBankDispatcherModel_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSettings) return;
        var id = CmbMemoryBankDispatcherModel?.SelectedValue as string ?? "";
        var s = _deps.LoadSettings();
        s.MemoryBankDispatcherProviderModelId = id;
        SyncLegacyFieldsFromProviderModelSelection(s, id, embedding: false);
        _deps.SaveSettings(s);
    }

    private void BtnClearMemoryBank_OnClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(
                LocalizedStrings.Instance.MemoryBankClearConfirm,
                LocalizedStrings.Instance.Tip,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            var n = _deps.DeleteAllGlobalMemoryBank();
            MessageBox.Show(
                LocalizedStrings.Instance.MemoryBankCleared + $" ({n})",
                LocalizedStrings.Instance.Tip,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, LocalizedStrings.Instance.Error, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
