using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using ApiCargo.Helpers;
using ApiCargo.Models;

namespace ApiCargo.Views;

/// <summary>
/// 模型管理窗口 - 导入预设模板
/// 
/// ⚠️ 免责声明：
/// - 本预设模板中的模型名称、API 地址、评分、价格等信息仅供参考，具体以各服务商官方文档为准
/// - 模型能力评分（Coding/Reasoning/Analysis 等）为社区经验总结，非官方评测数据
/// - 模型价格可能随时调整，请以各服务商官方定价为准
/// - 所有商标与品牌归各自权利人所有，本软件与上述公司无隶属关系
/// </summary>

public partial class ProviderModelsEditWindow : Window
{
    private readonly ProviderEditorDependencies _deps;
    private readonly Provider _provider;
    private readonly ObservableCollection<ProviderModel> _models = new();
    private readonly List<ProviderModel> _originalModels = new();

    public ProviderModelsEditWindow(Provider provider)
        : this(provider, ProviderEditorDependencies.CreateRuntime())
    {
    }

    internal ProviderModelsEditWindow(Provider provider, ProviderEditorDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        _provider = provider;
        Title = $"管理模型 - {provider.Name}";
        ModelGrid.ItemsSource = _models;
        LoadModels();
        ApplyRetailVisibility();
    }

    private void ApplyRetailVisibility()
    {
        foreach (var column in ModelGrid.Columns)
            column.Visibility = Visibility.Visible;
    }

    private void LoadModels()
    {
        _models.Clear();
        _originalModels.Clear();

        var existingModels = _deps.GetModelsByProviderId(_provider.Id);
        foreach (var m in existingModels)
        {
            _models.Add(CloneModel(m));
            _originalModels.Add(CloneModel(m));
        }
    }

    private static ProviderModel CloneModel(ProviderModel m)
    {
        return new ProviderModel
        {
            Id = m.Id,
            ProviderId = m.ProviderId,
            ModelName = m.ModelName,
            IsEnabled = m.IsEnabled,
            ContextWindow = m.ContextWindow,
            CostPer1MInput = m.CostPer1MInput,
            CostPer1MOutput = m.CostPer1MOutput,
            SpeedScore = m.SpeedScore,
            CodingScore = m.CodingScore,
            ReasoningScore = m.ReasoningScore,
            AnalysisScore = m.AnalysisScore,
            QualityScore = m.QualityScore,
            CapabilitiesRaw = m.CapabilitiesRaw,
            Weight = m.Weight,
            RpmLimit = m.RpmLimit,
            Priority = m.Priority,
            CreatedAt = m.CreatedAt
        };
    }

    private void BtnAddModel_OnClick(object sender, RoutedEventArgs e)
    {
        _models.Add(new ProviderModel
        {
            Id = Guid.NewGuid().ToString(),
            ProviderId = _provider.Id,
            ModelName = "new-model",
            IsEnabled = true,
            ContextWindow = 100000,
            CostPer1MInput = 0.001m,
            CostPer1MOutput = 0.003m,
            SpeedScore = 50,
            CodingScore = 50,
            ReasoningScore = 50,
            AnalysisScore = 50,
            QualityScore = 50,
            CapabilitiesRaw = ModelCapabilityHelper.BuildDefaultCapabilitiesRaw("new-model", 100000, _provider.CapabilitiesRaw),
            Weight = 1,
            RpmLimit = 0,
            Priority = 100,
            CreatedAt = DateTime.UtcNow
        });
    }

    private void BtnAddPreset_OnClick(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        
        // 国际服务商
        menu.Items.Add(CreatePresetMenuItem("🇺🇸 OpenAI", "openai"));
        menu.Items.Add(CreatePresetMenuItem("🇺🇸 Anthropic (Claude)", "anthropic"));
        menu.Items.Add(CreatePresetMenuItem("🇺🇸 Google (Gemini)", "google"));
        menu.Items.Add(CreatePresetMenuItem("🇺🇸 Groq (Llama)", "groq"));
        menu.Items.Add(CreatePresetMenuItem("🇫🇷 Mistral", "mistral"));
        menu.Items.Add(CreatePresetMenuItem("🇮🇱 Cohere", "cohere"));
        menu.Items.Add(CreatePresetMenuItem("🇸🇦 xAI (Grok)", "xai"));
        
        menu.Items.Add(new System.Windows.Controls.Separator());
        
        // 国内服务商
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 DeepSeek", "deepseek"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 月之暗面 (Kimi)", "kimi"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 Kimi Coding (k2p5)", "kimi-coding"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 智谱 AI (GLM)", "zhipu"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 阿里 (通义)", "ali"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 阿里 (bailian coding)", "bailian"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 百度 (文心)", "baidu"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 字节 (豆包 Volces)", "volces"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 腾讯 (混元)", "tencent"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 MiniMax", "minimax"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 MiniMax Coding Plan", "minimax-coding"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 零一万物", "lingyi"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 百川智能", "baichuan"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 商汤", "sensetime"));
        menu.Items.Add(CreatePresetMenuItem("🇨🇳 讯飞 (星火)", "iflytek"));

        menu.IsOpen = true;
    }

    private System.Windows.Controls.MenuItem CreatePresetMenuItem(string header, string presetKey)
    {
        var item = new System.Windows.Controls.MenuItem { Header = header };
        item.Click += (_, __) => ImportPreset(presetKey);
        return item;
    }

    private void ImportPreset(string presetName)
    {
        var presetModels = presetName switch
        {
            // 国际
            "openai" => GetOpenAiPreset(),
            "anthropic" => GetAnthropicPreset(),
            "google" => GetGooglePreset(),
            "groq" => GetGroqPreset(),
            "mistral" => GetMistralPreset(),
            "cohere" => GetCoherePreset(),
            "xai" => GetXaiPreset(),
            // 国内
            "deepseek" => GetDeepSeekPreset(),
            "kimi" => GetKimiPreset(),
            "kimi-coding" => GetKimiCodingPreset(),
            "zhipu" => GetZhipuPreset(),
            "ali" => GetAliPreset(),
            "bailian" => GetBailianPreset(),
            "baidu" => GetBaiduPreset(),
            "volces" => GetVolcesPreset(),
            "tencent" => GetTencentPreset(),
            "minimax" => GetMiniMaxPreset(),
            "minimax-coding" => GetMiniMaxCodingPreset(),
            "lingyi" => GetLingyiPreset(),
            "baichuan" => GetBaichuanPreset(),
            "sensetime" => GetSenseTimePreset(),
            "iflytek" => GetIFlyTekPreset(),
            _ => new List<ProviderModel>()
        };

        if (presetModels.Count == 0)
        {
            System.Windows.MessageBox.Show("暂无该预设模板。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 如果已有模型，提示用户确认是否清空（避免不同服务商模型混合）
        if (_models.Count > 0)
        {
            var result = System.Windows.MessageBox.Show(
                $"当前已有 {_models.Count} 个模型。\n\n导入新预设会清空现有模型，避免不同服务商的模型混用导致 API 调用失败。\n\n确定要继续吗？",
                "确认导入",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            
            if (result != MessageBoxResult.Yes)
            {
                return;
            }
            
            // 清空现有模型列表
            _models.Clear();
        }

        // 同时更新 Provider 的 API Base URL
        var apiUrl = presetName switch
        {
            // 国际
            "openai" => "https://api.openai.com/v1",
            "anthropic" => "https://api.anthropic.com/v1",
            "google" => "https://generativelanguage.googleapis.com/v1beta",
            "groq" => "https://api.groq.com/openai/v1",
            "mistral" => "https://api.mistral.ai/v1",
            "cohere" => "https://api.cohere.com/v1",
            "xai" => "https://api.x.ai/v1",
            // 国内
            "deepseek" => "https://api.deepseek.com/v1",
            "kimi" => "https://api.moonshot.cn/v1",
            "kimi-coding" => "https://api.kimi.com/coding/v1",
            "zhipu" => "https://open.bigmodel.cn/api/paas/v4",
            "ali" => "https://dashscope.aliyuncs.com/compatible-mode/v1",
            "bailian" => "https://coding.dashscope.aliyuncs.com/v1",
            "baidu" => "https://qianfan.baidubce.com/v1", // 百度千帆 v1 是稳定版本
            "volces" => "https://ark.cn-beijing.volces.com/api/v3",
            "tencent" => "https://api.hunyuan.cloud.tencent.com/v1",
            "minimax" => "https://api.minimax.chat/v1",
            "minimax-coding" => "https://api.minimax.chat/v1",
            "lingyi" => "https://api.lingyiwanwu.com/v1",
            "baichuan" => "https://api.baichuan-ai.com/v1",
            "sensetime" => "https://api.sensenova.cn/v1",
            "iflytek" => "https://spark-api-open.xf-yun.com/v1",
            _ => null
        };

        if (!string.IsNullOrEmpty(apiUrl))
        {
            // 强制刷新 UI（如果父窗口还在）
            System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (Owner is ProviderEditWindow editWindow)
                {
                    editWindow.UpdateApiBase(apiUrl);
                }
            });
        }

        // 导入预设模型
        var added = 0;
        foreach (var m in presetModels)
        {
            m.Id = Guid.NewGuid().ToString();
            m.ProviderId = _provider.Id;
            m.CreatedAt = DateTime.UtcNow;
            _models.Add(m);
            added++;
        }

        System.Windows.MessageBox.Show($"已导入 {added} 个模型，并已更新 API 地址为：{apiUrl}", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static List<ProviderModel> GetOpenAiPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("gpt-5.4", "GPT-5.4", 1050000, 0.0025m, 0.015m, 88, 98, 96, 95, 5),
            CreateModel("gpt-5.4-2026-03-05", "GPT-5.4 (2026-03-05)", 1050000, 0.0025m, 0.015m, 88, 98, 96, 95, 5),
            CreateModel("gpt-5.4-pro", "GPT-5.4 Pro", 1050000, 0.0025m, 0.015m, 85, 99, 97, 96, 3),
            CreateModel("gpt-4o", "GPT-4o", 128000, 0.005m, 0.015m, 85, 90, 85, 85, 10),
            CreateModel("gpt-4o-mini", "GPT-4o-mini", 128000, 0.00015m, 0.0006m, 95, 75, 70, 75, 20),
            CreateModel("o1", "o1", 128000, 0.015m, 0.060m, 50, 85, 98, 90, 3),
            CreateModel("o1-mini", "o1-mini", 128000, 0.003m, 0.012m, 60, 80, 95, 85, 4),
            CreateModel("o3", "o3", 128000, 0.015m, 0.060m, 55, 90, 97, 92, 3),
            CreateModel("o3-pro", "o3 Pro", 128000, 0.020m, 0.080m, 50, 92, 98, 94, 2),
            CreateModel("o4-mini", "o4-mini", 128000, 0.005m, 0.020m, 70, 85, 90, 88, 8),
            CreateModel("gpt-4.1", "GPT-4.1", 128000, 0.01m, 0.03m, 75, 88, 88, 88, 8),
            CreateModel("gpt-4.1-mini", "GPT-4.1 Mini", 128000, 0.002m, 0.008m, 85, 80, 80, 80, 15),
            CreateModel("gpt-4.1-nano", "GPT-4.1 Nano", 128000, 0.0005m, 0.002m, 95, 70, 70, 70, 25),
            CreateModel("gpt-4-turbo", "GPT-4 Turbo", 128000, 0.01m, 0.03m, 75, 85, 85, 85, 10),
            CreateModel("gpt-4", "GPT-4", 128000, 0.01m, 0.03m, 70, 85, 85, 85, 12),
            CreateModel("gpt-3.5-turbo", "GPT-3.5 Turbo", 16385, 0.0005m, 0.0015m, 90, 65, 65, 65, 30)
        };
    }

    private static List<ProviderModel> GetAnthropicPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("claude-opus-4-6", "Claude Opus 4.6", 200000, 0.015m, 0.075m, 70, 95, 95, 95, 3),
            CreateModel("claude-sonnet-4-6", "Claude Sonnet 4.6", 200000, 0.003m, 0.015m, 85, 96, 93, 95, 5),
            CreateModel("claude-haiku-4-5-20251001", "Claude Haiku 4.5", 200000, 0.00025m, 0.00125m, 95, 85, 85, 85, 20),
            CreateModel("claude-opus-4-20250514", "Claude Opus 4", 200000, 0.015m, 0.075m, 70, 94, 94, 94, 3),
            CreateModel("claude-sonnet-4-20250514", "Claude Sonnet 4", 200000, 0.003m, 0.015m, 85, 95, 92, 94, 5),
            CreateModel("claude-3-5-sonnet-20241022", "Claude 3.5 Sonnet", 200000, 0.003m, 0.015m, 80, 93, 90, 92, 8),
            CreateModel("claude-3-opus-20240229", "Claude 3 Opus", 200000, 0.015m, 0.075m, 70, 90, 92, 90, 4),
            CreateModel("claude-3-haiku-20240307", "Claude 3 Haiku", 200000, 0.00025m, 0.00125m, 95, 80, 80, 80, 25)
        };
    }

    private static List<ProviderModel> GetGooglePreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("gemini-2.5-pro", "Gemini 2.5 Pro", 1000000, 0.00125m, 0.005m, 85, 90, 88, 92, 5),
            CreateModel("gemini-2.5-flash", "Gemini 2.5 Flash", 1000000, 0.0001m, 0.0004m, 95, 80, 78, 85, 15),
            CreateModel("gemini-2.5-flash-lite", "Gemini 2.5 Flash Lite", 1000000, 0.00005m, 0.0002m, 98, 75, 70, 80, 25),
            CreateModel("gemini-2.0-flash", "Gemini 2.0 Flash", 1000000, 0.0001m, 0.0004m, 95, 80, 78, 85, 15),
            CreateModel("gemini-2.0-flash-lite", "Gemini 2.0 Flash Lite", 1000000, 0.00005m, 0.0002m, 98, 75, 70, 80, 25),
            CreateModel("gemini-2.0-pro-exp", "Gemini 2.0 Pro Exp", 1000000, 0.00125m, 0.005m, 85, 88, 86, 90, 6),
            CreateModel("gemini-3.1-pro", "Gemini 3.1 Pro", 1000000, 0.00125m, 0.005m, 85, 88, 86, 90, 6),
            CreateModel("gemini-3-flash", "Gemini 3 Flash", 1000000, 0.0001m, 0.0004m, 95, 78, 75, 82, 18),
            CreateModel("gemini-1.5-pro", "Gemini 1.5 Pro", 2000000, 0.00125m, 0.005m, 75, 85, 85, 88, 10),
            CreateModel("gemini-1.5-flash", "Gemini 1.5 Flash", 1000000, 0.000075m, 0.0003m, 90, 75, 72, 80, 20),
            CreateModel("gemini-ultra", "Gemini Ultra", 2000000, 0.005m, 0.02m, 70, 88, 88, 90, 5)
        };
    }

    private static List<ProviderModel> GetGroqPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("llama-4-maverick-17b-128e-instruct", "Llama 4 Maverick", 128000, 0.0001m, 0.0003m, 95, 85, 80, 82, 10),
            CreateModel("llama-4-scout-17b-16e-instruct", "Llama 4 Scout", 128000, 0.00005m, 0.00015m, 98, 80, 75, 78, 20),
            CreateModel("llama-3.3-70b", "Llama 3.3 70B", 128000, 0.0001m, 0.0003m, 90, 85, 82, 85, 12),
            CreateModel("llama-3.3-8b", "Llama 3.3 8B", 128000, 0.00005m, 0.00015m, 98, 75, 70, 75, 25),
            CreateModel("llama-3.1-405b", "Llama 3.1 405B", 128000, 0.0002m, 0.0006m, 85, 88, 85, 88, 8),
            CreateModel("llama-3.1-70b", "Llama 3.1 70B", 128000, 0.0001m, 0.0003m, 90, 85, 82, 85, 12),
            CreateModel("llama-3-8b", "Llama 3 8B", 128000, 0.00005m, 0.00015m, 95, 75, 70, 75, 25)
        };
    }

    private static List<ProviderModel> GetMistralPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("mistral-large-latest", "Mistral Large", 128000, 0.002m, 0.006m, 85, 88, 85, 88, 8),
            CreateModel("mistral-large-3", "Mistral Large 3", 128000, 0.002m, 0.006m, 85, 88, 85, 88, 8),
            CreateModel("mistral-medium-3.1", "Mistral Medium 3.1", 128000, 0.001m, 0.003m, 88, 82, 80, 85, 15),
            CreateModel("pixtral-large", "Pixtral Large", 128000, 0.002m, 0.006m, 80, 85, 82, 88, 10),
            CreateModel("pixtral", "Pixtral", 128000, 0.001m, 0.003m, 85, 80, 78, 85, 18),
            CreateModel("mixtral-8x22b", "Mixtral 8x22B", 128000, 0.001m, 0.003m, 85, 85, 82, 85, 12),
            CreateModel("mistral-small-3.2", "Mistral Small 3.2", 128000, 0.0005m, 0.0015m, 90, 78, 75, 80, 22),
            CreateModel("codestral", "Codestral", 128000, 0.0005m, 0.0015m, 90, 92, 75, 80, 10),
            CreateModel("codestral-25.01", "Codestral 25.01", 128000, 0.0005m, 0.0015m, 90, 93, 75, 80, 10),
            CreateModel("devstral-2", "Devstral 2", 128000, 0.0005m, 0.0015m, 90, 94, 78, 82, 10)
        };
    }

    private static List<ProviderModel> GetCoherePreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("command-a", "Command A", 128000, 0.002m, 0.006m, 85, 82, 85, 88, 10),
            CreateModel("command-a-reasoning", "Command A Reasoning", 128000, 0.003m, 0.009m, 80, 85, 90, 90, 6),
            CreateModel("command-r-plus", "Command R+", 128000, 0.002m, 0.006m, 85, 82, 82, 88, 10),
            CreateModel("command-r", "Command R", 128000, 0.001m, 0.003m, 88, 78, 78, 85, 18)
        };
    }

    private static List<ProviderModel> GetXaiPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("grok-4-1-fast-reasoning", "Grok 4.1 Fast Reasoning", 2000000, 0.0002m, 0.0005m, 90, 88, 92, 88, 8),
            CreateModel("grok-4-1-fast-non-reasoning", "Grok 4.1 Fast", 2000000, 0.0002m, 0.0005m, 90, 88, 85, 88, 8),
            CreateModel("grok-4-fast-reasoning", "Grok 4 Fast Reasoning", 2000000, 0.0002m, 0.0005m, 88, 85, 90, 85, 10),
            CreateModel("grok-4-fast-non-reasoning", "Grok 4 Fast", 2000000, 0.0002m, 0.0005m, 88, 85, 82, 85, 10),
            CreateModel("grok-code-fast-1", "Grok Code Fast 1", 2000000, 0.0002m, 0.0005m, 90, 92, 80, 85, 8),
            CreateModel("grok-4-0709", "Grok 4 (0709)", 2000000, 0.0002m, 0.0005m, 85, 85, 88, 85, 12),
            CreateModel("grok-4", "Grok 4", 2000000, 0.0002m, 0.0005m, 85, 85, 88, 85, 12),
            CreateModel("grok-3", "Grok 3", 2000000, 0.0002m, 0.0005m, 82, 82, 85, 82, 15),
            CreateModel("grok-3-mini", "Grok 3 Mini", 2000000, 0.0001m, 0.0003m, 90, 78, 80, 78, 22),
            CreateModel("grok-2", "Grok 2", 2000000, 0.0001m, 0.0003m, 80, 80, 80, 80, 20),
            CreateModel("grok-1.5", "Grok 1.5", 2000000, 0.00005m, 0.00015m, 85, 75, 75, 75, 28),
            CreateModel("grok-imagine-image", "Grok Imagine Image", 2000000, 0.0005m, 0.0015m, 75, 70, 70, 85, 15),
            CreateModel("grok-imagine-image-pro", "Grok Imagine Image Pro", 2000000, 0.001m, 0.003m, 70, 75, 75, 90, 10),
            CreateModel("grok-imagine-video", "Grok Imagine Video", 2000000, 0.002m, 0.006m, 65, 70, 70, 88, 8)
        };
    }

    private static List<ProviderModel> GetDeepSeekPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("deepseek-chat", "DeepSeek Chat", 128000, 0.00014m, 0.00028m, 85, 94, 95, 88, 8),
            CreateModel("deepseek-reasoner", "DeepSeek Reasoner", 128000, 0.00014m, 0.00028m, 80, 90, 97, 92, 5),
            CreateModel("deepseek-r1", "DeepSeek R1", 128000, 0.00014m, 0.00028m, 80, 92, 96, 90, 5),
            CreateModel("deepseek-v3", "DeepSeek V3", 128000, 0.00014m, 0.00028m, 85, 94, 95, 88, 8),
            CreateModel("deepseek-v3.2", "DeepSeek V3.2", 128000, 0.00014m, 0.00028m, 85, 95, 95, 88, 6),
            CreateModel("deepseek-r1-250528", "DeepSeek R1 (250528)", 128000, 0.00014m, 0.00028m, 80, 92, 96, 90, 5)
        };
    }

    private static List<ProviderModel> GetKimiPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("kimi-k2.5", "Kimi K2.5", 262144, 0.0006m, 0.0024m, 85, 92, 93, 91, 8),
            CreateModel("kimi-k2", "Kimi K2", 262144, 0.0006m, 0.0024m, 82, 90, 90, 88, 10),
            CreateModel("moonshot-v1-128k", "Moonshot V1 128K", 128000, 0.0006m, 0.0024m, 85, 85, 85, 88, 12),
            CreateModel("moonshot-v1-32k", "Moonshot V1 32K", 32000, 0.0004m, 0.0016m, 88, 82, 82, 85, 18),
            CreateModel("moonshot-v1-8k", "Moonshot V1 8K", 8000, 0.0002m, 0.0008m, 92, 80, 80, 82, 25)
        };
    }

    private static List<ProviderModel> GetKimiCodingPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("kimi-for-coding/k2p5", "Kimi for Coding K2P5", 262144, 0m, 0m, 75, 98, 88, 82, 5),
            CreateModel("k2p5", "K2P5", 262144, 0m, 0m, 75, 98, 88, 82, 5)
        };
    }

    private static List<ProviderModel> GetZhipuPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("glm-4-plus", "GLM-4 Plus", 128000, 0.005m, 0.015m, 80, 88, 88, 88, 8),
            CreateModel("glm-4-flash", "GLM-4 Flash", 128000, 0.001m, 0.003m, 90, 80, 78, 82, 18),
            CreateModel("glm-4v-plus", "GLM-4V Plus", 128000, 0.005m, 0.015m, 75, 85, 85, 90, 10),
            CreateModel("glm-4-air-250414", "GLM-4 Air", 128000, 0.002m, 0.006m, 85, 82, 82, 85, 15),
            CreateModel("glm-4-airx", "GLM-4 AirX", 128000, 0.002m, 0.006m, 85, 82, 82, 85, 15),
            CreateModel("glm-4-flashx-250414", "GLM-4 FlashX", 128000, 0.001m, 0.003m, 90, 80, 78, 82, 20),
            CreateModel("glm-4-flash-250414", "GLM-4 Flash", 128000, 0.001m, 0.003m, 90, 80, 78, 82, 20),
            CreateModel("glm-4.6", "GLM-4.6", 128000, 0.005m, 0.015m, 80, 88, 88, 88, 8),
            CreateModel("glm-4", "GLM-4", 128000, 0.005m, 0.015m, 80, 85, 85, 85, 10),
            CreateModel("glm-4v", "GLM-4V", 128000, 0.005m, 0.015m, 75, 82, 82, 88, 12),
            CreateModel("chatglm3", "ChatGLM3", 128000, 0.002m, 0.006m, 85, 78, 78, 80, 20)
        };
    }

    private static List<ProviderModel> GetAliPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("deepseek-v3", "DeepSeek V3", 128000, 0.00014m, 0.00028m, 85, 94, 95, 88, 8),
            CreateModel("deepseek-r1", "DeepSeek R1", 128000, 0.00014m, 0.00028m, 80, 92, 96, 90, 5),
            CreateModel("qwen-max", "Qwen Max", 262144, 0.020m, 0.060m, 60, 92, 95, 92, 5),
            CreateModel("qwen-plus", "Qwen Plus", 262144, 0.005m, 0.015m, 75, 88, 88, 88, 10),
            CreateModel("qwen-turbo", "Qwen Turbo", 262144, 0.002m, 0.006m, 85, 82, 80, 82, 18),
            CreateModel("qwen-coder-plus", "Qwen Coder Plus", 262144, 0.005m, 0.015m, 75, 96, 85, 85, 6),
            CreateModel("qwen3.5-plus", "Qwen3.5-Plus", 1000000, 0.002m, 0.006m, 80, 85, 85, 85, 10),
            CreateModel("qwen3-max-2026-01-23", "Qwen3 Max", 262144, 0.020m, 0.060m, 60, 90, 95, 90, 5),
            CreateModel("qwen3-coder-next", "Qwen3 Coder Next", 262144, 0.005m, 0.015m, 80, 95, 75, 75, 4),
            CreateModel("qwen3-coder-plus", "Qwen3 Coder Plus", 1000000, 0.005m, 0.015m, 75, 98, 70, 75, 3),
            CreateModel("glm-5", "GLM-5", 202752, 0.005m, 0.015m, 70, 75, 92, 85, 15),
            CreateModel("glm-4.7", "GLM-4.7", 202752, 0.003m, 0.009m, 75, 70, 85, 80, 18),
            CreateModel("MiniMax-M2.5", "MiniMax-M2.5", 196608, 0.001m, 0.003m, 85, 70, 65, 80, 20),
            CreateModel("kimi-k2.5", "Kimi K2.5", 262144, 0.002m, 0.006m, 80, 65, 75, 90, 25)
        };
    }

    private static List<ProviderModel> GetBailianPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("qwen3.5-plus", "Qwen3.5-Plus", 1000000, 0m, 0m, 80, 85, 85, 85, 10),
            CreateModel("qwen3-max-2026-01-23", "Qwen3 Max", 262144, 0m, 0m, 60, 90, 95, 90, 5),
            CreateModel("qwen3-coder-next", "Qwen3 Coder Next", 262144, 0m, 0m, 80, 95, 75, 75, 4),
            CreateModel("qwen3-coder-plus", "Qwen3 Coder Plus", 1000000, 0m, 0m, 75, 98, 70, 75, 3),
            CreateModel("MiniMax-M2.5", "MiniMax-M2.5", 196608, 0m, 0m, 85, 70, 65, 80, 20),
            CreateModel("glm-5", "GLM-5", 202752, 0m, 0m, 70, 75, 92, 85, 15),
            CreateModel("glm-4.7", "GLM-4.7", 202752, 0m, 0m, 75, 70, 85, 80, 18),
            CreateModel("kimi-k2.5", "Kimi K2.5", 262144, 0m, 0m, 80, 65, 75, 90, 25)
        };
    }

    private static List<ProviderModel> GetBaiduPreset()
    {
        // 百度千帆 v1 是稳定版本，v2 是新版（部分功能可能不兼容）
        return new List<ProviderModel>
        {
            CreateModel("ernie-5.0-thinking-preview", "ERNIE 5.0 Thinking Preview", 128000, 0.005m, 0.015m, 75, 88, 92, 90, 6),
            CreateModel("ernie-5.0-thinking-latest", "ERNIE 5.0 Thinking", 128000, 0.005m, 0.015m, 75, 88, 92, 90, 6),
            CreateModel("ernie-4.5-turbo-128k", "ERNIE 4.5 Turbo 128K", 128000, 0.003m, 0.009m, 80, 85, 85, 85, 10),
            CreateModel("ernie-4.5-turbo-32k", "ERNIE 4.5 Turbo 32K", 32000, 0.002m, 0.006m, 85, 82, 82, 82, 15),
            CreateModel("ernie-4.5-turbo-vl", "ERNIE 4.5 Turbo VL", 128000, 0.003m, 0.009m, 75, 82, 82, 88, 12),
            CreateModel("ernie-5.0", "ERNIE 5.0", 128000, 0.005m, 0.015m, 75, 88, 90, 88, 8),
            CreateModel("ernie-4.0", "ERNIE 4.0", 128000, 0.005m, 0.015m, 75, 85, 88, 85, 10),
            CreateModel("ernie-3.5", "ERNIE 3.5", 128000, 0.002m, 0.006m, 82, 80, 80, 80, 18),
            CreateModel("ernie-speed", "ERNIE Speed", 128000, 0.001m, 0.003m, 90, 75, 72, 75, 25)
        };
    }

    private static List<ProviderModel> GetVolcesPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("doubao-seed-2.0-mini-260215", "Doubao Seed 2.0 Mini", 128000, 0.0001m, 0.0003m, 92, 78, 75, 78, 20),
            CreateModel("doubao-seed-2.0-pro-260215", "Doubao Seed 2.0 Pro", 128000, 0.0005m, 0.0015m, 85, 85, 85, 85, 10),
            CreateModel("doubao-seed-2.0-lite-260215", "Doubao Seed 2.0 Lite", 128000, 0.0002m, 0.0006m, 88, 80, 78, 80, 18),
            CreateModel("doubao-seed-2.0-code-preview-260215", "Doubao Seed 2.0 Code", 128000, 0.0003m, 0.0009m, 85, 90, 82, 85, 10),
            CreateModel("doubao-pro-256k", "Doubao Pro 256K", 256000, 0.0005m, 0.0015m, 82, 85, 85, 85, 12),
            CreateModel("doubao-pro", "Doubao Pro", 128000, 0.0005m, 0.0015m, 82, 85, 85, 85, 12),
            CreateModel("doubao-lite", "Doubao Lite", 128000, 0.0002m, 0.0006m, 88, 80, 78, 80, 18),
            CreateModel("doubao-mini", "Doubao Mini", 128000, 0.0001m, 0.0003m, 92, 75, 72, 75, 25),
            CreateModel("doubao-seed-1.8-251228", "Doubao Seed 1.8", 128000, 0.0002m, 0.0006m, 88, 80, 78, 80, 18),
            CreateModel("deepseek-v3-2-251201", "DeepSeek V3.2", 128000, 0.00014m, 0.00028m, 85, 95, 95, 88, 6),
            CreateModel("deepseek-r1-250528", "DeepSeek R1", 128000, 0.00014m, 0.00028m, 80, 92, 96, 90, 5),
            CreateModel("glm-4-7-251222", "GLM-4.7", 202752, 0.003m, 0.009m, 75, 70, 85, 80, 18)
        };
    }

    private static List<ProviderModel> GetTencentPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("hunyuan-pro", "Hunyuan Pro", 128000, 0.005m, 0.015m, 80, 85, 85, 85, 10),
            CreateModel("hunyuan-standard", "Hunyuan Standard", 128000, 0.002m, 0.006m, 85, 80, 78, 80, 18)
        };
    }

    private static List<ProviderModel> GetMiniMaxPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("abab6.5s-chat", "ABAB 6.5S", 128000, 0.001m, 0.003m, 88, 80, 78, 80, 15),
            CreateModel("abab6.5-chat", "ABAB 6.5", 128000, 0.001m, 0.003m, 85, 78, 75, 78, 18),
            CreateModel("abab6", "ABAB 6", 128000, 0.0005m, 0.0015m, 88, 75, 72, 75, 22),
            CreateModel("hailuo-ai", "海螺 AI", 128000, 0.001m, 0.003m, 85, 78, 75, 80, 18)
        };
    }

    private static List<ProviderModel> GetMiniMaxCodingPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("MiniMax-M2.5-highspeed", "MiniMax-M2.5 HighSpeed", 196608, 0.001m, 0.003m, 90, 88, 80, 85, 8),
            CreateModel("MiniMax-M2.5", "MiniMax-M2.5", 196608, 0.001m, 0.003m, 85, 85, 78, 82, 12),
            CreateModel("MiniMax-M2.1", "MiniMax-M2.1", 196608, 0.0008m, 0.0024m, 85, 82, 75, 80, 15),
            CreateModel("MiniMax-M2", "MiniMax-M2", 196608, 0.0008m, 0.0024m, 85, 80, 72, 78, 18)
        };
    }

    private static List<ProviderModel> GetLingyiPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("yi-large", "Yi Large", 128000, 0.003m, 0.009m, 82, 85, 85, 85, 10),
            CreateModel("yi-medium", "Yi Medium", 128000, 0.001m, 0.003m, 88, 80, 78, 80, 18),
            CreateModel("yi-vision", "Yi Vision", 128000, 0.003m, 0.009m, 75, 80, 78, 88, 12)
        };
    }

    private static List<ProviderModel> GetBaichuanPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("baichuan4-flash", "Baichuan4 Flash", 128000, 0.001m, 0.003m, 90, 80, 78, 80, 15),
            CreateModel("baichuan3-turbo", "Baichuan3 Turbo", 128000, 0.0005m, 0.0015m, 92, 78, 75, 78, 20),
            CreateModel("baichuan4", "Baichuan4", 128000, 0.003m, 0.009m, 82, 85, 82, 85, 10)
        };
    }

    private static List<ProviderModel> GetSenseTimePreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("sensechat-5.5", "SenseChat 5.5", 128000, 0.003m, 0.009m, 82, 82, 82, 85, 12),
            CreateModel("sensechat-5", "SenseChat 5", 128000, 0.002m, 0.006m, 85, 80, 78, 82, 15),
            CreateModel("sensenova", "SenseNova", 128000, 0.003m, 0.009m, 80, 80, 80, 82, 15)
        };
    }

    private static List<ProviderModel> GetIFlyTekPreset()
    {
        return new List<ProviderModel>
        {
            CreateModel("generalv4", "Spark V4", 128000, 0.003m, 0.009m, 82, 82, 85, 85, 12),
            CreateModel("generalv3.5", "Spark V3.5", 128000, 0.002m, 0.006m, 85, 80, 80, 82, 15)
        };
    }

    private static ProviderModel CreateModel(string name, string displayName, int context, decimal costIn, decimal costOut, int speed, int coding, int reasoning, int analysis, int priority)
    {
        return new ProviderModel
        {
            Id = Guid.NewGuid().ToString(),
            ProviderId = "",
            ModelName = name,
            IsEnabled = true,
            ContextWindow = context,
            CostPer1MInput = costIn,
            CostPer1MOutput = costOut,
            SpeedScore = speed,
            CodingScore = coding,
            ReasoningScore = reasoning,
            AnalysisScore = analysis,
            QualityScore = (coding + reasoning + analysis) / 3,
            CapabilitiesRaw = ModelCapabilityHelper.BuildDefaultCapabilitiesRaw(name, context),
            Weight = 1,
            RpmLimit = 0,
            Priority = priority,
            CreatedAt = DateTime.UtcNow
        };
    }

    private void BtnSave_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var m in _models)
            {
                if (string.IsNullOrWhiteSpace(m.ModelName))
                {
                    System.Windows.MessageBox.Show("模型名称不能为空。", "验证失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                _deps.SaveModel(m);
            }

            // 删除已移除的模型
            foreach (var removedId in ProviderModelsEditWindowLogic.GetRemovedModelIds(_originalModels, _models))
            {
                _deps.DeleteModel(removedId);
            }

            System.Windows.MessageBox.Show("已保存。", "完成", MessageBoxButton.OK, MessageBoxImage.Information);
            var persistedModels = _deps.GetModelsByProviderId(_provider.Id);
            if (ProviderCatalogSummaryHelper.TryApplyToProvider(_provider, persistedModels, preserveExplicitCapabilities: true))
            {
                _deps.SaveProvider(_provider);
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"保存失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
