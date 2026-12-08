using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using ApiCargo.Helpers;
using ApiCargo.Models;
using Microsoft.AspNetCore.Http;

namespace ApiCargo.Services;

public sealed class RequestRoutingContext
{
    public string Mode { get; init; } = "standard";
    public string ProfileId { get; init; } = "standard";
    public string LockReason { get; init; } = "none";
    public string StickyPolicy { get; init; } = "none";
    public string StickyPolicyBase { get; init; } = "none";
    public string StickyBreakReason { get; init; } = "none";
    public string? SessionKey { get; init; }
    public bool CapabilityLockActive { get; init; }
    public bool StrongSignal { get; init; }
    public bool UsedFallbackFingerprint { get; init; }
    public IReadOnlyList<string> RequiredCapabilities { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> PreferredCapabilities { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Signals { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockedProviderIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> BlockedModelKeys { get; init; } = Array.Empty<string>();
    public string? StickyProviderId { get; init; }
    public string? StickyModelName { get; init; }
}

public sealed class RequestContextAnalyzer
{
    public const string OpenClawProfileId = "openclaw-compatible-v1";

    private static readonly TimeSpan SessionTtl = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan HardFailureTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ProviderAuthFailureTtl = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan ProviderRateLimitTtl = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan ProviderTransientFailureTtl = TimeSpan.FromMinutes(2);
    private const int ProviderStickyBreakThreshold = 2;

    private static readonly string[] BrowserToolMarkers =
    [
        "browser",
        "snapshot",
        "screenshot",
        "click",
        "navigate",
        "scroll",
        "focus",
        "targetid"
    ];

    private static readonly string[] ShellToolMarkers =
    [
        "exec",
        "process",
        "read",
        "write",
        "edit",
        "terminal",
        "shell",
        "bash",
        "powershell"
    ];

    private static readonly string[] OpenClawToolMarkers =
    [
        "browser",
        "exec",
        "process",
        "read",
        "write",
        "edit",
        "sessions_spawn",
        "message",
        "memory_search",
        "memory_get"
    ];

    private static readonly string[] BrowserPromptMarkers =
    [
        "control web browser",
        "snapshot+act",
        "use snapshot",
        "browser automation",
        "browser snapshot"
    ];

    private static readonly string[] ShellPromptMarkers =
    [
        "run shell commands",
        "shell commands",
        "terminal command",
        "powershell command"
    ];

    private static readonly string[] OpenClawPromptMarkers =
    [
        "control web browser",
        "run shell commands",
        "read file contents",
        "memory recall",
        "sessions_spawn",
        "toolresult",
        "toolcall"
    ];

    private readonly ConcurrentDictionary<string, SessionState> _sessions = new(StringComparer.Ordinal);

    public static string BuildScopedModelKey(string? providerId, string? modelName)
        => $"{providerId?.Trim() ?? string.Empty}::{modelName?.Trim() ?? string.Empty}".ToLowerInvariant();

    public RequestRoutingContext Analyze(HttpRequest request, string? body, SubKey subKey)
    {
        var now = DateTime.UtcNow;
        CleanupExpired(now);

        var inspection = InspectRequest(request, body, subKey);
        SessionState? state = null;

        if (!string.IsNullOrWhiteSpace(inspection.SessionKey) &&
            _sessions.TryGetValue(inspection.SessionKey, out var existing) &&
            existing.ExpiresAtUtc > now)
        {
            lock (existing.SyncRoot)
            {
                PruneFailureMemory(existing, now);
                existing.LastSeenAtUtc = now;
                existing.ExpiresAtUtc = now.Add(SessionTtl);
                state = existing;
            }
        }

        if (inspection.StrongSignal && !string.IsNullOrWhiteSpace(inspection.SessionKey))
        {
            state = _sessions.AddOrUpdate(
                inspection.SessionKey,
                _ => CreateState(inspection, now),
                (_, current) =>
                {
                    lock (current.SyncRoot)
                    {
                        PruneFailureMemory(current, now);
                        current.Mode = PreferMode(current.Mode, inspection.Mode);
                        current.ProfileId = PreferProfileId(current.ProfileId, inspection.ProfileId);
                        current.LockReason = inspection.LockReason;
                        current.StickyPolicy = PreferStickyPolicy(current.StickyPolicy, inspection.StickyPolicy);
                        current.RequiredCapabilities = MergeCapabilities(current.RequiredCapabilities, inspection.RequiredCapabilities);
                        current.PreferredCapabilities = MergeCapabilities(current.PreferredCapabilities, inspection.PreferredCapabilities);
                        current.Signals = MergeSignals(current.Signals, inspection.Signals);
                        current.LastSeenAtUtc = now;
                        current.ExpiresAtUtc = now.Add(SessionTtl);
                    }
                    return current;
                });
        }

        var resolvedMode = inspection.Mode;
        var resolvedProfileId = inspection.ProfileId;
        var resolvedLockReason = inspection.LockReason;
        var stickyPolicyBase = inspection.StickyPolicy;
        var effectiveStickyPolicy = inspection.StickyPolicy;
        var stickyBreakReason = "none";
        var capabilityLockActive = inspection.StrongSignal;
        var requiredCapabilities = inspection.RequiredCapabilities;
        var preferredCapabilities = inspection.PreferredCapabilities;
        var signals = inspection.Signals;
        var stickyProviderId = default(string?);
        var stickyModelName = default(string?);
        var blockedProviderIds = Array.Empty<string>();
        var blockedModelKeys = Array.Empty<string>();

        if (state != null)
        {
            lock (state.SyncRoot)
            {
                PruneFailureMemory(state, now);
                resolvedMode = state.Mode;
                resolvedProfileId = state.ProfileId;
                resolvedLockReason = !inspection.StrongSignal ? "active-session-lock" : inspection.LockReason;
                stickyPolicyBase = PreferStickyPolicy(state.StickyPolicy, inspection.StickyPolicy);
                state.StickyPolicy = stickyPolicyBase;
                capabilityLockActive = true;
                requiredCapabilities = state.RequiredCapabilities;
                preferredCapabilities = state.PreferredCapabilities;
                signals = state.Signals;
                stickyProviderId = state.LastProviderId;
                stickyModelName = state.LastModelName;
                blockedProviderIds = state.BlockedProviders.Keys
                    .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                blockedModelKeys = state.BlockedModels.Keys
                    .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                effectiveStickyPolicy = BuildEffectiveStickyPolicy(state, stickyPolicyBase, out stickyBreakReason);
            }
        }

        return new RequestRoutingContext
        {
            Mode = resolvedMode,
            ProfileId = resolvedProfileId,
            LockReason = resolvedLockReason,
            StickyPolicy = effectiveStickyPolicy,
            StickyPolicyBase = stickyPolicyBase,
            StickyBreakReason = stickyBreakReason,
            SessionKey = inspection.SessionKey,
            CapabilityLockActive = capabilityLockActive,
            StrongSignal = inspection.StrongSignal,
            UsedFallbackFingerprint = inspection.UsedFallbackFingerprint,
            RequiredCapabilities = requiredCapabilities,
            PreferredCapabilities = preferredCapabilities,
            Signals = signals,
            BlockedProviderIds = blockedProviderIds,
            BlockedModelKeys = blockedModelKeys,
            StickyProviderId = stickyProviderId,
            StickyModelName = stickyModelName
        };
    }

    public void RecordSuccessfulSelection(RequestRoutingContext context, Provider provider, ProviderModel model)
    {
        if (!context.CapabilityLockActive || string.IsNullOrWhiteSpace(context.SessionKey))
        {
            return;
        }

        var now = DateTime.UtcNow;
        _sessions.AddOrUpdate(
            context.SessionKey,
            _ =>
            {
                var created = CreateState(context, now);
                lock (created.SyncRoot)
                {
                    ApplySuccessfulSelection(created, provider, model, now);
                }

                return created;
            },
            (_, current) =>
            {
                lock (current.SyncRoot)
                {
                    PruneFailureMemory(current, now);
                    current.Mode = PreferMode(current.Mode, context.Mode);
                    current.ProfileId = PreferProfileId(current.ProfileId, context.ProfileId);
                    current.LockReason = context.LockReason;
                    current.StickyPolicy = PreferStickyPolicy(current.StickyPolicy, context.StickyPolicyBase);
                    current.RequiredCapabilities = MergeCapabilities(current.RequiredCapabilities, context.RequiredCapabilities);
                    current.PreferredCapabilities = MergeCapabilities(current.PreferredCapabilities, context.PreferredCapabilities);
                    current.Signals = MergeSignals(current.Signals, context.Signals);
                    ApplySuccessfulSelection(current, provider, model, now);
                }

                return current;
            });
    }

    public void RecordCandidateFailure(RequestRoutingContext context, Provider provider, ProviderModel model, string reason)
    {
        if (!context.CapabilityLockActive ||
            string.IsNullOrWhiteSpace(context.SessionKey) ||
            string.IsNullOrWhiteSpace(reason))
        {
            return;
        }

        var now = DateTime.UtcNow;
        _sessions.AddOrUpdate(
            context.SessionKey,
            _ =>
            {
                var created = CreateState(context, now);
                lock (created.SyncRoot)
                {
                    ApplyCandidateFailure(created, provider, model, reason, now);
                }

                return created;
            },
            (_, current) =>
            {
                lock (current.SyncRoot)
                {
                    PruneFailureMemory(current, now);
                    current.Mode = PreferMode(current.Mode, context.Mode);
                    current.ProfileId = PreferProfileId(current.ProfileId, context.ProfileId);
                    current.LockReason = context.LockReason;
                    current.StickyPolicy = PreferStickyPolicy(current.StickyPolicy, context.StickyPolicyBase);
                    current.RequiredCapabilities = MergeCapabilities(current.RequiredCapabilities, context.RequiredCapabilities);
                    current.PreferredCapabilities = MergeCapabilities(current.PreferredCapabilities, context.PreferredCapabilities);
                    current.Signals = MergeSignals(current.Signals, context.Signals);
                    current.LastSeenAtUtc = now;
                    current.ExpiresAtUtc = now.Add(SessionTtl);
                    ApplyCandidateFailure(current, provider, model, reason, now);
                }

                return current;
            });
    }

    private static SessionState CreateState(Inspection inspection, DateTime now) => new()
    {
        Mode = inspection.Mode,
        ProfileId = inspection.ProfileId,
        LockReason = inspection.LockReason,
        StickyPolicy = inspection.StickyPolicy,
        RequiredCapabilities = inspection.RequiredCapabilities.ToArray(),
        PreferredCapabilities = inspection.PreferredCapabilities.ToArray(),
        Signals = inspection.Signals.ToArray(),
        LastSeenAtUtc = now,
        ExpiresAtUtc = now.Add(SessionTtl)
    };

    private static SessionState CreateState(RequestRoutingContext context, DateTime now) => new()
    {
        Mode = context.Mode,
        ProfileId = context.ProfileId,
        LockReason = context.LockReason,
        StickyPolicy = context.StickyPolicyBase,
        RequiredCapabilities = context.RequiredCapabilities.ToArray(),
        PreferredCapabilities = context.PreferredCapabilities.ToArray(),
        Signals = context.Signals.ToArray(),
        LastProviderId = context.StickyProviderId,
        LastModelName = context.StickyModelName,
        LastSeenAtUtc = now,
        ExpiresAtUtc = now.Add(SessionTtl)
    };

    private void CleanupExpired(DateTime now)
    {
        foreach (var pair in _sessions)
        {
            lock (pair.Value.SyncRoot)
            {
                PruneFailureMemory(pair.Value, now);
            }

            if (pair.Value.ExpiresAtUtc <= now)
            {
                _sessions.TryRemove(pair.Key, out _);
            }
        }
    }

    private static void ApplySuccessfulSelection(SessionState state, Provider provider, ProviderModel model, DateTime now)
    {
        state.LastProviderId = provider.Id;
        state.LastModelName = model.ModelName;
        state.BlockedProviders.Remove(provider.Id);
        state.BlockedModels.Remove(BuildScopedModelKey(provider.Id, model.ModelName));
        state.StickyModelFailureCount = 0;
        state.StickyProviderFailureCount = 0;
        state.StickyModelFailureExpiresAtUtc = null;
        state.StickyProviderFailureExpiresAtUtc = null;
        state.StickyModelBreakReason = "none";
        state.StickyProviderBreakReason = "none";
        state.LastSeenAtUtc = now;
        state.ExpiresAtUtc = now.Add(SessionTtl);
    }

    private static void ApplyCandidateFailure(SessionState state, Provider provider, ProviderModel model, string reason, DateTime now)
    {
        var normalizedReason = (reason ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedReason))
            return;

        var stickyModelKey = BuildScopedModelKey(state.LastProviderId, state.LastModelName);
        var currentModelKey = BuildScopedModelKey(provider.Id, model.ModelName);
        var hitsStickyModel = !string.IsNullOrWhiteSpace(state.LastProviderId) &&
                              !string.IsNullOrWhiteSpace(state.LastModelName) &&
                              string.Equals(currentModelKey, stickyModelKey, StringComparison.OrdinalIgnoreCase);
        var hitsStickyProvider = !string.IsNullOrWhiteSpace(state.LastProviderId) &&
                                 string.Equals(provider.Id, state.LastProviderId, StringComparison.OrdinalIgnoreCase);

        if (string.Equals(normalizedReason, "upstream-auth", StringComparison.OrdinalIgnoreCase))
        {
            state.BlockedProviders[provider.Id] = new FailureMemory(normalizedReason, now.Add(ProviderAuthFailureTtl));
            state.BlockedModels[currentModelKey] = new FailureMemory(normalizedReason, now.Add(ProviderAuthFailureTtl));
            if (hitsStickyModel)
            {
                state.StickyModelFailureCount = Math.Max(state.StickyModelFailureCount, 1);
                state.StickyModelFailureExpiresAtUtc = now.Add(ProviderAuthFailureTtl);
                state.StickyModelBreakReason = normalizedReason;
            }

            if (hitsStickyProvider)
            {
                state.StickyProviderFailureCount = Math.Max(state.StickyProviderFailureCount, ProviderStickyBreakThreshold);
                state.StickyProviderFailureExpiresAtUtc = now.Add(ProviderAuthFailureTtl);
                state.StickyProviderBreakReason = normalizedReason;
            }

            return;
        }

        if (string.Equals(normalizedReason, "rate-limit", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalizedReason, "service-unavailable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalizedReason, "transient-upstream", StringComparison.OrdinalIgnoreCase))
        {
            var ttl = string.Equals(normalizedReason, "rate-limit", StringComparison.OrdinalIgnoreCase)
                ? ProviderRateLimitTtl
                : ProviderTransientFailureTtl;
            state.BlockedProviders[provider.Id] = new FailureMemory(normalizedReason, now.Add(ttl));
            state.BlockedModels[currentModelKey] = new FailureMemory(normalizedReason, now.Add(ttl));

            if (hitsStickyModel)
            {
                state.StickyModelFailureCount = Math.Max(state.StickyModelFailureCount, 1);
                state.StickyModelFailureExpiresAtUtc = now.Add(ttl);
                state.StickyModelBreakReason = normalizedReason;
            }

            if (hitsStickyProvider)
            {
                state.StickyProviderFailureCount = Math.Max(state.StickyProviderFailureCount, ProviderStickyBreakThreshold);
                state.StickyProviderFailureExpiresAtUtc = now.Add(ttl);
                state.StickyProviderBreakReason = normalizedReason;
            }

            return;
        }

        if (!IsStickyBreakingReason(normalizedReason))
            return;

        state.BlockedModels[currentModelKey] = new FailureMemory(normalizedReason, now.Add(HardFailureTtl));
        if (hitsStickyModel)
        {
            state.StickyModelFailureCount += 1;
            state.StickyModelFailureExpiresAtUtc = now.Add(HardFailureTtl);
            state.StickyModelBreakReason = normalizedReason;
        }

        if (hitsStickyProvider)
        {
            state.StickyProviderFailureCount += 1;
            state.StickyProviderFailureExpiresAtUtc = now.Add(HardFailureTtl);
            state.StickyProviderBreakReason = normalizedReason;
        }
    }

    private static bool IsStickyBreakingReason(string reason)
        => string.Equals(reason, "upstream-model-or-endpoint-not-found", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(reason, "upstream-model-or-compatibility", StringComparison.OrdinalIgnoreCase) ||
           string.Equals(reason, "context-window", StringComparison.OrdinalIgnoreCase);

    private static void PruneFailureMemory(SessionState state, DateTime now)
    {
        RemoveExpiredFailures(state.BlockedProviders, now);
        RemoveExpiredFailures(state.BlockedModels, now);

        if (state.StickyModelFailureCount > 0 &&
            (string.IsNullOrWhiteSpace(state.LastModelName) ||
             state.StickyModelFailureExpiresAtUtc <= now))
        {
            state.StickyModelFailureCount = 0;
            state.StickyModelFailureExpiresAtUtc = null;
            state.StickyModelBreakReason = "none";
        }

        if (state.StickyProviderFailureCount > 0 &&
            (string.IsNullOrWhiteSpace(state.LastProviderId) ||
             state.StickyProviderFailureExpiresAtUtc <= now))
        {
            state.StickyProviderFailureCount = 0;
            state.StickyProviderFailureExpiresAtUtc = null;
            state.StickyProviderBreakReason = "none";
        }
    }

    private static void RemoveExpiredFailures(Dictionary<string, FailureMemory> failures, DateTime now)
    {
        var expiredKeys = failures
            .Where(pair => pair.Value.ExpiresAtUtc <= now)
            .Select(static pair => pair.Key)
            .ToArray();

        foreach (var key in expiredKeys)
        {
            failures.Remove(key);
        }
    }

    private static string BuildEffectiveStickyPolicy(SessionState state, string basePolicy, out string breakReason)
    {
        var allowExact = AllowsExactModelStickiness(basePolicy);
        var allowProviderFamily = AllowsProviderFamilyStickiness(basePolicy);
        var reasons = new List<string>();
        FailureMemory? stickyModelFailure = null;
        FailureMemory? stickyProviderFailure = null;

        if (allowExact)
        {
            var shouldBreakExact = state.StickyModelFailureCount > 0;
            if (!shouldBreakExact &&
                !string.IsNullOrWhiteSpace(state.LastProviderId) &&
                !string.IsNullOrWhiteSpace(state.LastModelName))
            {
                var stickyModelKey = BuildScopedModelKey(state.LastProviderId, state.LastModelName);
                shouldBreakExact = state.BlockedModels.TryGetValue(stickyModelKey, out stickyModelFailure);
            }

            if (shouldBreakExact)
            {
                allowExact = false;
                reasons.Add($"exact-model:{ResolveBreakReason(stickyModelFailure?.Reason ?? state.StickyModelBreakReason, state.StickyModelFailureCount)}");
            }
        }

        if (allowProviderFamily)
        {
            var shouldBreakProvider = state.StickyProviderFailureCount >= ProviderStickyBreakThreshold;
            if (!shouldBreakProvider &&
                !string.IsNullOrWhiteSpace(state.LastProviderId))
            {
                shouldBreakProvider = state.BlockedProviders.TryGetValue(state.LastProviderId, out stickyProviderFailure);
            }

            if (shouldBreakProvider)
            {
                allowProviderFamily = false;
                reasons.Add($"provider-family:{ResolveBreakReason(stickyProviderFailure?.Reason ?? state.StickyProviderBreakReason, state.StickyProviderFailureCount)}");
            }
        }

        breakReason = reasons.Count == 0 ? "none" : string.Join(", ", reasons);
        return ComposeStickyPolicy(allowExact, allowProviderFamily);
    }

    private static string ResolveBreakReason(string? reason, int failureCount)
    {
        if (!string.IsNullOrWhiteSpace(reason) && !string.Equals(reason, "none", StringComparison.OrdinalIgnoreCase))
            return reason!;

        return failureCount > 0 ? $"hard-failures({failureCount})" : "none";
    }

    private static string ComposeStickyPolicy(bool allowExact, bool allowProviderFamily)
    {
        if (allowExact && allowProviderFamily)
            return "exact-model-provider-family";
        if (allowExact)
            return "exact-model";
        if (allowProviderFamily)
            return "provider-family";
        return "none";
    }

    private static bool AllowsExactModelStickiness(string stickyPolicy)
        => stickyPolicy.Contains("exact-model", StringComparison.OrdinalIgnoreCase);

    private static bool AllowsProviderFamilyStickiness(string stickyPolicy)
        => stickyPolicy.Contains("provider-family", StringComparison.OrdinalIgnoreCase);

    private static Inspection InspectRequest(HttpRequest request, string? body, SubKey subKey)
    {
        var lower = (body ?? string.Empty).ToLowerInvariant();
        JsonNode? root = null;

        try
        {
            if (!string.IsNullOrWhiteSpace(body))
            {
                root = JsonNode.Parse(body);
            }
        }
        catch
        {
            root = null;
        }

        var signals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var toolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasToolsSchema = false;
        var hasToolRole = false;
        var hasAssistantToolCalls = false;
        var hasVisionLikeInput = false;
        var firstSystemText = string.Empty;
        var firstUserText = string.Empty;
        var agentSignalCount = 0;

        if (root is JsonObject obj)
        {
            if (obj["tools"] is JsonArray tools && tools.Count > 0)
            {
                hasToolsSchema = true;
                signals.Add("tool-schema");
                foreach (var tool in tools)
                {
                    foreach (var token in ExtractInterestingStrings(tool))
                    {
                        toolNames.Add(token);
                    }
                }
            }

            if (obj["functions"] is JsonArray functions && functions.Count > 0)
            {
                hasToolsSchema = true;
                signals.Add("function-schema");
                foreach (var function in functions)
                {
                    foreach (var token in ExtractInterestingStrings(function))
                    {
                        toolNames.Add(token);
                    }
                }
            }

            if (obj["tool_choice"] != null || obj["function_call"] != null)
            {
                hasToolsSchema = true;
                signals.Add("tool-choice");
            }

            if (obj["messages"] is JsonArray messages)
            {
                InspectMessages(
                    messages,
                    signals,
                    ref hasToolRole,
                    ref hasAssistantToolCalls,
                    ref hasVisionLikeInput,
                    ref firstSystemText,
                    ref firstUserText,
                    ref agentSignalCount);
            }
        }

        var headerSession = GetHeader(request, "openclaw-session-id", "openclaw-conversation-id", "x-session-id", "x-conversation-id", "session-id", "conversation-id");
        var userAgent = request.Headers.UserAgent.ToString();
        var hasOpenClawHeader = !string.IsNullOrWhiteSpace(GetHeader(request, "openclaw-session-id", "openclaw-conversation-id"));
        var hasOpenClawUserAgent = !string.IsNullOrWhiteSpace(userAgent) &&
                                   userAgent.Contains("openclaw", StringComparison.OrdinalIgnoreCase);
        if (hasOpenClawHeader)
        {
            signals.Add("openclaw-header");
        }

        if (hasOpenClawUserAgent)
        {
            signals.Add("openclaw-user-agent");
        }

        var combinedPrompt = string.Join("\n", new[] { firstSystemText, firstUserText, body ?? string.Empty });
        var hasBrowserTools = toolNames.Count > 0 && ContainsAnyMarker(toolNames, BrowserToolMarkers);
        var hasShellTools = toolNames.Count > 0 && ContainsAnyMarker(toolNames, ShellToolMarkers);
        var hasOpenClawTools = toolNames.Count > 0 && ContainsAnyMarker(toolNames, OpenClawToolMarkers);
        var hasBrowserPrompt = ContainsAnyMarker(combinedPrompt, BrowserPromptMarkers);
        var hasShellPrompt = ContainsAnyMarker(combinedPrompt, ShellPromptMarkers);
        var hasOpenClawPrompt = ContainsAnyMarker(combinedPrompt, OpenClawPromptMarkers);
        var hasSnapshotMarkers = ContainsAnyMarker(combinedPrompt, "snapshot", "screenshot", "screen capture", "targetid", "dom snapshot");

        if (hasBrowserTools)
        {
            signals.Add("browser-tools");
            agentSignalCount += 2;
        }

        if (hasShellTools)
        {
            signals.Add("shell-tools");
            agentSignalCount += 1;
        }

        if (hasOpenClawTools)
        {
            signals.Add("openclaw-tools");
            agentSignalCount += 1;
        }

        if (hasBrowserPrompt)
        {
            signals.Add("browser-prompt");
            agentSignalCount += 1;
        }

        if (hasShellPrompt)
        {
            signals.Add("shell-prompt");
            agentSignalCount += 1;
        }

        if (hasOpenClawPrompt)
        {
            signals.Add("openclaw-prompt");
            agentSignalCount += 1;
        }

        if (hasSnapshotMarkers)
        {
            signals.Add("snapshot-markers");
            agentSignalCount += 1;
        }

        agentSignalCount += CountComputerMarkers(lower);
        if (agentSignalCount >= 2)
        {
            signals.Add("desktop-markers");
        }

        if (hasVisionLikeInput)
        {
            signals.Add("vision-input");
        }

        if (hasToolRole)
        {
            signals.Add("tool-role");
        }

        if (hasAssistantToolCalls)
        {
            signals.Add("assistant-tool-calls");
        }

        var explicitSessionKey = FirstNonEmpty(
            headerSession,
            GetNodeValue(root, "session_id"),
            GetNodeValue(root, "conversation_id"),
            GetNodeValue(root, "thread_id"),
            GetNodeValue(root, "metadata", "session_id"),
            GetNodeValue(root, "metadata", "conversation_id"),
            GetNodeValue(root, "metadata", "thread_id"));

        var isOpenClawLike = hasOpenClawHeader || hasOpenClawUserAgent || hasOpenClawTools || hasOpenClawPrompt;
        var strongSignal = hasToolsSchema || hasToolRole || hasAssistantToolCalls || hasBrowserTools || hasShellTools || isOpenClawLike || agentSignalCount >= 2;

        var usedFallbackFingerprint = false;
        var sessionKey = explicitSessionKey;
        if (string.IsNullOrWhiteSpace(sessionKey) && strongSignal)
        {
            var fingerprint = ModelCapabilityHelper.CreateStableFingerprint(
                subKey.Id,
                isOpenClawLike ? OpenClawProfileId : "standard",
                firstSystemText,
                firstUserText,
                string.Join(",", toolNames.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)),
                string.Join(",", signals.OrderBy(static name => name, StringComparer.OrdinalIgnoreCase)));
            if (!string.IsNullOrWhiteSpace(fingerprint))
            {
                sessionKey = $"fp:{fingerprint}";
                usedFallbackFingerprint = true;
            }
        }

        var required = new List<string>();
        var preferred = new List<string>();
        var mode = "standard";
        var reason = "none";
        var profileId = isOpenClawLike ? OpenClawProfileId : "standard";
        var stickyPolicy = "none";

        if (hasToolsSchema || hasToolRole || hasAssistantToolCalls)
        {
            required.Add(ModelCapabilityHelper.ToolCalls);
            mode = "tool-agent";
            reason = hasToolsSchema ? "tool-schema" : hasToolRole ? "tool-role" : "assistant-tool-call";
            stickyPolicy = PreferStickyPolicy(stickyPolicy, "exact-model");
        }

        if (hasShellTools || hasShellPrompt)
        {
            preferred.Add(ModelCapabilityHelper.ShellLoop);
            reason = reason == "none" ? (hasShellTools ? "shell-tools" : "shell-prompt") : reason;
            stickyPolicy = PreferStickyPolicy(stickyPolicy, "provider-family");
        }

        if (hasBrowserTools || hasBrowserPrompt || hasSnapshotMarkers)
        {
            preferred.Add(ModelCapabilityHelper.BrowserLoop);
            preferred.Add(ModelCapabilityHelper.ComputerUse);
            mode = "desktop-agent";
            reason = hasBrowserTools ? "browser-tools" : hasBrowserPrompt ? "browser-prompt" : "snapshot-markers";
            stickyPolicy = PreferStickyPolicy(stickyPolicy, "exact-model-provider-family");
        }

        if (hasVisionLikeInput)
        {
            required.Add(ModelCapabilityHelper.Vision);
            if (hasBrowserTools || hasBrowserPrompt || hasSnapshotMarkers)
            {
                preferred.Add(ModelCapabilityHelper.BrowserLoop);
            }
        }

        if (agentSignalCount >= 2)
        {
            preferred.Add(ModelCapabilityHelper.ComputerUse);
            if (mode == "standard")
            {
                mode = "desktop-agent";
                reason = "desktop-markers";
                stickyPolicy = PreferStickyPolicy(stickyPolicy, "provider-family");
            }
        }

        if (profileId == OpenClawProfileId && stickyPolicy == "none")
        {
            stickyPolicy = "exact-model-provider-family";
        }

        return new Inspection
        {
            Mode = mode,
            ProfileId = profileId,
            LockReason = reason,
            StickyPolicy = stickyPolicy,
            SessionKey = sessionKey,
            StrongSignal = strongSignal,
            UsedFallbackFingerprint = usedFallbackFingerprint,
            RequiredCapabilities = MergeCapabilities(required),
            PreferredCapabilities = MergeCapabilities(preferred),
            Signals = MergeSignals(signals)
        };
    }

    private static void InspectMessages(
        JsonArray messages,
        HashSet<string> signals,
        ref bool hasToolRole,
        ref bool hasAssistantToolCalls,
        ref bool hasVisionLikeInput,
        ref string firstSystemText,
        ref string firstUserText,
        ref int agentSignalCount)
    {
        foreach (var messageNode in messages)
        {
            if (messageNode is not JsonObject message)
            {
                continue;
            }

            var role = message["role"]?.GetValue<string>()?.Trim().ToLowerInvariant();
            if (role == "tool")
            {
                hasToolRole = true;
                signals.Add("tool-history");
            }

            if (message["tool_calls"] is JsonArray toolCalls && toolCalls.Count > 0)
            {
                hasAssistantToolCalls = true;
                signals.Add("assistant-tool-history");
            }

            if (message["function_call"] != null)
            {
                hasAssistantToolCalls = true;
                signals.Add("assistant-function-history");
            }

            var content = ExtractTextContent(message["content"]);
            if (string.IsNullOrWhiteSpace(firstSystemText) && role == "system")
            {
                firstSystemText = content;
            }

            if (string.IsNullOrWhiteSpace(firstUserText) && role == "user")
            {
                firstUserText = content;
            }

            if (ContainsVisionContent(message["content"]))
            {
                hasVisionLikeInput = true;
            }

            if (!string.IsNullOrWhiteSpace(content))
            {
                if (ContainsAnyMarker(content, BrowserPromptMarkers))
                {
                    signals.Add("browser-prompt");
                    agentSignalCount += 1;
                }

                if (ContainsAnyMarker(content, ShellPromptMarkers))
                {
                    signals.Add("shell-prompt");
                    agentSignalCount += 1;
                }

                if (ContainsAnyMarker(content, "snapshot", "screenshot", "targetid", "screen capture"))
                {
                    signals.Add("snapshot-markers");
                    agentSignalCount += 1;
                }

                agentSignalCount += CountComputerMarkers(content);
            }
        }
    }

    private static IEnumerable<string> ExtractInterestingStrings(JsonNode? node)
    {
        if (node == null)
        {
            yield break;
        }

        if (node is JsonValue value)
        {
            string? text = null;
            try
            {
                text = value.GetValue<string>();
            }
            catch
            {
                text = null;
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                yield return text!;
            }

            yield break;
        }

        if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                foreach (var text in ExtractInterestingStrings(item))
                {
                    yield return text;
                }
            }

            yield break;
        }

        if (node is JsonObject obj)
        {
            foreach (var pair in obj)
            {
                if (pair.Key.Contains("name", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.Contains("type", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.Contains("description", StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.Contains("title", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var text in ExtractInterestingStrings(pair.Value))
                    {
                        yield return text;
                    }
                }
            }
        }
    }

    private static string ExtractTextContent(JsonNode? contentNode)
    {
        if (contentNode == null)
        {
            return string.Empty;
        }

        if (contentNode is JsonValue value)
        {
            try
            {
                return value.GetValue<string>() ?? string.Empty;
            }
            catch
            {
                return value.ToJsonString();
            }
        }

        if (contentNode is JsonArray array)
        {
            var parts = new List<string>();
            foreach (var item in array)
            {
                if (item is JsonObject obj)
                {
                    if (obj["text"] is JsonValue textValue)
                    {
                        try
                        {
                            var text = textValue.GetValue<string>();
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                parts.Add(text);
                            }
                        }
                        catch
                        {
                        }
                    }

                    if (obj["input_text"] is JsonValue inputTextValue)
                    {
                        try
                        {
                            var text = inputTextValue.GetValue<string>();
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                parts.Add(text);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                else
                {
                    parts.Add(ExtractTextContent(item));
                }
            }

            return string.Join("\n", parts.Where(static text => !string.IsNullOrWhiteSpace(text)));
        }

        return contentNode.ToJsonString();
    }

    private static bool ContainsVisionContent(JsonNode? contentNode)
    {
        var lower = contentNode?.ToJsonString().ToLowerInvariant() ?? string.Empty;
        return lower.Contains("image_url", StringComparison.Ordinal) ||
               lower.Contains("input_image", StringComparison.Ordinal) ||
               lower.Contains("data:image/", StringComparison.Ordinal) ||
               lower.Contains("\"type\":\"image\"", StringComparison.Ordinal);
    }

    private static bool ContainsAnyMarker(IEnumerable<string> tokens, IEnumerable<string> markers)
        => tokens.Any(token => ContainsAnyMarker(token, markers));

    private static bool ContainsAnyMarker(string? text, IEnumerable<string> markers)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return markers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsAnyMarker(string? text, params string[] markers)
        => ContainsAnyMarker(text, (IEnumerable<string>)markers);

    private static int CountComputerMarkers(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var lower = text.ToLowerInvariant();
        var markers = new[]
        {
            "computer",
            "desktop",
            "screenshot",
            "screen capture",
            "cursor",
            "mouse",
            "keyboard",
            "click",
            "double_click",
            "right_click",
            "left_click",
            "drag",
            "scroll",
            "move_cursor",
            "key_press",
            "snapshot",
            "targetid"
        };

        return markers.Count(marker => lower.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static string? GetHeader(HttpRequest request, params string[] names)
    {
        foreach (var name in names)
        {
            if (request.Headers.TryGetValue(name, out var value))
            {
                var text = value.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return null;
    }

    private static string? GetNodeValue(JsonNode? root, params string[] path)
    {
        var current = root;
        foreach (var segment in path)
        {
            current = current?[segment];
            if (current == null)
            {
                return null;
            }
        }

        if (current is JsonValue value)
        {
            try
            {
                return value.GetValue<string>()?.Trim();
            }
            catch
            {
                return current.ToJsonString();
            }
        }

        return null;
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static string[] MergeCapabilities(IEnumerable<string> values)
        => MergeCapabilities(Array.Empty<string>(), values);

    private static string[] MergeCapabilities(IEnumerable<string> left, IEnumerable<string> right)
        => left
            .Concat(right)
            .Select(value => ModelCapabilityHelper.NormalizeForStorage(value))
            .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string[] MergeSignals(IEnumerable<string> values)
        => MergeSignals(Array.Empty<string>(), values);

    private static string[] MergeSignals(IEnumerable<string> left, IEnumerable<string> right)
        => left
            .Concat(right)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string PreferMode(string current, string incoming)
    {
        static int Score(string mode) => mode switch
        {
            "desktop-agent" => 3,
            "tool-agent" => 2,
            _ => 1
        };

        return Score(incoming) > Score(current) ? incoming : current;
    }

    private static string PreferProfileId(string current, string incoming)
    {
        static int Score(string profileId) => string.Equals(profileId, OpenClawProfileId, StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        return Score(incoming) > Score(current) ? incoming : current;
    }

    private static string PreferStickyPolicy(string current, string incoming)
    {
        static int Score(string value) => value switch
        {
            "exact-model-provider-family" => 4,
            "exact-model" => 3,
            "provider-family" => 2,
            _ => 1
        };

        return Score(incoming) > Score(current) ? incoming : current;
    }

    private sealed class SessionState
    {
        public object SyncRoot { get; } = new();
        public string Mode { get; set; } = "standard";
        public string ProfileId { get; set; } = "standard";
        public string LockReason { get; set; } = "none";
        public string StickyPolicy { get; set; } = "none";
        public string[] RequiredCapabilities { get; set; } = Array.Empty<string>();
        public string[] PreferredCapabilities { get; set; } = Array.Empty<string>();
        public string[] Signals { get; set; } = Array.Empty<string>();
        public Dictionary<string, FailureMemory> BlockedProviders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FailureMemory> BlockedModels { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int StickyModelFailureCount { get; set; }
        public int StickyProviderFailureCount { get; set; }
        public DateTime? StickyModelFailureExpiresAtUtc { get; set; }
        public DateTime? StickyProviderFailureExpiresAtUtc { get; set; }
        public string StickyModelBreakReason { get; set; } = "none";
        public string StickyProviderBreakReason { get; set; } = "none";
        public string? LastProviderId { get; set; }
        public string? LastModelName { get; set; }
        public DateTime LastSeenAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
    }

    private sealed class FailureMemory(string reason, DateTime expiresAtUtc)
    {
        public string Reason { get; } = reason;
        public DateTime ExpiresAtUtc { get; } = expiresAtUtc;
    }

    private sealed class Inspection
    {
        public string Mode { get; init; } = "standard";
        public string ProfileId { get; init; } = "standard";
        public string LockReason { get; init; } = "none";
        public string StickyPolicy { get; init; } = "none";
        public string? SessionKey { get; init; }
        public bool StrongSignal { get; init; }
        public bool UsedFallbackFingerprint { get; init; }
        public string[] RequiredCapabilities { get; init; } = Array.Empty<string>();
        public string[] PreferredCapabilities { get; init; } = Array.Empty<string>();
        public string[] Signals { get; init; } = Array.Empty<string>();
    }
}
