using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using ApiCargo.Configuration;
using ApiCargo.DTOs;
using ApiCargo.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ApiCargo.Services;

/// <summary>
/// 管理 API 自托管 WebHost（独立端口，不影响主代理 8080）
/// </summary>
public class ManagementApiHost
{
    private WebApplication? _app;
    private CancellationTokenSource? _cts;
    private Task? _runTask;
    private readonly int _port;
    private readonly bool _enabled;
    private readonly ManagementApiHostDependencies _deps;

    public ManagementApiHost(ManagementApiOptions options, ManagementApiHostDependencies dependencies)
    {
        _port = Math.Clamp(options.Port, 1024, 65535);
        _enabled = options.Enabled;
        _deps = dependencies;
    }

    public bool IsRunning => _runTask != null && !_runTask.IsCompleted;

    /// <summary>
    /// 启动管理 API。若端口被占用则记录警告且不抛出，主代理不受影响。
    /// </summary>
    public async Task StartAsync()
    {
        if (!_enabled) return;
        try
        {
            if (IsPortInUse(_port))
            {
                DiagnosticLog.Write("ManagementApi", $"Port {_port} is already in use. Management API will not start.");
                return;
            }
        }
        catch (Exception ex)
        {
            DiagnosticLog.WriteException("ManagementApi", "Check port", ex);
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            Args = Array.Empty<string>()
        });
        builder.WebHost.ConfigureKestrel(opt => opt.ListenLocalhost(_port));
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new DiagnosticLogProvider());
        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.SetIsOriginAllowed(origin =>
                {
                    if (string.IsNullOrEmpty(origin)) return false;
                    try
                    {
                        var uri = new Uri(origin);
                        return uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                            || uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                })
                .WithHeaders("X-Admin-Token", "Content-Type")
                .WithExposedHeaders("X-Admin-Token")
                .AllowAnyMethod();
            });
        });
        builder.Services.AddSingleton<IManagementService>(_ => new ManagementService(
            _deps.ProviderRepo,
            _deps.ModelRepo,
            _deps.SubKeyRepo,
            _deps.SettingsService,
            _deps.UsageLogRepo,
            _deps.CompressionSettingsRepo,
            null,
            _deps.ConfigureSmartCache,
            _deps.ConfigureTokenRateLimit));
        var jsonOpt = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };
        builder.Services.AddSingleton(jsonOpt);

        _app = builder.Build();
        _app.UseCors();
        _app.Use(AdminTokenAuthMiddleware);
        _app.Use(async (ctx, next) =>
        {
            try { await next(ctx); }
            catch (Exception ex)
            {
                DiagnosticLog.WriteException("ManagementApi", "Unhandled", ex);
                ctx.Response.StatusCode = 500;
                await ctx.Response.WriteAsJsonAsync(ApiResult<object>.Fail("DATABASE_ERROR", ex.Message), JsonOpt);
            }
        });
        _app.Use(async (ctx, next) =>
        {
            if (IsRemovedAgentControlCenterPath(ctx.Request.Path))
            {
                ctx.Response.StatusCode = 410;
                await ctx.Response.WriteAsJsonAsync(
                    ApiResult<object>.Fail("FEATURE_REMOVED", "AgentHub and project orchestration APIs have been removed."),
                    JsonOpt);
                return;
            }

            await next(ctx);
        });

        var prefix = "/api/management";
        var svc = _app.Services.GetRequiredService<IManagementService>();

        // Auth（无需 Token 的端点：status, login）
        _app.MapGet(prefix + "/auth/status", () =>
        {
            var s = _deps.SettingsService.Load();
            var envToken = Environment.GetEnvironmentVariable("APICARGO_ADMIN_TOKEN");
            var hasToken = !string.IsNullOrEmpty(envToken) || !string.IsNullOrEmpty(s.ManagementApiToken);
            return Wrap(new { authEnabled = s.ManagementApiAuthEnabled, hasToken });
        });
        _app.MapPost(prefix + "/auth/login", async (HttpRequest req) =>
        {
            string? body = null;
            try { using var sr = new StreamReader(req.Body, Encoding.UTF8); body = await sr.ReadToEndAsync(); }
            catch { }
            string? token = null;
            if (!string.IsNullOrEmpty(body))
            {
                try
                {
                    var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("token", out var t)) token = t.GetString();
                }
                catch { }
            }
            var effective = GetEffectiveToken();
            if (string.IsNullOrEmpty(effective) || token != effective)
                return Results.Json(ApiResult<object>.Fail("INVALID_TOKEN", "Invalid token"), JsonOpt, null, 401);
            return Results.Json(ApiResult<object>.Ok(new { message = "Authenticated" }), JsonOpt);
        });
        _app.MapPost(prefix + "/auth/refresh", (HttpRequest req) =>
        {
            var headerToken = req.Headers["X-Admin-Token"].FirstOrDefault();
            var effective = GetEffectiveToken();
            if (string.IsNullOrEmpty(effective) || headerToken != effective)
                return Results.Json(ApiResult<object>.Fail("UNAUTHORIZED", "Invalid or missing X-Admin-Token header"), JsonOpt, null, 401);
            var s = _deps.SettingsService.Load();
            var newToken = ManagementApiTokenHelper.Generate();
            s.ManagementApiToken = newToken;
            _deps.SettingsService.Save(s);
            return Wrap(new { token = newToken });
        });
        _app.MapPost(prefix + "/auth/disable", (HttpRequest req) =>
        {
            var headerToken = req.Headers["X-Admin-Token"].FirstOrDefault();
            var effective = GetEffectiveToken();
            if (string.IsNullOrEmpty(effective) || headerToken != effective)
                return Results.Json(ApiResult<object>.Fail("UNAUTHORIZED", "Invalid or missing X-Admin-Token header"), JsonOpt, null, 401);
            var s = _deps.SettingsService.Load();
            s.ManagementApiAuthEnabled = false;
            _deps.SettingsService.Save(s);
            return Wrap(new { message = "Authentication disabled. Re-enable in Settings.", warning = true });
        });

        _app.MapPost(prefix + "/projects/{projectId}/auto-assign", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project auto-assign has been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/auto-assign/preview", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project auto-assign preview has been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/rebalance", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project rebalance has been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/rebalance/preview", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project rebalance preview has been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/suggestions/approve", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project orchestration suggestion APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/suggestions/reject", (string projectId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Project orchestration suggestion APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/tasks/{taskId}/{action}", (string projectId, string taskId, string action, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Task command APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/tasks/{taskId}/subtasks", (string projectId, string taskId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Task subtask APIs have been removed."), JsonOpt, null, 410));
        _app.MapGet(prefix + "/tools", () =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool binding APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/tools", (HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool binding APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/tools/bind", async (string projectId, string agentId, HttpRequest req) =>
        {
            string? body = null;
            try { using var sr = new StreamReader(req.Body, Encoding.UTF8); body = await sr.ReadToEndAsync(); }
            catch { }

            string toolId = "";
            string source = "user";
            string note = "";
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("toolId", out var toolProp)) toolId = toolProp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("source", out var sourceProp)) source = sourceProp.GetString() ?? "user";
                    if (doc.RootElement.TryGetProperty("note", out var noteProp)) note = noteProp.GetString() ?? "";
                }
                catch { }
            }

            return Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool binding APIs have been removed."), JsonOpt, null, 410);
        });
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/tools/unbind", async (string projectId, string agentId, HttpRequest req) =>
        {
            string? body = null;
            try { using var sr = new StreamReader(req.Body, Encoding.UTF8); body = await sr.ReadToEndAsync(); }
            catch { }

            string toolId = "";
            string source = "user";
            string note = "";
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("toolId", out var toolProp)) toolId = toolProp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("source", out var sourceProp)) source = sourceProp.GetString() ?? "user";
                    if (doc.RootElement.TryGetProperty("note", out var noteProp)) note = noteProp.GetString() ?? "";
                }
                catch { }
            }

            return Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool binding APIs have been removed."), JsonOpt, null, 410);
        });
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/tools/policy", async (string projectId, string agentId, HttpRequest req) =>
        {
            string? body = null;
            try { using var sr = new StreamReader(req.Body, Encoding.UTF8); body = await sr.ReadToEndAsync(); }
            catch { }

            string allowedCapabilities = "";
            string deniedCapabilities = "";
            string recommendedToolId = "";
            string source = "user";
            string note = "";
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("allowedCapabilities", out var allowProp)) allowedCapabilities = allowProp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("deniedCapabilities", out var denyProp)) deniedCapabilities = denyProp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("recommendedToolId", out var recProp)) recommendedToolId = recProp.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("source", out var sourceProp)) source = sourceProp.GetString() ?? "user";
                    if (doc.RootElement.TryGetProperty("note", out var noteProp)) note = noteProp.GetString() ?? "";
                }
                catch { }
            }

            return Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool policy APIs have been removed."), JsonOpt, null, 410);
        });
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/execution-profile", (string projectId, string agentId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent execution profile APIs have been removed."), JsonOpt, null, 410));
        _app.MapGet(prefix + "/execution-models", () =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent execution profile APIs have been removed."), JsonOpt, null, 410));
        _app.MapGet(prefix + "/projects/{projectId}/agents/{agentId}/tools/recommendation", (string projectId, string agentId) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool recommendation APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/tools/bind-recommended", async (string projectId, string agentId, HttpRequest req) =>
        {
            string? body = null;
            try { using var sr = new StreamReader(req.Body, Encoding.UTF8); body = await sr.ReadToEndAsync(); }
            catch { }

            string source = "user";
            string note = "";
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("source", out var sourceProp)) source = sourceProp.GetString() ?? "user";
                    if (doc.RootElement.TryGetProperty("note", out var noteProp)) note = noteProp.GetString() ?? "";
                }
                catch { }
            }

            return Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent tool recommendation APIs have been removed."), JsonOpt, null, 410);
        });
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/command", (string projectId, string agentId, HttpRequest req) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent command APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/pause", (string projectId, string agentId) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent command APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/resume", (string projectId, string agentId) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent command APIs have been removed."), JsonOpt, null, 410));
        _app.MapPost(prefix + "/projects/{projectId}/agents/{agentId}/retry", (string projectId, string agentId) =>
            Results.Json(ApiResult<object>.Fail("FEATURE_REMOVED", "Agent command APIs have been removed."), JsonOpt, null, 410));

        // Providers
        _app.MapGet(prefix + "/providers", () => Wrap(svc.ListProviders()));
        _app.MapGet(prefix + "/providers/{id}", (string id) => WrapGet(svc.GetProvider(id), "PROVIDER_NOT_FOUND"));
        _app.MapGet(prefix + "/providers/health", () =>
        {
            var providers = _deps.ProviderRepo.GetAll()
                .Where(provider => provider.IsEnabled)
                .OrderBy(provider => provider.Priority)
                .ToList();
            var snapshots = _deps.ProviderHealthService.GetAllProviderSnapshots(providers)
                .Select(snapshot => new
                {
                    providerId = snapshot.ProviderId,
                    score = snapshot.Score,
                    status = snapshot.Status,
                    ewmaLatencyMs = snapshot.EwmaLatencyMs,
                    successRate = snapshot.SuccessRate,
                    requestCount = snapshot.RequestCount,
                    cooldownActive = snapshot.CooldownActive,
                    circuitState = snapshot.CircuitState,
                    performanceScope = snapshot.PerformanceScope
                });
            return Wrap(snapshots);
        });
        _app.MapGet(prefix + "/rate-limit/scopes", (int? take) =>
        {
            var snapshots = _deps.TokenRateLimitService.GetActiveSnapshots(take ?? 100)
                .Select(snapshot => new
                {
                    scopeKey = snapshot.ScopeKey,
                    enabled = snapshot.Enabled,
                    requestsInWindow = snapshot.RequestsInWindow,
                    reservedInputTokensInWindow = snapshot.ReservedInputTokensInWindow,
                    effectiveTotalTokensInWindow = snapshot.EffectiveTotalTokensInWindow,
                    requestLimit = snapshot.RequestLimit,
                    inputTokenLimit = snapshot.InputTokenLimit,
                    totalTokenLimit = snapshot.TotalTokenLimit,
                    retryAfterSeconds = snapshot.RetryAfterSeconds
                });
            return Wrap(snapshots);
        });
        _app.MapPost(prefix + "/providers", (ProviderDto dto) => Wrap(svc.CreateProvider(dto ?? new ProviderDto())));
        _app.MapPut(prefix + "/providers/{id}", (string id, ProviderDto dto) => WrapUpdate(svc.UpdateProvider(id, dto ?? new ProviderDto()), "PROVIDER_NOT_FOUND"));
        _app.MapDelete(prefix + "/providers/{id}", (string id) =>
        {
            var ok = svc.DeleteProvider(id);
            return ok ? Wrap(true) : WrapFail("PROVIDER_IN_USE", "Cannot delete: some SubKeys are bound to this provider.");
        });
        _app.MapPost(prefix + "/providers/{id}/test", (string id) => Wrap(svc.TestProvider(id)));

        // SubKeys
        _app.MapGet(prefix + "/subkeys", (int? skip, int? take) => WrapSubKeysList(svc.ListSubKeys(skip ?? 0, take ?? 50)));
        _app.MapGet(prefix + "/subkeys/{id}", (string id) => WrapGet(svc.GetSubKey(id), "SUBKEY_NOT_FOUND"));
        _app.MapPost(prefix + "/subkeys", (SubKeyDto dto) => Wrap(svc.CreateSubKey(dto ?? new SubKeyDto())));
        _app.MapPut(prefix + "/subkeys/{id}", (string id, SubKeyDto dto) => WrapUpdate(svc.UpdateSubKey(id, dto ?? new SubKeyDto()), "SUBKEY_NOT_FOUND"));
        _app.MapDelete(prefix + "/subkeys/{id}", (string id) => Wrap(svc.DeleteSubKey(id)));
        _app.MapPost(prefix + "/subkeys/{id}/regenerate", (string id) =>
        {
            var newKey = svc.RegenerateSubKey(id);
            return newKey == null ? WrapFail("SUBKEY_NOT_FOUND", "SubKey not found.") : Wrap(new { key = newKey });
        });

        // Settings
        _app.MapGet(prefix + "/settings", () => Wrap(svc.GetGlobalSettings()));
        _app.MapPut(prefix + "/settings", (GlobalSettingsDto dto) => Wrap(svc.UpdateGlobalSettings(dto ?? new GlobalSettingsDto())));

        // Stats
        _app.MapGet(prefix + "/stats", (DateTime? from, DateTime? to) => Wrap(svc.GetStatsOverview(from, to)));
        _app.MapGet(prefix + "/stats/daily", (DateTime? from, DateTime? to) =>
        {
            var f = from ?? DateTime.UtcNow.AddDays(-30);
            var t = to ?? DateTime.UtcNow;
            return Wrap(svc.GetDailyStats(f, t));
        });
        _app.MapGet(prefix + "/stats/by-subkey", (DateTime? from, DateTime? to) =>
        {
            var f = from ?? DateTime.UtcNow.AddDays(-30);
            var t = to ?? DateTime.UtcNow;
            return Wrap(svc.GetStatsBySubKey(f, t));
        });
        _app.MapGet(prefix + "/stats/by-provider", (DateTime? from, DateTime? to) =>
        {
            var f = from ?? DateTime.UtcNow.AddDays(-30);
            var t = to ?? DateTime.UtcNow;
            return Wrap(svc.GetStatsByProvider(f, t));
        });
        _app.MapGet(prefix + "/operations/overview", () =>
        {
            var settings = _deps.SettingsService.Load();
            var enabledProviders = _deps.ProviderRepo.GetAll()
                .Where(provider => provider.IsEnabled)
                .OrderBy(provider => provider.Priority)
                .ToList();
            var healthSnapshots = _deps.ProviderHealthService.GetAllProviderSnapshots(enabledProviders).ToList();
            var circuitSnapshots = _deps.CircuitBreakerService.GetAllSnapshots().ToList();
            var openCircuits = circuitSnapshots.Where(snapshot => snapshot.Status == "open").ToList();
            var halfOpenCircuits = circuitSnapshots.Where(snapshot => snapshot.Status == "half-open").ToList();
            var activeRateLimitScopes = _deps.TokenRateLimitService.GetActiveSnapshots(20).ToList();
            var recentRequestProblems = _deps.RequestLogRepo.GetPaged(0, 20)
                .Where(log => !string.Equals(log.Status, "success", StringComparison.OrdinalIgnoreCase) &&
                              !string.Equals(log.Status, "cache-hit", StringComparison.OrdinalIgnoreCase))
                .Take(10)
                .Select(log => new
                {
                    traceId = log.TraceId,
                    subKeyId = log.SubKeyId,
                    providerId = log.ProviderId,
                    model = log.Model,
                    status = log.Status,
                    durationMs = log.DurationMs,
                    createdAt = log.CreatedAt
                });

            return Wrap(new
            {
                generatedAt = DateTime.UtcNow,
                providers = new
                {
                    enabled = enabledProviders.Count,
                    healthy = healthSnapshots.Count(snapshot => snapshot.Status == "healthy"),
                    degraded = healthSnapshots.Count(snapshot => snapshot.Status == "degraded"),
                    unhealthy = healthSnapshots.Count(snapshot => snapshot.Status == "unhealthy"),
                    topUnhealthy = healthSnapshots
                        .Where(snapshot => snapshot.Status != "healthy")
                        .Take(5)
                        .Select(snapshot => new
                        {
                            providerId = snapshot.ProviderId,
                            score = snapshot.Score,
                            status = snapshot.Status,
                            cooldownActive = snapshot.CooldownActive,
                            circuitState = snapshot.CircuitState
                        })
                },
                circuits = new
                {
                    openCount = openCircuits.Count,
                    halfOpenCount = halfOpenCircuits.Count,
                    topOpen = openCircuits
                        .Take(10)
                        .Select(snapshot => new
                        {
                            providerId = snapshot.ProviderId,
                            modelName = snapshot.ModelName,
                            status = snapshot.Status,
                            remainingOpenSeconds = snapshot.RemainingOpenSeconds,
                            lastReason = snapshot.LastReason,
                            lastStatusCode = snapshot.LastStatusCode,
                            scope = snapshot.Scope
                        })
                },
                rateLimit = new
                {
                    enabled = settings.TokenRateLimitEnabled,
                    activeScopeCount = activeRateLimitScopes.Count,
                    topScopes = activeRateLimitScopes.Select(snapshot => new
                    {
                        scopeKey = snapshot.ScopeKey,
                        requestsInWindow = snapshot.RequestsInWindow,
                        reservedInputTokensInWindow = snapshot.ReservedInputTokensInWindow,
                        effectiveTotalTokensInWindow = snapshot.EffectiveTotalTokensInWindow,
                        requestLimit = snapshot.RequestLimit,
                        inputTokenLimit = snapshot.InputTokenLimit,
                        totalTokenLimit = snapshot.TotalTokenLimit,
                        retryAfterSeconds = snapshot.RetryAfterSeconds
                    })
                },
                tracing = new
                {
                    recentProblemRequests = recentRequestProblems
                },
                controls = new
                {
                    autoFailover = settings.AutoFailover,
                    timeoutEnabled = settings.TimeoutEnabled,
                    timeoutSeconds = settings.TimeoutSeconds,
                    cacheEnabled = settings.CacheEnabled,
                    defaultRoutingStrategy = settings.DefaultRoutingStrategy
                }
            });
        });
        _app.MapGet(prefix + "/traces/{traceId}", (string traceId, int? take) =>
        {
            var limit = Math.Clamp(take ?? 100, 1, 500);
            var requestLogs = _deps.RequestLogRepo.GetByTraceId(traceId, limit)
                .Select(log => new
                {
                    id = log.Id,
                    traceId = log.TraceId,
                    subKeyId = log.SubKeyId,
                    providerId = log.ProviderId,
                    model = log.Model,
                    status = log.Status,
                    cacheSource = log.CacheSource,
                    cacheScope = log.CacheScope,
                    durationMs = log.DurationMs,
                    cost = log.Cost,
                    createdAt = log.CreatedAt
                });
            var routingLogs = _deps.RoutingLogRepo.GetByTraceId(traceId, limit)
                .Select(log => new
                {
                    id = log.Id,
                    traceId = log.TraceId,
                    subKeyId = log.SubKeyId,
                    requestSummary = log.RequestSummary,
                    classifiedType = log.ClassifiedType,
                    selectedProviderId = log.SelectedProviderId,
                    candidatesJson = log.CandidatesJson,
                    latencyMs = log.LatencyMs,
                    success = log.Success,
                    createdAt = log.CreatedAt
                });
            return Wrap(new { traceId, requestLogs, routingLogs });
        });

        _cts = new CancellationTokenSource();
        _runTask = HostingAbstractionsHostExtensions.RunAsync((IHost)_app, _cts.Token);
        DiagnosticLog.Write("ManagementApi", $"Management API listening on http://localhost:{_port}{prefix}");
        var startSettings = _deps.SettingsService.Load();
        if (startSettings.ManagementApiAuthEnabled)
        {
            DiagnosticLog.Write("ManagementApi", "Authentication enabled");
            DiagnosticLog.Write("ManagementApi", "Token: " + ManagementApiTokenHelper.Mask(GetEffectiveToken()) + " (click Settings to view full token)");
        }
        await Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts == null) return;
        await _cts.CancelAsync();
        _cts.Dispose();
        _cts = null;
        if (_app != null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _app = null;
        }
        _runTask = null;
    }

    /// <summary>环境变量 APICARGO_ADMIN_TOKEN 覆盖数据库 Token</summary>
    private string GetEffectiveToken()
    {
        var env = Environment.GetEnvironmentVariable("APICARGO_ADMIN_TOKEN");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        var s = _deps.SettingsService.Load();
        return s.ManagementApiToken ?? "";
    }

    /// <summary>校验 X-Admin-Token：auth/status 与 auth/login 不校验，其余端点需带有效 Token</summary>
    private async Task AdminTokenAuthMiddleware(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path.Value?.TrimStart('/') ?? "";
        var authPrefix = "api/management/auth/";
        if (path.StartsWith(authPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var action = path.Length > authPrefix.Length ? path.Substring(authPrefix.Length).Split('/')[0] : "";
            if (action.Equals("status", StringComparison.OrdinalIgnoreCase) || action.Equals("login", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }
        }

        var s = _deps.SettingsService.Load();
        if (!s.ManagementApiAuthEnabled)
        {
            await next(context);
            return;
        }

        var headerToken = context.Request.Headers["X-Admin-Token"].FirstOrDefault();
        var effective = GetEffectiveToken();
        if (string.IsNullOrEmpty(headerToken) || effective.Length == 0 || headerToken != effective)
        {
            context.Response.StatusCode = 401;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(ApiResult<object>.Fail("UNAUTHORIZED", "Invalid or missing X-Admin-Token header"), JsonOpt);
            return;
        }
        await next(context);
    }

    private static IResult WrapUnauthorized()
    {
        return Results.Json(ApiResult<object>.Fail("UNAUTHORIZED", "Invalid or missing X-Admin-Token header"), JsonOpt, null, 401);
    }

    private static bool IsPortInUse(int port)
    {
        try
        {
            using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return false;
        }
        catch { return true; }
    }

    private static IResult Wrap<T>(T data)
    {
        return Results.Json(ApiResult<T>.Ok(data), JsonOpt);
    }

    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static IResult WrapFail(string code, string message)
    {
        return Results.Json(ApiResult<object>.Fail(code, message), JsonOpt, null, 400);
    }

    private static IResult WrapGet<T>(T? value, string notFoundCode)
    {
        if (value == null) return Results.Json(ApiResult<object>.Fail(notFoundCode, "Not found."), JsonOpt, null, 404);
        return Results.Json(ApiResult<T>.Ok(value), JsonOpt);
    }

    private static IResult WrapUpdate<T>(T? value, string notFoundCode)
    {
        if (value == null) return Results.Json(ApiResult<object>.Fail(notFoundCode, "Not found."), JsonOpt, null, 404);
        return Results.Json(ApiResult<T>.Ok(value), JsonOpt);
    }

    private static IResult WrapSubKeysList((IReadOnlyList<SubKeyDto> List, int Total) pair)
    {
        return Results.Json(ApiResult<object>.Ok(new { list = pair.List, total = pair.Total }), JsonOpt);
    }

    // Project/Agent 编排相关的快照类型和工作台 API 已移除。

    private sealed class DiagnosticLogProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new DiagnosticLogger(categoryName);
        public void Dispose() { }
    }

    private sealed class DiagnosticLogger : ILogger
    {
        private readonly string _category;

        public DiagnosticLogger(string categoryName) => _category = categoryName;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var msg = formatter(state, exception);
            DiagnosticLog.Write("ManagementApi", $"[{_category}] {msg}");
            if (exception != null) DiagnosticLog.WriteException("ManagementApi", msg, exception);
        }
    }

    private static bool IsRemovedAgentControlCenterPath(PathString path)
    {
        if (!path.HasValue)
        {
            return false;
        }

        var value = path.Value!;
        return value.StartsWith("/api/management/projects", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/api/management/main-agent-templates", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("/api/management/tools", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/api/management/execution-models", StringComparison.OrdinalIgnoreCase);
    }
}
