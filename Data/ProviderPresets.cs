using ApiCargo.Models;

namespace ApiCargo.Data;

/// <summary>
/// AI 服务商预设：API 地址 + 模型列表（按 2025–2026 最新型号更新，base URL 不同则独立预设）
/// </summary>
public static class ProviderPresets
{
    public static IReadOnlyList<ProviderPreset> All { get; } = GetAll();

    private static List<ProviderPreset> GetAll()
    {
        var list = new List<ProviderPreset>();

        // ========== 国际（按 base URL 独立预设）==========
        list.Add(new ProviderPreset
        {
            Name = "OpenAI",
            ApiBase = "https://api.openai.com/v1",
            ModelsRaw = "gpt-5, gpt-5-mini, gpt-5-nano, gpt-4.1, gpt-4.1-mini, o3, o4-mini"
        });
        list.Add(new ProviderPreset
        {
            Name = "Anthropic",
            ApiBase = "https://api.anthropic.com/v1",
            ModelsRaw = "claude-opus-4-1, claude-sonnet-4-1, claude-3-7-sonnet, claude-3-5-haiku"
        });
        list.Add(new ProviderPreset
        {
            Name = "Google (Gemini)",
            ApiBase = "https://generativelanguage.googleapis.com/v1beta/openai",
            ModelsRaw = "gemini-2.5-pro, gemini-2.5-flash, gemini-2.5-flash-lite, gemini-2.0-flash"
        });
        list.Add(new ProviderPreset
        {
            Name = "Groq (Llama)",
            ApiBase = "https://api.groq.com/openai/v1",
            ModelsRaw = "llama-3.3-70b-versatile, llama-3.1-8b-instant, mixtral-8x7b-32768, gemma2-9b-it"
        });
        list.Add(new ProviderPreset
        {
            Name = "Mistral",
            ApiBase = "https://api.mistral.ai/v1",
            ModelsRaw = "mistral-large-latest, mistral-medium-latest, mistral-small-latest, pixtral-large-latest, codestral-latest"
        });
        list.Add(new ProviderPreset
        {
            Name = "Cohere",
            ApiBase = "https://api.cohere.ai/v1",
            ModelsRaw = "command-a, command-r-plus, command-r"
        });
        list.Add(new ProviderPreset
        {
            Name = "xAI (Grok)",
            ApiBase = "https://api.x.ai/v1",
            ModelsRaw = "grok-4, grok-4-mini, grok-3, grok-3-mini"
        });
        // ========== 国内与专用端点（base URL 不同即独立预设）==========
        list.Add(new ProviderPreset
        {
            Name = "DeepSeek",
            ApiBase = "https://api.deepseek.com/v1",
            ModelsRaw = "deepseek-chat, deepseek-reasoner, deepseek-v3, deepseek-r1"
        });
        list.Add(new ProviderPreset
        {
            Name = "月之暗面 (Kimi)",
            ApiBase = "https://api.moonshot.cn/v1",
            ModelsRaw = "kimi-k2.5, kimi-k2, moonshot-v1-128k, moonshot-v1-32k, moonshot-v1-8k"
        });
        list.Add(new ProviderPreset
        {
            Name = "Kimi Coding (k2p5)",
            ApiBase = "https://api.kimi.com/coding/v1",
            ModelsRaw = "kimi-for-coding/k2p5, k2p5"
        });
        list.Add(new ProviderPreset
        {
            Name = "智谱 AI",
            ApiBase = "https://open.bigmodel.cn/api/paas/v4",
            ModelsRaw = "glm-4-plus, glm-4-flash, glm-4v-plus, glm-4-air, glm-4-airx, glm-4-long, glm-4-flashx"
        });
        list.Add(new ProviderPreset
        {
            Name = "阿里 (通义 compatible)",
            ApiBase = "https://dashscope.aliyuncs.com/compatible-mode/v1",
            ModelsRaw = "qwen-max, qwen-plus, qwen-turbo, qwen3-max, qwen3-plus, qwen3-coder-plus"
        });
        list.Add(new ProviderPreset
        {
            Name = "阿里 (bailian coding)",
            ApiBase = "https://coding.dashscope.aliyuncs.com/v1",
            ModelsRaw = "qwen3.5-plus, qwen3-max-2026-01-23, qwen3-coder-next, qwen3-coder-plus, MiniMax-M2.5, glm-5, glm-4.7, kimi-k2.5"
        });
        list.Add(new ProviderPreset
        {
            Name = "百度 (文心)",
            ApiBase = "https://aistudio.baidu.com/llm/lmapi/v3",
            ModelsRaw = "ernie-5.0, ernie-4.5-turbo, ernie-4.0, ernie-3.5, ernie-speed"
        });
        list.Add(new ProviderPreset
        {
            Name = "字节 (豆包 Volces)",
            ApiBase = "https://ark.cn-beijing.volces.com/api/v3",
            ModelsRaw = "doubao-seed-2-0-mini-260215, doubao-seed-2-0-pro-260215, doubao-seed-2-0-lite-260215, doubao-seed-2-0-code-preview-260215, doubao-1-5-pro-32k-250115, deepseek-v3-2-251201, glm-4-7-251222"
        });
        list.Add(new ProviderPreset
        {
            Name = "腾讯 (混元)",
            ApiBase = "https://hunyuan.tencentcloudapi.com/v1",
            ModelsRaw = "hunyuan-pro, hunyuan-standard, hunyuan-turbo, hunyuan-lite, hunyuan-vision"
        });
        list.Add(new ProviderPreset
        {
            Name = "MiniMax",
            ApiBase = "https://api.minimaxi.com/v1",
            ModelsRaw = "abab6.5s-chat, abab6.5-chat, abab6, minimax-m2.5-chat"
        });
        list.Add(new ProviderPreset
        {
            Name = "MiniMax Coding Plan",
            ApiBase = "https://api.minimaxi.com/v1",
            ModelsRaw = "MiniMax-M2.5-highspeed, MiniMax-M2.5, MiniMax-M2.1, MiniMax-M2"
        });
        list.Add(new ProviderPreset
        {
            Name = "零一万物",
            ApiBase = "https://api.lingyiwanwu.com/v1",
            ModelsRaw = "yi-large, yi-medium, yi-vision"
        });
        list.Add(new ProviderPreset
        {
            Name = "百川智能",
            ApiBase = "https://api.baichuan-ai.com/v1",
            ModelsRaw = "baichuan4, baichuan4-flash, baichuan3-turbo"
        });
        list.Add(new ProviderPreset
        {
            Name = "商汤",
            ApiBase = "https://api.sensenova.cn/v1",
            ModelsRaw = "SenseChat-5.5, SenseChat-5, SenseNova"
        });
        list.Add(new ProviderPreset
        {
            Name = "讯飞 (星火)",
            ApiBase = "https://spark-api-open.xf-yun.com/v1",
            ModelsRaw = "generalv4, generalv3.5, 星火 4.0, 星火 3.5"
        });

        return list;
    }

    /// <summary>
    /// 智能路由用预设：含能力标签与评分，便于一键填入（与 All 的 ApiBase 一致）
    /// </summary>
    public static List<ProviderPreset> GetSmartPresets() =>
    [
        new ProviderPreset
        {
            Name = "OpenAI GPT-5",
            ApiBase = "https://api.openai.com/v1",
            ModelsRaw = "gpt-5, gpt-5-mini, gpt-5-nano, gpt-4.1, gpt-4.1-mini, o3, o4-mini",
            CapabilitiesRaw = "coding, reasoning, vision, analysis, chat, agentic",
            ContextWindow = 1050000,
            CostPer1MInput = 2.5m,
            CostPer1MOutput = 15m,
            CodingScore = 98,
            ReasoningScore = 96,
            AnalysisScore = 95,
            SpeedScore = 88
        },
        new ProviderPreset
        {
            Name = "Claude 4.x",
            ApiBase = "https://api.anthropic.com/v1",
            ModelsRaw = "claude-opus-4-1, claude-sonnet-4-1, claude-3-7-sonnet, claude-3-5-haiku",
            CapabilitiesRaw = "coding, long-context, analysis, chat",
            ContextWindow = 200000,
            CostPer1MInput = 3.0m,
            CostPer1MOutput = 15m,
            CodingScore = 96,
            ReasoningScore = 93,
            AnalysisScore = 95,
            SpeedScore = 80
        },
        new ProviderPreset
        {
            Name = "DeepSeek",
            ApiBase = "https://api.deepseek.com/v1",
            ModelsRaw = "deepseek-chat, deepseek-reasoner, deepseek-v3, deepseek-r1",
            CapabilitiesRaw = "coding, reasoning, long-context, analysis, chat",
            ContextWindow = 128000,
            CostPer1MInput = 0.14m,
            CostPer1MOutput = 0.28m,
            CodingScore = 94,
            ReasoningScore = 95,
            AnalysisScore = 88,
            SpeedScore = 82
        },
        new ProviderPreset
        {
            Name = "Google Gemini 2.5",
            ApiBase = "https://generativelanguage.googleapis.com/v1beta/openai",
            ModelsRaw = "gemini-2.5-pro, gemini-2.5-flash, gemini-2.5-flash-lite, gemini-2.0-flash",
            CapabilitiesRaw = "coding, reasoning, vision, long-context, analysis, chat",
            ContextWindow = 1000000,
            CostPer1MInput = 0.1m,
            CostPer1MOutput = 0.4m,
            CodingScore = 90,
            ReasoningScore = 88,
            AnalysisScore = 92,
            SpeedScore = 90
        },
        new ProviderPreset
        {
            Name = "xAI Grok",
            ApiBase = "https://api.x.ai/v1",
            ModelsRaw = "grok-4, grok-4-mini, grok-3, grok-3-mini",
            CapabilitiesRaw = "coding, reasoning, vision, analysis, chat",
            ContextWindow = 2000000,
            CostPer1MInput = 0.20m,
            CostPer1MOutput = 0.50m,
            CodingScore = 90,
            ReasoningScore = 92,
            AnalysisScore = 88,
            SpeedScore = 85
        },
        new ProviderPreset
        {
            Name = "Kimi Coding (k2p5)",
            ApiBase = "https://api.kimi.com/coding/v1",
            ModelsRaw = "kimi-for-coding/k2p5, k2p5",
            CapabilitiesRaw = "coding, reasoning, analysis, chat",
            ContextWindow = 262144,
            CostPer1MInput = 0m,
            CostPer1MOutput = 0m,
            CodingScore = 98,
            ReasoningScore = 88,
            AnalysisScore = 82,
            SpeedScore = 75
        },
        new ProviderPreset
        {
            Name = "月之暗面 (Kimi)",
            ApiBase = "https://api.moonshot.cn/v1",
            ModelsRaw = "kimi-k2.5, kimi-k2, moonshot-v1-128k, moonshot-v1-32k, moonshot-v1-8k",
            CapabilitiesRaw = "coding, reasoning, analysis, chat, long-context",
            ContextWindow = 262144,
            CostPer1MInput = 0.6m,
            CostPer1MOutput = 2.4m,
            CodingScore = 92,
            ReasoningScore = 93,
            AnalysisScore = 91,
            SpeedScore = 85
        },
        new ProviderPreset
        {
            Name = "阿里 (bailian coding)",
            ApiBase = "https://coding.dashscope.aliyuncs.com/v1",
            ModelsRaw = "qwen3.5-plus, qwen3-max-2026-01-23, qwen3-coder-next, qwen3-coder-plus, MiniMax-M2.5, glm-5, glm-4.7, kimi-k2.5",
            CapabilitiesRaw = "coding, reasoning, vision, analysis, chat",
            ContextWindow = 1000000,
            CostPer1MInput = 0m,
            CostPer1MOutput = 0m,
            CodingScore = 95,
            ReasoningScore = 90,
            AnalysisScore = 88,
            SpeedScore = 85
        },
    ];
}
