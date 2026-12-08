using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ApiCargo.Helpers;

/// <summary>
/// Restricts local files and folders to the current Windows user, and handles
/// legacy AppData migration when the product name changes.
/// </summary>
public static class SecureFolderHelper
{
    /// <summary>
    /// Limits a path so only the current Windows user can access it.
    /// Quietly skips on non-Windows systems or when permissions cannot be changed.
    /// </summary>
    public static void RestrictToCurrentUser(string path, bool isDirectory)
    {
        if (string.IsNullOrEmpty(path))
            return;

        try
        {
            if (!OperatingSystem.IsWindows())
                return;

            var identity = WindowsIdentity.GetCurrent();
            if (identity?.User == null)
                return;

            if (isDirectory)
            {
                if (!Directory.Exists(path))
                    return;

                var di = new DirectoryInfo(path);
                var sec = di.GetAccessControl(AccessControlSections.Access);
                sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                foreach (FileSystemAccessRule? rule in sec.GetAccessRules(true, true, typeof(NTAccount)))
                {
                    if (rule != null)
                        sec.RemoveAccessRule(rule);
                }

                sec.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                di.SetAccessControl(sec);
            }
            else
            {
                if (!File.Exists(path))
                    return;

                var fi = new FileInfo(path);
                var sec = fi.GetAccessControl(AccessControlSections.Access);
                sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                foreach (FileSystemAccessRule? rule in sec.GetAccessRules(true, true, typeof(NTAccount)))
                {
                    if (rule != null)
                        sec.RemoveAccessRule(rule);
                }

                sec.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                fi.SetAccessControl(sec);
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    /// <summary>
    /// Canonical AppData folder for current versions.
    /// </summary>
    public const string AppDataFolderName = "ApiCargo";

    /// <summary>
    /// Merges legacy AppData folders into the current ApiCargo folder.
    /// Existing files in the new folder are preserved.
    /// </summary>
    public static void MigrateLegacyAppDataToApiCargo()
    {
        try
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var targetDir = Path.Combine(baseDir, AppDataFolderName);
            Directory.CreateDirectory(targetDir);

            foreach (var legacyDir in GetLegacyAppDataDirectories(baseDir))
            {
                if (!Directory.Exists(legacyDir))
                    continue;

                foreach (var sourceFile in Directory.EnumerateFiles(legacyDir, "*", SearchOption.AllDirectories))
                {
                    var relativePath = Path.GetRelativePath(legacyDir, sourceFile);
                    var destFile = Path.Combine(targetDir, relativePath);
                    var destDir = Path.GetDirectoryName(destFile);

                    if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        Directory.CreateDirectory(destDir);

                    if (!File.Exists(destFile))
                        File.Copy(sourceFile, destFile);
                }
            }
        }
        catch
        {
            // Best effort only.
        }
    }

    private static IEnumerable<string> GetLegacyAppDataDirectories(string baseDir)
    {
        foreach (var name in new[] { "Fluxel", "ApiCargo" })
        {
            var path = Path.Combine(baseDir, name);
            if (!string.Equals(path, Path.Combine(baseDir, AppDataFolderName), StringComparison.OrdinalIgnoreCase))
                yield return path;
        }
    }

    /// <summary>
    /// Ensures the AppData folder exists and is locked down to the current user.
    /// </summary>
    public static void EnsureAppDataFolderRestricted()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppDataFolderName);

            if (Directory.Exists(dir))
            {
                RestrictToCurrentUser(dir, isDirectory: true);
                return;
            }

            if (OperatingSystem.IsWindows())
            {
                var identity = WindowsIdentity.GetCurrent();
                if (identity?.User != null)
                {
                    var security = new DirectorySecurity();
                    security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                    security.AddAccessRule(new FileSystemAccessRule(
                        identity.User,
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));

                    Directory.CreateDirectory(dir);
                    new DirectoryInfo(dir).SetAccessControl(security);
                    return;
                }
            }

            Directory.CreateDirectory(dir);
            RestrictToCurrentUser(dir, isDirectory: true);
        }
        catch
        {
            // Best effort only.
        }
    }
}
