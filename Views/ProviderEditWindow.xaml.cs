using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Windows;
using System.Windows.Controls;
using ApiCargo.Data;
using ApiCargo.Helpers;
using ApiCargo.Models;
using ApiCargo.Resources;
using ApiCargo.ViewModels;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo.Views;

public partial class ProviderEditWindow : Window
{
    private readonly ProviderEditorDependencies _deps;
    private readonly HttpClient _testConnectionClient;
    private readonly Provider? _existing;
    private readonly Action<Provider> _onSave;
    private readonly ObservableCollection<ModelOption> _modelOptions = new();
    private bool _savedSuccessfully;
    private Provider? _tempCreatedProvider; // 临时创建的 Provider（用户取消时需删除）
    private bool _isTempProvider; // 标记是否是临时创建的 Provider

    public ProviderEditWindow(Provider? existing, Action<Provider> onSave)
        : this(existing, onSave, ProviderEditorDependencies.CreateRuntime())
    {
    }

    internal ProviderEditWindow(Provider? existing, Action<Provider> onSave, ProviderEditorDependencies dependencies)
    {
        _deps = dependencies;
        _testConnectionClient = CreateTestConnectionClient();
        InitializeComponent();
        _existing = existing;
        _onSave = onSave;
        Title = existing != null ? LocalizedStrings.Instance.EditProvider : LocalizedStrings.Instance.AddProvider;
        ModelOptionsList.ItemsSource = _modelOptions;
        Closing += ProviderEditWindow_OnClosing;

        // 始终显示「管理模型」按钮（新建和编辑都可用）
        BtnManageModels.Visibility = Visibility.Visible;
        
        // 初始化水印可见性
        UpdateApiBaseWatermark();
        ApplyRetailVisibility();
        
        if (existing != null)
        {
            TxtName.Text = existing.Name;
            TxtApiBase.Text = existing.ApiBase;
            TxtApiKey.Password = _deps.DecryptApiKey(existing);
            FillCapabilitiesFromProvider(existing);
            TxtContextWindow.Text = existing.ContextWindow.ToString();
            TxtCostPer1MInput.Text = existing.CostPer1MInput.ToString("G");
            TxtCostPer1MOutput.Text = existing.CostPer1MOutput.ToString("G");
            SliderSpeedScore.Value = Math.Clamp(existing.SpeedScore, 1, 100);
            SliderCodingScore.Value = Math.Clamp(existing.CodingScore, 1, 100);
            SliderReasoningScore.Value = Math.Clamp(existing.ReasoningScore, 1, 100);
            SliderAnalysisScore.Value = Math.Clamp(existing.AnalysisScore, 1, 100);
            TxtWeight.Text = existing.Weight > 0 ? existing.Weight.ToString() : "1";
            TxtRpmLimit.Text = existing.RpmLimit > 0 ? existing.RpmLimit.ToString() : "";
            
            // 编辑时：如果数据库有模型，显示勾选框；否则显示空提示
            LoadExistingModels(existing);
            ApplyCatalogSummaryToEditor(existing);
            if (_modelOptions.Count > 0)
            {
                // 有模型记录，显示勾选框
                PanelModelsCheckboxes.Visibility = Visibility.Visible;
                TxtModels.Visibility = Visibility.Collapsed;
                TxtNoModelsHint.Visibility = Visibility.Collapsed;
            }
            else
            {
                // 没有模型记录，显示空提示
                PanelModelsCheckboxes.Visibility = Visibility.Collapsed;
                TxtModels.Visibility = Visibility.Collapsed;
                TxtNoModelsHint.Visibility = Visibility.Visible;
            }
        }
        else
        {
            // 新建时显示手动填写框
            TxtModels.Visibility = Visibility.Visible;
            PanelModelsCheckboxes.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyRetailVisibility()
    {
        if (CardProviderCapabilities != null) CardProviderCapabilities.Visibility = Visibility.Visible;
        if (CardProviderScoring != null) CardProviderScoring.Visibility = Visibility.Visible;
    }

    private void ApplyProviderSummaryFields(Provider provider)
    {
        FillCapabilitiesFromProvider(provider);
        TxtContextWindow.Text = provider.ContextWindow > 0 ? provider.ContextWindow.ToString() : "";
        TxtCostPer1MInput.Text = provider.CostPer1MInput > 0 ? provider.CostPer1MInput.ToString("G") : "";
        TxtCostPer1MOutput.Text = provider.CostPer1MOutput > 0 ? provider.CostPer1MOutput.ToString("G") : "";
        SliderSpeedScore.Value = Math.Clamp(provider.SpeedScore, 1, 100);
        SliderCodingScore.Value = Math.Clamp(provider.CodingScore, 1, 100);
        SliderReasoningScore.Value = Math.Clamp(provider.ReasoningScore, 1, 100);
        SliderAnalysisScore.Value = Math.Clamp(provider.AnalysisScore, 1, 100);
    }

    private void ApplyCatalogSummaryToEditor(Provider provider)
    {
        var models = _deps.GetModelsByProviderId(provider.Id);
        var summary = new Provider
        {
            Id = provider.Id,
            Name = provider.Name,
            ApiBase = provider.ApiBase,
            ApiKeyEncrypted = provider.ApiKeyEncrypted,
            ModelsRaw = provider.ModelsRaw,
            IsEnabled = provider.IsEnabled,
            Priority = provider.Priority,
            CreatedAt = provider.CreatedAt,
            CapabilitiesRaw = provider.CapabilitiesRaw,
            ContextWindow = provider.ContextWindow,
            CostPer1MInput = provider.CostPer1MInput,
            CostPer1MOutput = provider.CostPer1MOutput,
            SpeedScore = provider.SpeedScore,
            CodingScore = provider.CodingScore,
            ReasoningScore = provider.ReasoningScore,
            AnalysisScore = provider.AnalysisScore,
            QualityScore = provider.QualityScore,
            Weight = provider.Weight,
            RpmLimit = provider.RpmLimit
        };

        if (!ProviderCatalogSummaryHelper.TryApplyToProvider(summary, models, preserveExplicitCapabilities: true))
        {
            return;
        }

        ApplyProviderSummaryFields(summary);

        if (!string.IsNullOrWhiteSpace(provider.CapabilitiesRaw))
        {
            FillCapabilitiesFromProvider(provider);
        }
    }

    /// <summary>加载已有服务商的模型列表（勾选框形式）</summary>
    private void LoadExistingModels(Provider provider)
    {
        _modelOptions.Clear();
        
        // 先从 ProviderModels 表查询
        var models = _deps.GetModelsByProviderId(provider.Id);
        
        // 如果 ProviderModels 表为空，但 Provider 表有 ModelsRaw 数据（老数据兼容）
        if (models.Count == 0 && !string.IsNullOrWhiteSpace(provider.ModelsRaw))
        {
            // 从 ModelsRaw 创建临时模型记录
            var modelNames = provider.ModelsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var name in modelNames)
            {
                _modelOptions.Add(new ModelOption
                {
                    Name = name.Trim(),
                    IsSelected = true // 默认勾选
                });
            }
        }
        else
        {
            // 使用 ProviderModels 表的数据
            foreach (var m in models)
            {
                _modelOptions.Add(new ModelOption
                {
                    Name = m.ModelName,
                    IsSelected = m.IsEnabled
                });
            }
        }
    }

    private void SyncProviderModelsSelection(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId) || PanelModelsCheckboxes.Visibility != Visibility.Visible) return;

        var selectedNames = _modelOptions
            .Where(option => option.IsSelected)
            .Select(option => option.Name.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var model in _deps.GetModelsByProviderId(providerId))
        {
            model.IsEnabled = selectedNames.Contains(model.ModelName);
            _deps.SaveModel(model);
        }
    }

    private void DeleteTemporaryProvider()
    {
        if (_tempCreatedProvider == null) return;

        try
        {
            _deps.DeleteModelsByProviderId(_tempCreatedProvider.Id);
            _deps.DeleteProvider(_tempCreatedProvider.Id);
        }
        catch
        {
            // 忽略清理阶段异常，避免取消关闭被打断
        }
        finally
        {
            _tempCreatedProvider = null;
            _isTempProvider = false;
        }
    }

    private void TxtApiBase_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateApiBaseWatermark();
    }

    private void FillCapabilitiesFromProvider(Provider p)
    {
        var caps = new HashSet<string>(p.Capabilities, StringComparer.OrdinalIgnoreCase);
        ChkCapCoding.IsChecked = caps.Contains("coding");
        ChkCapReasoning.IsChecked = caps.Contains("reasoning");
        ChkCapVision.IsChecked = caps.Contains("vision");
        ChkCapToolCalls.IsChecked = caps.Contains(ModelCapabilityHelper.ToolCalls);
        ChkCapComputerUse.IsChecked = caps.Contains(ModelCapabilityHelper.ComputerUse);
        ChkCapLongContext.IsChecked = caps.Contains("long-context");
        ChkCapAnalysis.IsChecked = caps.Contains("analysis");
        ChkCapChat.IsChecked = caps.Contains("chat");
    }

    private static string[] GetCapabilitiesFromCheckboxes(
        System.Windows.Controls.CheckBox coding,
        System.Windows.Controls.CheckBox reasoning,
        System.Windows.Controls.CheckBox vision,
        System.Windows.Controls.CheckBox toolCalls,
        System.Windows.Controls.CheckBox computerUse,
        System.Windows.Controls.CheckBox longContext,
        System.Windows.Controls.CheckBox analysis,
        System.Windows.Controls.CheckBox chat)
    {
        var list = new List<string>();
        if (coding.IsChecked == true) list.Add("coding");
        if (reasoning.IsChecked == true) list.Add("reasoning");
        if (vision.IsChecked == true) list.Add("vision");
        if (toolCalls.IsChecked == true) list.Add(ModelCapabilityHelper.ToolCalls);
        if (computerUse.IsChecked == true) list.Add(ModelCapabilityHelper.ComputerUse);
        if (longContext.IsChecked == true) list.Add("long-context");
        if (analysis.IsChecked == true) list.Add("analysis");
        if (chat.IsChecked == true) list.Add("chat");
        return [.. list];
    }

    private void FillModelOptions(string? modelsRaw, IReadOnlyList<string>? selectedModels = null)
    {
        _modelOptions.Clear();
        if (string.IsNullOrWhiteSpace(modelsRaw)) return;
        var names = modelsRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selectedSet = selectedModels != null ? new HashSet<string>(selectedModels, StringComparer.OrdinalIgnoreCase) : null;
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            _modelOptions.Add(new ModelOption
            {
                Name = name.Trim(),
                IsSelected = selectedSet == null || selectedSet.Contains(name.Trim())
            });
        }
    }



    private async void BtnTest_OnClick(object sender, RoutedEventArgs e)
    {
        var baseUrlRaw = (TxtApiBase.Text ?? "").Trim();
        var baseUrl = baseUrlRaw.TrimEnd('/');
        var key = TxtApiKey.Password ?? "";
        if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(key))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterApiAddressAndKey, LocalizedStrings.Instance.TestConnectionTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        BtnTest.IsEnabled = false;
        try
        {
            var preferredModel = !string.IsNullOrWhiteSpace(TxtModels.Text)
                ? (TxtModels.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "qwen3.5-plus"
                : _modelOptions.FirstOrDefault(m => m.IsSelected)?.Name ?? "qwen3.5-plus";
            var probe = await ProviderProbeHelper.ProbeAsync(_testConnectionClient, baseUrl, key, preferredModel).ConfigureAwait(true);
            if (probe.Success)
            {
                if (!IsLoaded) return;
                MessageBox.Show(LocalizedStrings.Instance.ConnectionSuccess, LocalizedStrings.Instance.TestConnectionTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                if (IsLoaded)
                    ShowFriendlyConnectionFailure(probe.StatusCode);
            }
        }
        catch (Exception ex)
        {
            if (IsLoaded)
                ShowFriendlyConnectionFailure(ex);
        }
        finally
        {
            if (IsLoaded && BtnTest != null)
                BtnTest.IsEnabled = true;
        }
    }

    private void ShowFriendlyConnectionFailure(HttpStatusCode statusCode)
    {
        var detail = statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LocalizedStrings.Instance.FriendlyConnectionUnauthorized,
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => LocalizedStrings.Instance.FriendlyConnectionNotFound,
            (HttpStatusCode)429 => LocalizedStrings.Instance.FriendlyConnectionRateLimited,
            HttpStatusCode.BadRequest => LocalizedStrings.Instance.FriendlyConnectionBadRequest,
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError
                => LocalizedStrings.Instance.FriendlyConnectionServerError,
            _ => LocalizedStrings.Instance.FriendlyConnectionUnknown
        };

        MessageBox.Show(
            $"{detail}\n\nHTTP {(int)statusCode} {statusCode}",
            LocalizedStrings.Instance.TestConnectionTitle,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void ShowFriendlyConnectionFailure(Exception ex)
    {
        var detail = ex switch
        {
            TaskCanceledException => LocalizedStrings.Instance.FriendlyConnectionTimeout,
            TimeoutException => LocalizedStrings.Instance.FriendlyConnectionTimeout,
            HttpRequestException httpEx when httpEx.StatusCode is { } statusCode => GetFriendlyConnectionMessage(statusCode),
            _ => LocalizedStrings.Instance.FriendlyConnectionUnknown
        };

        MessageBox.Show(
            $"{detail}\n\n{ex.Message}",
            LocalizedStrings.Instance.TestConnectionTitle,
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static string GetFriendlyConnectionMessage(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => LocalizedStrings.Instance.FriendlyConnectionUnauthorized,
            HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => LocalizedStrings.Instance.FriendlyConnectionNotFound,
            (HttpStatusCode)429 => LocalizedStrings.Instance.FriendlyConnectionRateLimited,
            HttpStatusCode.BadRequest => LocalizedStrings.Instance.FriendlyConnectionBadRequest,
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.InternalServerError
                => LocalizedStrings.Instance.FriendlyConnectionServerError,
            _ => LocalizedStrings.Instance.FriendlyConnectionUnknown
        };
    }

    private void BtnOk_OnClick(object sender, RoutedEventArgs e)
    {
        var name = (TxtName.Text ?? "").Trim();
        var apiBase = (TxtApiBase.Text ?? "").Trim().TrimEnd('/');
        var apiKey = TxtApiKey.Password ?? "";
        var modelsRaw = PanelModelsCheckboxes.Visibility == Visibility.Visible
            ? string.Join(", ", _modelOptions.Where(m => m.IsSelected).Select(m => m.Name))
            : (TxtModels.Text ?? "").Trim();
        modelsRaw = _deps.NormalizeModelsRaw(modelsRaw);
        if (string.IsNullOrEmpty(name)) { MessageBox.Show(LocalizedStrings.Instance.PleaseEnterPlatformName, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrEmpty(apiBase)) { MessageBox.Show(LocalizedStrings.Instance.PleaseEnterApiAddress, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        if (string.IsNullOrEmpty(apiKey)) { MessageBox.Show(LocalizedStrings.Instance.PleaseEnterApiKey, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        var caps = GetCapabilitiesFromCheckboxes(
            ChkCapCoding,
            ChkCapReasoning,
            ChkCapVision,
            ChkCapToolCalls,
            ChkCapComputerUse,
            ChkCapLongContext,
            ChkCapAnalysis,
            ChkCapChat);
        
        // 解析数字，支持多种格式（中文环境使用逗号作为小数点的情况）
        int.TryParse(TxtContextWindow.Text, out var contextWindow);
        
        // 尝试多种方式解析 decimal（先当前文化，再 InvariantCulture）
        var costIn = ParseDecimalFlexible(TxtCostPer1MInput.Text);
        var costOut = ParseDecimalFlexible(TxtCostPer1MOutput.Text);
        
        int.TryParse(TxtWeight.Text, out var weight);
        int.TryParse(TxtRpmLimit.Text, out var rpmLimit);
        
        Provider p;
        
        if (_isTempProvider && _tempCreatedProvider != null)
        {
            // 临时创建的 Provider：直接更新，不新建（避免 ID 不一致导致模型关联丢失）
            p = _tempCreatedProvider;
            p.Name = name;
            p.ApiBase = apiBase;
            p.ApiKeyEncrypted = AesHelper.Encrypt(apiKey);
            p.ModelsRaw = modelsRaw;
            p.CapabilitiesRaw = string.Join(", ", caps);
            p.ContextWindow = contextWindow;
            p.CostPer1MInput = costIn;
            p.CostPer1MOutput = costOut;
            p.Weight = weight <= 0 ? 1 : weight;
            p.RpmLimit = Math.Max(0, rpmLimit);
            p.SpeedScore = (int)Math.Clamp(SliderSpeedScore.Value, 1, 100);
            p.CodingScore = (int)Math.Clamp(SliderCodingScore.Value, 1, 100);
            p.ReasoningScore = (int)Math.Clamp(SliderReasoningScore.Value, 1, 100);
            p.AnalysisScore = (int)Math.Clamp(SliderAnalysisScore.Value, 1, 100);
            _deps.SaveProvider(p);
            _deps.EnsureCatalogFromModelsRaw(p, false);
            SyncProviderModelsSelection(p.Id);
            _isTempProvider = false;
            _tempCreatedProvider = null;
            _onSave(p);
        }
        else
        {
            // 编辑已有服务商或普通新建
            p = _existing ?? new Provider();
            p.Name = name;
            p.ApiBase = apiBase;
            p.ApiKeyEncrypted = AesHelper.Encrypt(apiKey);
            p.ModelsRaw = modelsRaw;
            p.CapabilitiesRaw = string.Join(", ", caps);
            p.ContextWindow = contextWindow;
            p.CostPer1MInput = costIn;
            p.CostPer1MOutput = costOut;
            p.Weight = weight <= 0 ? 1 : weight;
            p.RpmLimit = Math.Max(0, rpmLimit);
            p.SpeedScore = (int)Math.Clamp(SliderSpeedScore.Value, 1, 100);
            p.CodingScore = (int)Math.Clamp(SliderCodingScore.Value, 1, 100);
            p.ReasoningScore = (int)Math.Clamp(SliderReasoningScore.Value, 1, 100);
            p.AnalysisScore = (int)Math.Clamp(SliderAnalysisScore.Value, 1, 100);
            if (_existing == null)
            {
                p.Id = Guid.NewGuid().ToString();
                p.CreatedAt = DateTime.UtcNow;
                p.Priority = _deps.GetProviderCount();
            }
            _onSave(p);
            _deps.EnsureCatalogFromModelsRaw(p, false);
            SyncProviderModelsSelection(p.Id);
        }
        
        try
        {
            _savedSuccessfully = true;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"保存失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>灵活解析 decimal，支持多种数字格式</summary>
    private static decimal ParseDecimalFlexible(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        
        // 标准化输入：替换中文逗号为英文点号
        var normalized = text.Trim().Replace(',', '.').Replace(',', '.');
        
        // 先尝试当前文化解析
        if (decimal.TryParse(normalized, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.CurrentCulture, out var result))
            return result;
        
        // 再尝试 InvariantCulture 解析
        if (decimal.TryParse(normalized, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out result))
            return result;
        
        return 0m;
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        try { Close(); } catch { /* 避免关闭时重入或已关闭导致的异常 */ }
    }

    /// <summary>从模型管理窗口调用，更新 API 地址</summary>
    private void ProviderEditWindow_OnClosing(object? sender, CancelEventArgs e)
    {
        if (_savedSuccessfully) return;
        DeleteTemporaryProvider();
    }

    public void UpdateApiBase(string apiUrl)
    {
        TxtApiBase.Text = apiUrl;
        UpdateApiBaseWatermark();
    }

    /// <summary>更新 API 地址输入框的水印显示</summary>
    private void UpdateApiBaseWatermark()
    {
        if (string.IsNullOrWhiteSpace(TxtApiBase.Text))
        {
            TxtApiBaseWatermark.Visibility = Visibility.Visible;
        }
        else
        {
            TxtApiBaseWatermark.Visibility = Visibility.Collapsed;
        }
    }

    private void BtnManageModels_OnClick(object sender, RoutedEventArgs e)
    {
        var name = (TxtName.Text ?? "").Trim();
        var apiBase = (TxtApiBase.Text ?? "").Trim().TrimEnd('/');
        var apiKey = TxtApiKey.Password ?? "";

        // 只验证平台名称和 API Key
        if (string.IsNullOrEmpty(name))
        {
            System.Windows.MessageBox.Show("请先填写平台名称。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            TxtName.Focus();
            return;
        }

        if (false && string.IsNullOrEmpty(apiKey))
        {
            System.Windows.MessageBox.Show("请先填写 API Key。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            TxtApiKey.Focus();
            return;
        }

        Provider providerToEdit;

        if (_existing != null)
        {
            // 编辑已有服务商
            providerToEdit = _existing;
        }
        else
        {
            // 新建：先临时保存，获取 ID（API 地址可以为空，用户可在管理模型中导入预设）
            providerToEdit = ProviderEditWindowLogic.BuildTemporaryProvider(
                name,
                apiBase,
                string.IsNullOrWhiteSpace(apiKey) ? "" : AesHelper.Encrypt(apiKey),
                _deps.GetProviderCount());

            // 临时保存（用户后续点保存时会覆盖）
            _deps.SaveProvider(providerToEdit);
            _tempCreatedProvider = providerToEdit;
            _isTempProvider = true;
        }

        var window = _deps.CreateProviderModelsEditWindow(providerToEdit);
        window.Owner = this;
        var result = window.ShowDialog();

        // 如果用户保存了模型，刷新 UI
        if (result == true)
        {
            LoadExistingModels(providerToEdit);
            ApplyCatalogSummaryToEditor(providerToEdit);
            if (_modelOptions.Count > 0)
            {
                PanelModelsCheckboxes.Visibility = Visibility.Visible;
                TxtModels.Visibility = Visibility.Collapsed;
                TxtNoModelsHint.Visibility = Visibility.Collapsed;
            }
            else
            {
                PanelModelsCheckboxes.Visibility = Visibility.Collapsed;
                TxtModels.Visibility = Visibility.Collapsed;
                TxtNoModelsHint.Visibility = Visibility.Visible;
            }
        }
        
        // 如果用户取消或关闭窗口，且是临时创建的，删除它
        if (result != true)
            DeleteTemporaryProvider();
    }

    private HttpClient CreateTestConnectionClient()
    {
        var handler = new HttpClientHandler();
        handler.ServerCertificateCustomValidationCallback = (_, __, ___, sslPolicyErrors) =>
        {
            if (_deps.ShouldSkipSslCertificateValidation()) return true;
            return sslPolicyErrors == SslPolicyErrors.None;
        };
        return new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(15) };
    }
}
