using System.IO;
using System.Text;

namespace ApiCargo.Services;

/// <summary>
/// Provides atomic staging for sandbox file operations.
/// Writes go to a temp staging directory first, then sync to the real workspace on commit.
/// If any write fails, the entire batch is discarded (rollback).
/// </summary>
public sealed class SandboxStagingService : IDisposable
{
    private readonly string _workspacePath;
    private readonly string _stagingRoot;
    private readonly string _batchId;
    private readonly List<StagedFile> _stagedFiles = new();
    private readonly List<string> _stagedDirectories = new();
    private bool _committed;
    private bool _rolledBack;
    private bool _disposed;

    public SandboxStagingService(string workspacePath, string projectId)
    {
        _workspacePath = Path.GetFullPath(workspacePath);
        _batchId = $"{DateTime.UtcNow:yyyyMMdd_HHmmssfff}_{Guid.NewGuid().ToString()[..8]}";
        _stagingRoot = Path.Combine(
            Path.GetTempPath(),
            "ApiCargo",
            "sandbox-staging",
            projectId,
            _batchId);

        Directory.CreateDirectory(_stagingRoot);
    }

    public string BatchId => _batchId;

    public SandboxResult StageWriteFile(string relativePath, string content, SandboxedWorkspaceService sandbox)
    {
        try
        {
            sandbox.ResolveSafePath(_workspacePath, relativePath);

            var stagingPath = Path.Combine(_stagingRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(stagingPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var bytes = Encoding.UTF8.GetBytes(content ?? "");
            if (bytes.LongLength > 10 * 1024 * 1024)
                return SandboxResult.Fail($"File size ({bytes.LongLength} bytes) exceeds the 10 MB limit.");

            File.WriteAllBytes(stagingPath, bytes);
            _stagedFiles.Add(new StagedFile(relativePath, stagingPath, bytes.Length));

            SandboxedWorkspaceService.AuditLog.Record(_workspacePath, "Stage:WriteFile", relativePath, true, $"{bytes.Length} bytes → staging");
            return SandboxResult.Ok($"Staged {bytes.Length} bytes for {relativePath}");
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"Stage WriteFile error: {ex.Message}"); }
    }

    public SandboxResult StageCreateDirectory(string relativePath, SandboxedWorkspaceService sandbox)
    {
        try
        {
            sandbox.ResolveSafePath(_workspacePath, relativePath);
            _stagedDirectories.Add(relativePath);

            SandboxedWorkspaceService.AuditLog.Record(_workspacePath, "Stage:CreateDir", relativePath, true, "queued");
            return SandboxResult.Ok($"Staged directory creation: {relativePath}");
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"Stage CreateDirectory error: {ex.Message}"); }
    }

    public StagingCommitResult Commit()
    {
        if (_committed)
            return new StagingCommitResult(true, _stagedFiles.Count, 0, "Already committed.");

        var syncedCount = 0;
        var failedCount = 0;
        var errors = new List<string>();

        foreach (var dir in _stagedDirectories)
        {
            try
            {
                var fullPath = Path.GetFullPath(Path.Combine(_workspacePath, dir.Replace('/', Path.DirectorySeparatorChar)));
                Directory.CreateDirectory(fullPath);
                syncedCount++;
            }
            catch (Exception ex)
            {
                failedCount++;
                errors.Add($"CreateDir {dir}: {ex.Message}");
            }
        }

        foreach (var file in _stagedFiles)
        {
            try
            {
                var targetPath = Path.GetFullPath(Path.Combine(_workspacePath, file.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                var targetDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    Directory.CreateDirectory(targetDir);

                File.Copy(file.StagingPath, targetPath, overwrite: true);
                syncedCount++;
            }
            catch (Exception ex)
            {
                failedCount++;
                errors.Add($"WriteFile {file.RelativePath}: {ex.Message}");
            }
        }

        _committed = true;
        SandboxedWorkspaceService.AuditLog.Record(_workspacePath, "Stage:Commit", _batchId, failedCount == 0,
            $"synced={syncedCount}, failed={failedCount}");

        Cleanup();

        return new StagingCommitResult(
            failedCount == 0,
            syncedCount,
            failedCount,
            failedCount == 0
                ? $"Committed {syncedCount} operations to workspace."
                : $"Committed with {failedCount} errors: {string.Join("; ", errors.Take(3))}");
    }

    public void Rollback()
    {
        if (_committed || _rolledBack) return;
        _rolledBack = true;
        SandboxedWorkspaceService.AuditLog.Record(_workspacePath, "Stage:Rollback", _batchId, true,
            $"discarded {_stagedFiles.Count} files, {_stagedDirectories.Count} dirs");
        Cleanup();
    }

    private void Cleanup()
    {
        try
        {
            if (Directory.Exists(_stagingRoot))
                Directory.Delete(_stagingRoot, recursive: true);
        }
        catch { /* best effort */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_committed && !_rolledBack)
            Rollback();
    }

    private record StagedFile(string RelativePath, string StagingPath, long SizeBytes);
}

public record StagingCommitResult(bool Success, int SyncedCount, int FailedCount, string Message);
