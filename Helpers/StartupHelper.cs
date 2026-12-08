using Microsoft.Win32;

namespace ApiCargo.Helpers;

/// <summary>
/// 开机自启：通过当前用户 Run 注册表项实现，无需管理员权限。
/// </summary>
public static class StartupHelper
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ApiCargo";

    public static void SetRunAtStartup(bool enable)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path)) return;
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null) return;
            if (enable)
                key.SetValue(ValueName, "\"" + path + "\"");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { /* 无权限或策略限制时静默跳过 */ }
    }
}
