using System.IO;

namespace ApiCargo.Helpers;

/// <summary>
/// 简单诊断日志：优先写入 AppData\ApiCargo，失败时回退到 exe 所在目录，便于排查启动与运行问题。
/// </summary>
public static class DiagnosticLog
{
    private static readonly string LogDirPrimary = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        SecureFolderHelper.AppDataFolderName);
    private static string? _logDirUsed;
    private static readonly object Lock = new();

    private static string GetLogDir()
    {
        if (_logDirUsed != null) return _logDirUsed;
        try
        {
            if (!Directory.Exists(LogDirPrimary))
                Directory.CreateDirectory(LogDirPrimary);
            _logDirUsed = LogDirPrimary;
            return _logDirUsed;
        }
        catch
        {
            _logDirUsed = AppContext.BaseDirectory ?? ".";
            return _logDirUsed;
        }
    }

    private static void AppendToLog(string content)
    {
        lock (Lock)
        {
            try
            {
                var dir = GetLogDir();
                var logFile = Path.Combine(dir, "diagnostic.log");
                File.AppendAllText(logFile, content);
            }
            catch
            {
                try
                {
                    _logDirUsed = AppContext.BaseDirectory ?? ".";
                    var fallback = Path.Combine(_logDirUsed, "diagnostic.log");
                    File.AppendAllText(fallback, content);
                }
                catch { /* 日志写入失败不影响主流程 */ }
            }
        }
    }

    public static void Write(string category, string message, Exception? ex = null)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{category}] {message}";
        if (ex != null)
            line += " | " + ex.Message;
        line += Environment.NewLine;
        AppendToLog(line);
    }

    /// <summary>写入完整异常信息（含堆栈），用于未处理异常、崩溃等，便于排查。</summary>
    public static void WriteException(string category, string message, Exception ex)
    {
        var block = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{category}] {message}{Environment.NewLine}{ex}{Environment.NewLine}---{Environment.NewLine}";
        AppendToLog(block);
    }

    /// <summary>返回当前使用的日志文件完整路径，用于错误提示中显示。</summary>
    public static string GetLogFilePath()
    {
        var dir = GetLogDir();
        return Path.Combine(dir, "diagnostic.log");
    }
}
