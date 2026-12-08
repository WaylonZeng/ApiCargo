using System.IO;

namespace ApiCargo.Services;

/// <summary>
/// 解析本机「工作区根目录」（例如含 .git 或项目文件），供相对路径产物与导出对齐。
/// </summary>
public static class WorkspacePathResolver
{
    public static string? FindRepositoryWorkspaceRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ApiCargo.csproj")) ||
                Directory.Exists(Path.Combine(current.FullName, ".git")))
                return current.FullName;

            current = current.Parent;
        }

        return null;
    }
}
