using System.Collections.Concurrent;

namespace ApiCargo.Services;

/// <summary>
/// In-memory queue for sandbox operations (Shell, Delete, Git) that require user approval
/// before execution. Thread-safe via ConcurrentDictionary.
/// </summary>
public static class PendingSandboxOperationQueue
{
    private static readonly ConcurrentDictionary<string, PendingSandboxOperation> Operations = new(StringComparer.OrdinalIgnoreCase);

    public static string Enqueue(string projectId, string taskId, SandboxDirective directive)
    {
        var op = new PendingSandboxOperation(
            Guid.NewGuid().ToString(),
            projectId,
            taskId,
            directive,
            DateTime.UtcNow);

        Operations[op.OperationId] = op;
        return op.OperationId;
    }

    public static PendingSandboxOperation? Get(string operationId)
    {
        return Operations.TryGetValue(operationId, out var op) ? op : null;
    }

    public static IReadOnlyList<PendingSandboxOperation> GetByProject(string projectId)
    {
        return Operations.Values
            .Where(op => string.Equals(op.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(op => op.CreatedAt)
            .ToList();
    }

    public static int CountByProject(string projectId)
    {
        return Operations.Values
            .Count(op => string.Equals(op.ProjectId, projectId, StringComparison.OrdinalIgnoreCase));
    }

    public static PendingSandboxOperation? Remove(string operationId)
    {
        return Operations.TryRemove(operationId, out var op) ? op : null;
    }

    public static IReadOnlyList<PendingSandboxOperation> RemoveAllByProject(string projectId)
    {
        var removed = new List<PendingSandboxOperation>();
        foreach (var kvp in Operations)
        {
            if (string.Equals(kvp.Value.ProjectId, projectId, StringComparison.OrdinalIgnoreCase))
            {
                if (Operations.TryRemove(kvp.Key, out var op))
                    removed.Add(op);
            }
        }
        return removed;
    }

    public static SandboxResult ExecuteApproved(PendingSandboxOperation op, string workspacePath)
    {
        var sandbox = new SandboxedWorkspaceService();
        var result = op.Directive.Type switch
        {
            SandboxDirectiveType.Shell => sandbox.ExecuteShell(workspacePath, op.Directive.Content),
            SandboxDirectiveType.DeleteFile => sandbox.DeleteFile(workspacePath, op.Directive.Path),
            SandboxDirectiveType.Git => sandbox.ExecuteGit(workspacePath, op.Directive.Content),
            _ => sandbox.ExecuteBatch(workspacePath, new[] { op.Directive }).FirstOrDefault()
                 ?? SandboxResult.Fail("Unknown directive type.")
        };

        SandboxedWorkspaceService.AuditLog.Record(
            workspacePath,
            $"HITL:Approved:{op.Directive.Type}",
            op.Directive.Type == SandboxDirectiveType.Shell ? op.Directive.Content : op.Directive.Path,
            result.Success,
            result.Message.Length > 200 ? result.Message[..200] + "..." : result.Message);

        return result;
    }
}

public record PendingSandboxOperation(
    string OperationId,
    string ProjectId,
    string TaskId,
    SandboxDirective Directive,
    DateTime CreatedAt);
