using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ApiCargo.Services;

public class SandboxedWorkspaceService
{
    private const long MaxFileSizeBytes = 10 * 1024 * 1024;
    private const long MaxWorkspaceTotalBytes = 500 * 1024 * 1024;
    private const int ShellTimeoutSeconds = 60;
    private const int MaxOutputChars = 8000;
    private const int MaxDirectivesPerBatch = 50;

    private static readonly ConcurrentDictionary<string, long> WorkspaceBytesWritten = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AllowedGitSubcommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "init", "add", "commit", "status", "diff", "log", "branch", "checkout", "merge", "reset", "stash", "tag"
    };

    // --- Dimension 2: Network + Dimension 1: Compute ---
    private static readonly Regex DangerousCommandPattern = new(
        string.Join("|", new[]
        {
            // Destructive filesystem commands
            @"(?:^|\s|&&|\|\||;)\s*(?:format\s|rmdir\s+/s|del\s+/s\s+/q\s+[A-Z]:\\)",
            @"(?:^|\s|&&|\|\||;)\s*(?:rm\s+-rf\s+/|mkfs\.|dd\s+if=)",
            @"(?:^|\s|&&|\|\||;)\s*(?:shutdown|reboot|halt\b|poweroff\b)",
            // Network exfiltration tools
            @"(?:^|\s|&&|\|\||;)\s*(?:curl\s|wget\s|Invoke-WebRequest\b|Invoke-RestMethod\b|iwr\b|irm\b)",
            @"(?:^|\s|&&|\|\||;)\s*(?:nc\s|ncat\s|netcat\s|socat\s|nmap\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:ssh\s|scp\s|sftp\s|rsync\s|ftp\s|telnet\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:certutil\s.*-urlcache)",
            @"(?:^|\s|&&|\|\||;)\s*(?:bitsadmin\s)",
            // PowerShell evasion
            @"(?:^|\s|&&|\|\||;)\s*(?:powershell\s.*-e(?:nc(?:odedcommand)?)\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:pwsh\s.*-e(?:nc(?:odedcommand)?)\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:Set-ExecutionPolicy\b)",
            // Windows registry / system manipulation
            @"(?:^|\s|&&|\|\||;)\s*(?:reg\s+(?:add|delete|import|export)\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:regedit\b|regsvr32\b|mshta\b|wmic\b|cscript\b|wscript\b)",
            @"(?:^|\s|&&|\|\||;)\s*(?:schtasks\s|at\s+\d)",
            @"(?:^|\s|&&|\|\||;)\s*(?:net\s+(?:user|localgroup|share)\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:icacls\s|takeown\s|cacls\s)",
            // Linux privilege escalation / system
            @"(?:^|\s|&&|\|\||;)\s*(?:sudo\s|su\s+-|chmod\s+[0-7]*s|chown\s+root)",
            @"(?:^|\s|&&|\|\||;)\s*(?:mount\s|umount\s|modprobe\s|insmod\s)",
            @"(?:^|\s|&&|\|\||;)\s*(?:iptables\s|firewall-cmd\s|ufw\s)",
            // Data exfiltration via environment / system info
            @"(?:^|\s|&&|\|\||;)\s*(?:printenv\b|env\b|set\b)(?:\s|$)",
            @"(?:^|\s|&&|\|\||;)\s*(?:systeminfo\b|ipconfig\b|ifconfig\b|hostname\b)",
            @"(?:^|\s|&&|\|\||;)\s*(?:whoami\b|id\b|uname\b)",
        }),
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // --- Dimension 5: Supply chain / package install detection ---
    private static readonly Regex PackageInstallPattern = new(
        @"(?:^|\s|&&|\|\||;)\s*(?:npm\s+install|npm\s+i\s|yarn\s+add|pnpm\s+add|pip\s+install|pip3\s+install|dotnet\s+add\s+package|gem\s+install|cargo\s+install|go\s+install|composer\s+require)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // --- Dimension 6: Output sanitization patterns ---
    private static readonly Regex SensitiveOutputPattern = new(
        string.Join("|", new[]
        {
            @"(?:sk-|ghp_|gho_|github_pat_|glpat-|xoxb-|xoxp-|AKIA[0-9A-Z]{16})[A-Za-z0-9\-_]{10,}",
            @"-----BEGIN\s+(?:RSA\s+)?PRIVATE\s+KEY-----",
            @"(?:password|passwd|secret|token|api[_-]?key)\s*[:=]\s*\S{6,}",
        }),
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // --- Dimension 3: Sensitive environment variables to strip ---
    private static readonly HashSet<string> SensitiveEnvVarPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "OPENAI_", "ANTHROPIC_", "AZURE_", "AWS_", "GCP_", "GOOGLE_",
        "API_KEY", "SECRET", "TOKEN", "PASSWORD", "CREDENTIAL",
        "GITHUB_TOKEN", "GH_TOKEN", "NPM_TOKEN", "NUGET_API_KEY",
        "DATABASE_URL", "REDIS_URL", "MONGO_URI",
    };

    public string ResolveSafePath(string workspacePath, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(workspacePath))
            throw new InvalidOperationException("WorkspacePath is not configured for this project.");

        var fullWorkspace = Path.GetFullPath(workspacePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var combined = Path.GetFullPath(Path.Combine(fullWorkspace, relativePath));

        if (!IsUnderWorkspace(combined, fullWorkspace))
            throw new UnauthorizedAccessException($"Path traversal blocked: '{relativePath}' resolves outside the workspace.");

        var realPath = ResolveSymlinks(combined, fullWorkspace);
        if (!IsUnderWorkspace(realPath, fullWorkspace))
            throw new UnauthorizedAccessException($"Symlink target resolves outside workspace: '{relativePath}'.");

        return combined;
    }

    private static bool IsUnderWorkspace(string path, string workspace)
    {
        return path.StartsWith(workspace + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(path, workspace, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveSymlinks(string targetPath, string workspaceRoot)
    {
        var parts = Path.GetRelativePath(workspaceRoot, targetPath).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var current = workspaceRoot;

        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part) || part == ".")
                continue;

            current = Path.Combine(current, part);

            try
            {
                var info = new FileInfo(current);
                if (info.LinkTarget != null)
                {
                    var linkTarget = Path.IsPathRooted(info.LinkTarget)
                        ? Path.GetFullPath(info.LinkTarget)
                        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(current)!, info.LinkTarget));

                    if (!IsUnderWorkspace(linkTarget, workspaceRoot))
                        throw new UnauthorizedAccessException($"Symlink '{part}' points outside workspace to '{linkTarget}'.");

                    current = linkTarget;
                    continue;
                }

                var dirInfo = new DirectoryInfo(current);
                if (dirInfo.Exists && dirInfo.LinkTarget != null)
                {
                    var linkTarget = Path.IsPathRooted(dirInfo.LinkTarget)
                        ? Path.GetFullPath(dirInfo.LinkTarget)
                        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(current)!, dirInfo.LinkTarget));

                    if (!IsUnderWorkspace(linkTarget, workspaceRoot))
                        throw new UnauthorizedAccessException($"Symlink directory '{part}' points outside workspace to '{linkTarget}'.");

                    current = linkTarget;
                }
            }
            catch (UnauthorizedAccessException) { throw; }
            catch { /* path segment doesn't exist yet — safe, it will be created */ }
        }

        return Path.GetFullPath(current);
    }

    public SandboxResult WriteFile(string workspacePath, string relativePath, string content)
    {
        try
        {
            var fullPath = ResolveSafePath(workspacePath, relativePath);
            var bytes = Encoding.UTF8.GetBytes(content ?? "");
            if (bytes.LongLength > MaxFileSizeBytes)
                return SandboxResult.Fail($"File size ({bytes.LongLength} bytes) exceeds the 10 MB limit.");

            var wsKey = Path.GetFullPath(workspacePath);
            var currentTotal = WorkspaceBytesWritten.GetOrAdd(wsKey, 0);
            if (currentTotal + bytes.LongLength > MaxWorkspaceTotalBytes)
                return SandboxResult.Fail($"Workspace total write quota ({MaxWorkspaceTotalBytes / 1024 / 1024} MB) would be exceeded.");

            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllBytes(fullPath, bytes);
            WorkspaceBytesWritten.AddOrUpdate(wsKey, bytes.LongLength, (_, prev) => prev + bytes.LongLength);

            AuditLog.Record(wsKey, "WriteFile", relativePath, true, $"{bytes.Length} bytes");
            return SandboxResult.Ok($"Written {bytes.Length} bytes to {relativePath}");
        }
        catch (UnauthorizedAccessException ex)
        {
            AuditLog.Record(workspacePath, "WriteFile", relativePath, false, ex.Message);
            return SandboxResult.Fail(ex.Message);
        }
        catch (Exception ex)
        {
            AuditLog.Record(workspacePath, "WriteFile", relativePath, false, ex.Message);
            return SandboxResult.Fail($"WriteFile error: {ex.Message}");
        }
    }

    public SandboxResult ReadFile(string workspacePath, string relativePath)
    {
        try
        {
            var fullPath = ResolveSafePath(workspacePath, relativePath);
            if (!File.Exists(fullPath))
                return SandboxResult.Fail($"File not found: {relativePath}");

            var content = File.ReadAllText(fullPath, Encoding.UTF8);
            var sanitized = SanitizeOutput(content);
            AuditLog.Record(workspacePath, "ReadFile", relativePath, true, $"{content.Length} chars");
            return SandboxResult.Ok(TruncateOutput(sanitized));
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"ReadFile error: {ex.Message}"); }
    }

    public SandboxResult DeleteFile(string workspacePath, string relativePath)
    {
        try
        {
            var fullPath = ResolveSafePath(workspacePath, relativePath);
            if (!File.Exists(fullPath))
                return SandboxResult.Ok($"File already absent: {relativePath}");

            File.Delete(fullPath);
            AuditLog.Record(workspacePath, "DeleteFile", relativePath, true, "");
            return SandboxResult.Ok($"Deleted {relativePath}");
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"DeleteFile error: {ex.Message}"); }
    }

    public SandboxResult CreateDirectory(string workspacePath, string relativePath)
    {
        try
        {
            var fullPath = ResolveSafePath(workspacePath, relativePath);
            Directory.CreateDirectory(fullPath);
            AuditLog.Record(workspacePath, "CreateDirectory", relativePath, true, "");
            return SandboxResult.Ok($"Directory ensured: {relativePath}");
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"CreateDirectory error: {ex.Message}"); }
    }

    public SandboxResult ListDirectory(string workspacePath, string relativePath)
    {
        try
        {
            var fullPath = ResolveSafePath(workspacePath, relativePath);
            if (!Directory.Exists(fullPath))
                return SandboxResult.Fail($"Directory not found: {relativePath}");

            var entries = new List<string>();
            foreach (var d in Directory.GetDirectories(fullPath))
                entries.Add("[DIR]  " + Path.GetFileName(d));
            foreach (var f in Directory.GetFiles(fullPath))
                entries.Add("[FILE] " + Path.GetFileName(f));

            AuditLog.Record(workspacePath, "ListDirectory", relativePath, true, $"{entries.Count} entries");
            return SandboxResult.Ok(entries.Count > 0
                ? string.Join("\n", entries)
                : "(empty directory)");
        }
        catch (UnauthorizedAccessException ex) { return SandboxResult.Fail(ex.Message); }
        catch (Exception ex) { return SandboxResult.Fail($"ListDirectory error: {ex.Message}"); }
    }

    public SandboxResult ExecuteShell(string workspacePath, string command)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(workspacePath))
                return SandboxResult.Fail("WorkspacePath is not configured.");

            var fullWorkspace = Path.GetFullPath(workspacePath);
            if (!Directory.Exists(fullWorkspace))
                return SandboxResult.Fail($"Workspace directory does not exist: {workspacePath}");

            if (DangerousCommandPattern.IsMatch(command))
            {
                AuditLog.Record(workspacePath, "Shell:BLOCKED", command, false, "Dangerous command pattern matched");
                return SandboxResult.Fail($"Command blocked by safety policy. Blocked categories: destructive ops, network tools, privilege escalation, system recon.");
            }

            if (PackageInstallPattern.IsMatch(command))
                AuditLog.Record(workspacePath, "Shell:PACKAGE_INSTALL", command, true, "Package install command detected — subject to HITL approval");

            var isWindows = OperatingSystem.IsWindows();
            var psi = new ProcessStartInfo
            {
                FileName = isWindows ? "cmd.exe" : "/bin/bash",
                Arguments = isWindows ? $"/c {command}" : $"-c \"{command.Replace("\"", "\\\"")}\"",
                WorkingDirectory = fullWorkspace,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            StripSensitiveEnvironmentVariables(psi);

            using var process = Process.Start(psi);
            if (process == null)
                return SandboxResult.Fail("Failed to start process.");

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            process.OutputDataReceived += (_, e) => { if (e.Data != null && stdout.Length < MaxOutputChars * 2) stdout.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null && stderr.Length < MaxOutputChars * 2) stderr.AppendLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            if (!process.WaitForExit(ShellTimeoutSeconds * 1000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
                AuditLog.Record(workspacePath, "Shell:TIMEOUT", command, false, $"Killed after {ShellTimeoutSeconds}s");
                return SandboxResult.Fail($"Command timed out after {ShellTimeoutSeconds}s and was killed.");
            }

            var output = stdout.ToString().TrimEnd();
            var errors = stderr.ToString().TrimEnd();
            var combined = string.IsNullOrEmpty(errors)
                ? output
                : output + "\n[stderr]\n" + errors;

            combined = SanitizeOutput(combined);
            combined = TruncateOutput(combined);

            AuditLog.Record(workspacePath, "Shell", command, process.ExitCode == 0, $"exit={process.ExitCode}, output={combined.Length} chars");

            return process.ExitCode == 0
                ? SandboxResult.Ok(string.IsNullOrWhiteSpace(combined) ? "(no output)" : combined)
                : SandboxResult.Fail($"Exit code {process.ExitCode}\n{combined}");
        }
        catch (Exception ex)
        {
            AuditLog.Record(workspacePath, "Shell:ERROR", command, false, ex.Message);
            return SandboxResult.Fail($"ExecuteShell error: {ex.Message}");
        }
    }

    public SandboxResult ExecuteGit(string workspacePath, string args)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(args))
                return SandboxResult.Fail("Git arguments are required.");

            var subcommand = args.TrimStart().Split(' ', 2)[0];
            if (!AllowedGitSubcommands.Contains(subcommand))
                return SandboxResult.Fail($"Git subcommand '{subcommand}' is not allowed. Allowed: {string.Join(", ", AllowedGitSubcommands)}");

            return ExecuteShell(workspacePath, $"git {args}");
        }
        catch (Exception ex) { return SandboxResult.Fail($"ExecuteGit error: {ex.Message}"); }
    }

    public IReadOnlyList<SandboxResult> ExecuteBatch(string workspacePath, IReadOnlyList<SandboxDirective> directives)
    {
        if (directives.Count > MaxDirectivesPerBatch)
        {
            return new[] { SandboxResult.Fail($"Batch size {directives.Count} exceeds the limit of {MaxDirectivesPerBatch} directives per execution.") };
        }

        var results = new List<SandboxResult>(directives.Count);
        foreach (var directive in directives)
        {
            var result = directive.Type switch
            {
                SandboxDirectiveType.WriteFile => WriteFile(workspacePath, directive.Path, directive.Content),
                SandboxDirectiveType.CreateDirectory => CreateDirectory(workspacePath, directive.Path),
                SandboxDirectiveType.DeleteFile => DeleteFile(workspacePath, directive.Path),
                SandboxDirectiveType.ReadFile => ReadFile(workspacePath, directive.Path),
                SandboxDirectiveType.ListDirectory => ListDirectory(workspacePath, directive.Path),
                SandboxDirectiveType.Shell => ExecuteShell(workspacePath, directive.Content),
                SandboxDirectiveType.Git => ExecuteGit(workspacePath, directive.Content),
                _ => SandboxResult.Fail($"Unknown directive type: {directive.Type}")
            };
            results.Add(result);
        }
        return results;
    }

    // --- Dimension 6: Sanitize output to strip leaked secrets ---
    private static string SanitizeOutput(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        return SensitiveOutputPattern.Replace(text, "[REDACTED]");
    }

    // --- Dimension 4: Cap output size ---
    private static string TruncateOutput(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= MaxOutputChars)
            return text;
        return text[..MaxOutputChars] + $"\n... (truncated, {text.Length - MaxOutputChars} chars omitted)";
    }

    // --- Dimension 3: Strip sensitive env vars from child processes ---
    private static void StripSensitiveEnvironmentVariables(ProcessStartInfo psi)
    {
        var hostEnv = Environment.GetEnvironmentVariables();
        foreach (string key in hostEnv.Keys)
        {
            if (IsSensitiveEnvVar(key))
            {
                psi.Environment[key] = "";
            }
        }
    }

    private static bool IsSensitiveEnvVar(string key)
    {
        foreach (var prefix in SensitiveEnvVarPrefixes)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                key.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // --- Dimension 5: Structured audit log ---
    public static class AuditLog
    {
        private static readonly ConcurrentQueue<SandboxAuditEntry> Entries = new();
        private const int MaxEntries = 500;

        public static void Record(string workspace, string operation, string target, bool success, string detail)
        {
            while (Entries.Count >= MaxEntries)
                Entries.TryDequeue(out _);

            Entries.Enqueue(new SandboxAuditEntry(
                DateTime.UtcNow,
                workspace,
                operation,
                target.Length > 200 ? target[..200] + "..." : target,
                success,
                detail.Length > 300 ? detail[..300] + "..." : detail));
        }

        public static IReadOnlyList<SandboxAuditEntry> GetRecent(int count = 50)
        {
            return Entries.Reverse().Take(count).ToList();
        }

        public static IReadOnlyList<SandboxAuditEntry> GetByWorkspace(string workspace, int count = 50)
        {
            return Entries
                .Where(e => string.Equals(e.Workspace, workspace, StringComparison.OrdinalIgnoreCase))
                .Reverse()
                .Take(count)
                .ToList();
        }
    }
}

public record SandboxAuditEntry(
    DateTime Timestamp,
    string Workspace,
    string Operation,
    string Target,
    bool Success,
    string Detail);

public record SandboxResult(bool Success, string Message)
{
    public static SandboxResult Ok(string message) => new(true, message);
    public static SandboxResult Fail(string message) => new(false, message);
}

public enum SandboxDirectiveType
{
    WriteFile,
    CreateDirectory,
    DeleteFile,
    ReadFile,
    ListDirectory,
    Shell,
    Git
}

public record SandboxDirective(SandboxDirectiveType Type, string Path, string Content);
