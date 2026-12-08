namespace ApiCargo.Models;

/// <summary>
/// 应用设置
/// </summary>
public class AppSettings
{
    public int Port { get; set; } = 8080;
    public bool RunAtStartup { get; set; }
    public bool AutoFailover { get; set; } = true;
    public bool TimeoutRetry { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 10;
    /// <summary>是否启用请求超时：勾选=按 TimeoutSeconds 超时；不勾选=不设超时（长请求不中断）</summary>
    public bool TimeoutEnabled { get; set; } = true;
    public bool LoadBalance { get; set; }
    /// <summary>用户是否已接受 EULA</summary>
    public bool EulaAccepted { get; set; }
    /// <summary>界面语言：zh-CN / en-US</summary>
    public string Language { get; set; } = "zh-CN";

    // 自动备份（银行级加密）
    /// <summary>备份存放资料夹（空则使用预设）</summary>
    public string BackupFolder { get; set; } = "";
    /// <summary>是否启用自动备份</summary>
    public bool AutoBackupEnabled { get; set; }
    /// <summary>自动备份间隔（分钟），15/30/60</summary>
    public int AutoBackupIntervalMinutes { get; set; } = 30;

    // 路由可靠性（冷却与限流）
    /// <summary>冷却时间（秒），429/401/404/408 或失败后该 Provider 暂不选用</summary>
    public int CooldownTimeSeconds { get; set; } = 5;
    /// <summary>1 分钟内失败超过此次数即触发冷却</summary>
    public int AllowedFailsPerMinute { get; set; } = 1;

    // 响应缓存
    /// <summary>是否启用请求响应缓存（相同请求体直接返回缓存）</summary>
    public bool CacheEnabled { get; set; }
    /// <summary>缓存 TTL（分钟）</summary>
    public int CacheTtlMinutes { get; set; } = 10;

    // 告警
    /// <summary>告警 Webhook URL（POST JSON），空则不发</summary>
    public string AlertWebhookUrl { get; set; } = "";
    /// <summary>收到 429 时是否发告警</summary>
    public bool AlertOnRateLimit { get; set; } = true;
    /// <summary>Provider 进入冷却时是否发告警</summary>
    public bool AlertOnCooldown { get; set; } = true;

    // 锁定功能（设置密码后可锁定，锁定后仅可检视不可编辑）
    /// <summary>是否启用锁定功能</summary>
    public bool LockFeatureEnabled { get; set; }
    /// <summary>锁定密码盐（Base64），空表示未设置密码</summary>
    public string LockPasswordSalt { get; set; } = "";
    /// <summary>锁定密码杂凑（Base64）</summary>
    public string LockPasswordHash { get; set; } = "";

    // 更新（在线更新检查/下载用，先留空）
    /// <summary>在线更新检查或安装包下载地址（空则不填）</summary>
    public string UpdateCheckUrl { get; set; } = "";

    /// <summary>是否略过 SSL 证书验证（仅用于自签名/内网/企业代理等，有中间人风险，默认关闭）</summary>
    public bool SkipSslCertificateValidation { get; set; }

    /// <summary>是否启用转发目标白名单：勾选=仅允许预设域名，不勾选=不限制目标（有 SSRF 风险）</summary>
    public bool WhitelistEnabled { get; set; } = true;

    /// <summary>是否启用路由日志（默认关闭，保护隐私，符合 GDPR 等要求）</summary>
    public bool EnableRoutingLogs { get; set; }

    /// <summary>模型故障时自动切换的备选链，逗号分隔，如 kimi-for-coding/k2p5,grok-3-mini；请求的模型在链中时，失败则依次尝试后续模型</summary>
    public string ModelFallbackChain { get; set; } = "";

    /// <summary>勾选=按优先级+路由策略；不勾选=纯策略（忽略优先级顺序）</summary>
    public bool UsePriorityWithRouting { get; set; } = true;

    /// <summary>稳定路由：关闭 5% 随机探索，适合 OpenClaw 等需要路线稳定的场景</summary>
    public bool StableRouting { get; set; }

    /// <summary>简单路由：仅按 Provider 优先级顺序，不使用智能路由与随机，路线不切换</summary>
    public bool SimpleRouting { get; set; }

    /// <summary>路由时由 ApiCargo 决定模型：忽略客户端（如 OpenClaw）指定的 model，按任务类型与策略选服务商并用该服务商的模型，可避免始终走同一家</summary>
    public bool RoutingOverridesClientModel { get; set; }

    /// <summary>点击关闭按钮时不再弹出选择，直接执行下方动作</summary>
    public bool CloseWindowDontAskAgain { get; set; }
    /// <summary>不再提醒时的默认动作：Exit=退出程序，MinimizeToTray=最小化到托盘</summary>
    public string CloseWindowAction { get; set; } = "MinimizeToTray";

    /// <summary>管理 API 监听端口（供 MCP Server 等调用），默认 8082，修改后需重启生效</summary>
    public int ManagementApiPort { get; set; } = 8082;
    /// <summary>是否启用管理 API</summary>
    public bool ManagementApiEnabled { get; set; } = true;
    /// <summary>默认路由策略（如 Balanced, CostFirst, QualityFirst），供管理 API 全局设置</summary>
    public string DefaultRoutingStrategy { get; set; } = "Balanced";
    /// <summary>智能路由中任务匹配维度的全局倍率；1=默认，0=忽略，2=双倍影响</summary>
    public double RoutingWeightTaskFit { get; set; } = 1.0;
    /// <summary>智能路由中质量维度的全局倍率</summary>
    public double RoutingWeightQuality { get; set; } = 1.0;
    /// <summary>智能路由中稳定性维度的全局倍率</summary>
    public double RoutingWeightReliability { get; set; } = 1.0;
    /// <summary>智能路由中交付速度维度的全局倍率</summary>
    public double RoutingWeightDelivery { get; set; } = 1.0;
    /// <summary>智能路由中成本维度的全局倍率</summary>
    public double RoutingWeightCost { get; set; } = 1.0;
    /// <summary>智能路由中上下文余量维度的全局倍率</summary>
    public double RoutingWeightContext { get; set; } = 1.0;
    /// <summary>智能路由中负载维度的全局倍率</summary>
    public double RoutingWeightLoad { get; set; } = 1.0;
    /// <summary>智能路由中 RPM 余量维度的全局倍率</summary>
    public double RoutingWeightRpm { get; set; } = 1.0;
    /// <summary>路由权重预设的显示名称，用于导入导出</summary>
    public string RoutingPresetName { get; set; } = "";
    /// <summary>路由权重预设的说明备注，用于导入导出</summary>
    public string RoutingPresetDescription { get; set; } = "";
    /// <summary>管理 API 认证 Token（ac_ 前缀 + 30 位随机），空则首次启动时自动生成</summary>
    public string ManagementApiToken { get; set; } = "";
    /// <summary>是否启用管理 API Token 认证，默认 true</summary>
    public bool ManagementApiAuthEnabled { get; set; } = true;
    /// <summary>是否启用子 Key 级 token 限流，默认关闭，开启后按每分钟窗口限制请求与 token 吞吐。</summary>
    public bool TokenRateLimitEnabled { get; set; }
    /// <summary>每个子 Key 每分钟最大请求数，0 表示不限制。</summary>
    public int TokenRateLimitRequestsPerMinute { get; set; } = 60;
    /// <summary>每个子 Key 每分钟最大输入 token 预占量，0 表示不限制。</summary>
    public int TokenRateLimitInputTokensPerMinute { get; set; } = 120000;
    /// <summary>每个子 Key 每分钟最大实际总 token 量，0 表示不限制。</summary>
    public int TokenRateLimitTotalTokensPerMinute { get; set; } = 180000;

    // 代理记忆库（按子 Key 隔离存储与检索；多子 Key 时需用户确认安全风险后方可实际生效）
    /// <summary>是否启用经代理的对话精简压缩记忆（按子 Key、客户端分区、按日分片）。</summary>
    public bool MemoryBankEnabled { get; set; }
    /// <summary>多子 Key 场景下用户已确认记忆库安全风险（仅此时在多 Key 下才会写入/注入）。</summary>
    public bool MemoryBankMultiUserRiskAccepted { get; set; }
    /// <summary>记忆保留天数（按 DateUtc 分片清理）。</summary>
    public int MemoryBankRetainDays { get; set; } = 14;
    /// <summary>每个子 Key + 分区 + 自然日最大写入条数。</summary>
    public int MemoryBankMaxEntriesPerDay { get; set; } = 200;
    /// <summary>单条记忆中用户/助手各侧最大字符数（写入前截断）。</summary>
    public int MemoryBankMaxSnippetChars { get; set; } = 4000;
    /// <summary>注入系统消息时最多拼接的字符数上限。</summary>
    public int MemoryBankMaxInjectionChars { get; set; } = 4000;
    /// <summary>注入时最多引用最近多少条记忆条目。</summary>
    public int MemoryBankInjectionMaxEntries { get; set; } = 6;
    /// <summary>仅当请求中 messages 条数不超过该值时才注入记忆；0 表示不限制（每轮都注入，长对话易撑满上下文）。</summary>
    public int MemoryBankInjectIfMessagesAtMost { get; set; } = 10;
    /// <summary>注入记忆时的上游模型白名单：逗号分隔、名称包含匹配；留空表示不限制，全部模型均可注入。</summary>
    public string MemoryBankRetrievalModelsRaw { get; set; } = "";

    /// <summary>检索模式：Recent（仅时间倒序）/ Keyword / Vector / Hybrid（混合关键词、向量与时间）。</summary>
    public string MemoryBankRetrievalMode { get; set; } = "Recent";

    /// <summary>参与排序的候选池大小（从最新向前取）。</summary>
    public int MemoryBankRetrievalPoolSize { get; set; } = 120;

    /// <summary>写入后异步计算并存储向量（需配置嵌入服务商与模型）。</summary>
    public bool MemoryBankVectorEnabled { get; set; }

    /// <summary>嵌入所用 ProviderModels 行 Id（设置页下拉；与下方 legacy 字段同步）。</summary>
    public string MemoryBankEmbeddingProviderModelId { get; set; } = "";

    /// <summary>用于 embeddings 的服务商 Id（Providers 表，兼容旧配置）。</summary>
    public string MemoryBankEmbeddingProviderId { get; set; } = "";

    /// <summary>嵌入模型名（OpenAI 兼容 /v1/embeddings，兼容旧配置）。</summary>
    public string MemoryBankEmbeddingModel { get; set; } = "";

    /// <summary>可选：用绑定模型在候选片段中再筛一轮（额外一次 chat，消耗 token）。</summary>
    public bool MemoryBankDispatcherEnabled { get; set; }

    /// <summary>调度员所用 ProviderModels 行 Id（不参与代理智能路由）。</summary>
    public string MemoryBankDispatcherProviderModelId { get; set; } = "";

    /// <summary>记忆库调度员所用服务商 Id（兼容旧配置）。</summary>
    public string MemoryBankDispatcherProviderId { get; set; } = "";

    /// <summary>调度员模型名（兼容旧配置）。</summary>
    public string MemoryBankDispatcherModel { get; set; } = "";

    /// <summary>调度员 chat 最大输出 token。</summary>
    public int MemoryBankDispatcherMaxTokens { get; set; } = 800;

    /// <summary>是否在启动后后台自动刷新服务商模型目录。</summary>
    public bool AutoRefreshProviderModels { get; set; } = true;
    /// <summary>启动后首次刷新延迟（秒）。</summary>
    public int ProviderModelRefreshStartupDelaySeconds { get; set; } = 8;
    /// <summary>后台刷新间隔（小时）。</summary>
    public int ProviderModelRefreshIntervalHours { get; set; } = 24;
}
