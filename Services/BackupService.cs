using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Windows;
using ApiCargo.Helpers;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

/// <summary>
/// 安全备份与还原：支持银行级 AES-256-GCM 加密、自动备份至指定资料夹、一键还原。
/// </summary>
public class BackupService
{
    private const string BackupMagic = "FLXB";
    private const byte BackupVersion = 1;
    private System.Timers.Timer? _autoBackupTimer;

    private readonly DatabaseService _database;
    private readonly SettingsService _settingsService;

    public BackupService(DatabaseService database, SettingsService settingsService)
    {
        _database = database;
        _settingsService = settingsService;
    }

    /// <summary>
    /// 获取用于备份的数据库文件路径。从连接字符串解析实际路径，并尝试多个候选位置。
    /// </summary>
    /// <param name="attemptedPaths">若未找到文件，传出所有尝试过的路径（用于错误提示）</param>
    private string? GetDbPathForBackup(out string attemptedPaths)
    {
        var tried = new List<string>();
        string Report(string path) => $"{path} (Exists: {File.Exists(path)})";

        // 0. 最可靠：从 SQLite PRAGMA database_list 获取实际文件路径
        var actualPath = _database.GetActualFilePath();
        if (!string.IsNullOrEmpty(actualPath))
        {
            tried.Add(Report(actualPath));
            if (File.Exists(actualPath))
            {
                attemptedPaths = string.Join("\n", tried);
                return actualPath;
            }
        }

        // 1. 从 ConnectionString 解析
        string? primary = null;
        try
        {
            var builder = new SqliteConnectionStringBuilder(_database.ConnectionString);
            primary = builder.DataSource?.Trim();
            if (!string.IsNullOrEmpty(primary))
                primary = Path.GetFullPath(primary);
        }
        catch { /* ignore */ }

        if (!string.IsNullOrEmpty(primary) && !tried.Any(t => t.StartsWith(primary, StringComparison.Ordinal)))
        {
            tried.Add(Report(primary));
            if (File.Exists(primary))
            {
                attemptedPaths = string.Join("\n", tried);
                return primary;
            }
        }

        // 2. DatabasePath
        var dbPath = _database.DatabasePath;
        if (!tried.Any(t => t.StartsWith(dbPath, StringComparison.Ordinal)))
        {
            tried.Add(Report(dbPath));
            if (File.Exists(dbPath))
            {
                attemptedPaths = string.Join("\n", tried);
                return dbPath;
            }
        }

        // 3. AppContext.BaseDirectory
        var baseDir = (AppContext.BaseDirectory ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.IsNullOrEmpty(baseDir))
        {
            var candidate = Path.GetFullPath(Path.Combine(baseDir, "airouter.db"));
            if (!tried.Any(t => t.StartsWith(candidate, StringComparison.Ordinal)))
            {
                tried.Add(Report(candidate));
                if (File.Exists(candidate))
                {
                    attemptedPaths = string.Join("\n", tried);
                    return candidate;
                }
            }
        }

        // 4. CurrentDirectory
        var cwd = Environment.CurrentDirectory;
        if (!string.IsNullOrEmpty(cwd))
        {
            var candidate = Path.GetFullPath(Path.Combine(cwd, "airouter.db"));
            if (!tried.Any(t => t.StartsWith(candidate, StringComparison.Ordinal)))
            {
                tried.Add(Report(candidate));
                if (File.Exists(candidate))
                {
                    attemptedPaths = string.Join("\n", tried);
                    return candidate;
                }
            }
        }

        // 5. AppData
        var appData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ApiCargo.Helpers.SecureFolderHelper.AppDataFolderName, "airouter.db");
        if (!tried.Any(t => t.StartsWith(appData, StringComparison.Ordinal)))
        {
            tried.Add(Report(appData));
            if (File.Exists(appData))
            {
                attemptedPaths = string.Join("\n", tried);
                return appData;
            }
        }

        attemptedPaths = string.Join("\n", tried);
        return null;
    }

    /// <summary>
    /// 取得预设备份资料夹。若有 D 盘则用 D:\MyBackup，否则用 C:\MyBackup（C 盘根目录下），避免「我的文档」被 OneDrive 占用。
    /// </summary>
    public static string GetDefaultBackupFolder()
    {
        const string preferredFolder = @"D:\MyBackup";
        const string fallbackFolder = @"C:\MyBackup";

        try
        {
            if (Directory.Exists(Path.GetPathRoot(preferredFolder) ?? ""))
            {
                if (!Directory.Exists(preferredFolder))
                    Directory.CreateDirectory(preferredFolder);
                return Path.GetFullPath(preferredFolder);
            }
        }
        catch { /* D 盘不可用或无法创建目录 */ }

        try
        {
            if (!Directory.Exists(fallbackFolder))
                Directory.CreateDirectory(fallbackFolder);
            return Path.GetFullPath(fallbackFolder);
        }
        catch
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "ApiCargo_Backups");
        }
    }

    /// <summary>
    /// 取得可用于写入的备份资料夹路径。支持自定义路径（含 U 盘，如 E:\、F:\MyBackup），
    /// 仅在路径为空、含非法字符或无法解析时才返回预设路径。
    /// </summary>
    private static string GetValidBackupFolder(string? configuredFolder)
    {
        var folder = (configuredFolder ?? "").Trim();
        if (string.IsNullOrEmpty(folder))
            return GetDefaultBackupFolder();
        if (folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return GetDefaultBackupFolder();
        // 仅输入磁盘代号时（如 E:）补上根目录，避免被解析成当前目录下的相对路径
        if (folder.Length == 2 && folder[1] == ':' && char.IsLetter(folder[0]))
            folder = folder + Path.DirectorySeparatorChar;
        try
        {
            var full = Path.GetFullPath(folder);
            if (string.IsNullOrEmpty(full)) return GetDefaultBackupFolder();
            return full;
        }
        catch
        {
            return GetDefaultBackupFolder();
        }
    }

    /// <summary>
    /// 建立加密备份到指定资料夹。使用 SQLite 在线备份确保一致性，再以 AES-256-GCM 加密并压缩。
    /// </summary>
    /// <param name="destFolder">目标文件夹，空则使用设置中的路径或预设</param>
    /// <param name="encrypted">是否加密（建议 true，银行级）</param>
    /// <returns>备份档完整路径；失败回传 null</returns>
    public string? CreateBackup(string? destFolder, bool encrypted = true) => CreateBackup(destFolder, encrypted, out _);

    /// <summary>
    /// 建立加密备份（重载，可传出未找到数据库时的查找路径用于提示）
    /// </summary>
    public string? CreateBackup(string? destFolder, bool encrypted, out string? dbPathAttempted)
    {
        dbPathAttempted = null;

        var folder = destFolder != null ? GetValidBackupFolder(destFolder) : GetValidBackupFolder(_settingsService.Load().BackupFolder);
        try
        {
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
        }
        catch
        {
            folder = GetDefaultBackupFolder();
            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);
        }

        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var fileName = encrypted
            ? $"ApiCargo_Backup_{timestamp}.enc"
            : $"ApiCargo_Backup_{timestamp}.db";
        var destPath = Path.Combine(folder, fileName);
        string? successPath = null;

        try
        {
            var tempDir = Path.Combine(folder, ".backup_temp");
            if (!Directory.Exists(tempDir))
                Directory.CreateDirectory(tempDir);
            var tempDbOnDisk = Path.Combine(tempDir, $"tmp_{Guid.NewGuid():N}.tmp");
            string? tempDbInSysTemp = null;

            try
            {
                using (var source = new SqliteConnection(_database.ConnectionString))
                {
                    source.Open();
                    using (var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = tempDbOnDisk }.ToString()))
                    {
                        dest.Open();
                        source.BackupDatabase(dest);
                        dest.Close();
                        dest.Dispose();
                    }
                }

                // 复制到系统临时目录后立即删除 D 盘上的临时文件，避免长期占用备份文件夹
                tempDbInSysTemp = Path.GetTempFileName();
                try
                {
                    File.Copy(tempDbOnDisk, tempDbInSysTemp, true);
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempDbOnDisk))
                            File.Delete(tempDbOnDisk);
                    }
                    catch { /* 忽略，尽量释放 D 盘占用 */ }
                }

                byte[]? dbBytes = null;
                for (var retry = 0; retry < 5; retry++)
                {
                    try
                    {
                        dbBytes = File.ReadAllBytes(tempDbInSysTemp);
                        break;
                    }
                    catch (IOException) when (retry < 4)
                    {
                        System.Threading.Thread.Sleep(80);
                    }
                }
                if (dbBytes == null)
                    throw new InvalidOperationException("无法读取备份临时文件，可能被占用。");

                if (encrypted)
                {
                    using var compressed = new MemoryStream();
                    using (var gzip = new GZipStream(compressed, CompressionLevel.SmallestSize))
                        gzip.Write(dbBytes, 0, dbBytes.Length);
                    var compressedBytes = compressed.ToArray();
                    var encryptedBytes = AesHelper.EncryptBytes(compressedBytes);
                    using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var magic = System.Text.Encoding.ASCII.GetBytes(BackupMagic);
                        fs.Write(magic, 0, magic.Length);
                        fs.WriteByte(BackupVersion);
                        fs.Write(encryptedBytes, 0, encryptedBytes.Length);
                    }
                }
                else
                {
                    File.Copy(tempDbInSysTemp, destPath, true);
                }
                successPath = destPath;

                // 仅产出 .enc，若同时间戳出现 .zip（非本程序格式）则删除，避免备份目录多出 zip 包
                try
                {
                    var sameStampZip = Path.Combine(folder, $"ApiCargo_Backup_{timestamp}.zip");
                    if (File.Exists(sameStampZip))
                        File.Delete(sameStampZip);
                }
                catch { /* 忽略 */ }
            }
            finally
            {
                try
                {
                    if (tempDbInSysTemp != null && File.Exists(tempDbInSysTemp))
                        File.Delete(tempDbInSysTemp);
                }
                catch { /* 不因清理失败影响结果 */ }
            }

            return successPath;
        }
        catch (Exception ex)
        {
            // 仅当从未写入成功时才删除目标文件，避免误删已备份成功的文件
            if (successPath == null && File.Exists(destPath))
                try { File.Delete(destPath); } catch { /* ignore */ }
            dbPathAttempted = "备份失败: " + ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 从备份档一键还原。支持 .enc（加密）与 .db（未加密）。写入待还原文件，重启应用后自动套用。
    /// </summary>
    public bool RestoreFromBackup(string backupFilePath, out string? errorMessage)
    {
        errorMessage = null;
        if (!File.Exists(backupFilePath))
        {
            errorMessage = "备份文件不存在。";
            return false;
        }

        var dbPath = _database.DatabasePath;
        var dir = Path.GetDirectoryName(dbPath)!;
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        // 不直接覆盖当前正在使用的 db，写入 .pending_restore，下次启动时再替换
        var pendingPath = dbPath + ".pending_restore";

        try
        {
            byte[] dbBytes;
            var header = new byte[5];
            using (var fs = new FileStream(backupFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < 5)
                {
                    errorMessage = "备份文件格式无效。";
                    return false;
                }
                fs.Read(header, 0, 5);
                var magic = System.Text.Encoding.ASCII.GetString(header, 0, 4);
                if (magic == BackupMagic && header[4] == BackupVersion)
                {
                    var encryptedLength = (int)(fs.Length - 5);
                    var encrypted = new byte[encryptedLength];
                    fs.Read(encrypted, 0, encryptedLength);
                    var decrypted = AesHelper.DecryptBytes(encrypted);
                    if (decrypted.Length == 0)
                    {
                        errorMessage = "解密失败，可能非本机备份或文件损坏。";
                        return false;
                    }
                    using var ms = new MemoryStream(decrypted);
                    using var gzip = new GZipStream(ms, CompressionMode.Decompress);
                    using var outMs = new MemoryStream();
                    gzip.CopyTo(outMs);
                    dbBytes = outMs.ToArray();
                }
                else
                {
                    // 未加密 .db：从头开始读取
                    fs.Position = 0;
                    using var ms = new MemoryStream();
                    fs.CopyTo(ms);
                    dbBytes = ms.ToArray();
                }
            }

            File.WriteAllBytes(pendingPath, dbBytes);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            if (File.Exists(pendingPath))
                try { File.Delete(pendingPath); } catch { }
            return false;
        }
    }

    /// <summary>
    /// 依设置启动或更新自动备份计划。
    /// </summary>
    public void RefreshAutoBackup()
    {
        _autoBackupTimer?.Stop();
        _autoBackupTimer?.Dispose();
        _autoBackupTimer = null;

        var s = _settingsService.Load();
        if (!s.AutoBackupEnabled || s.AutoBackupIntervalMinutes < 1)
            return;

        var intervalMs = Math.Clamp(s.AutoBackupIntervalMinutes, 1, 1440) * 60 * 1000;
        _autoBackupTimer = new System.Timers.Timer(intervalMs);
        _autoBackupTimer.Elapsed += (_, _) =>
        {
            try
            {
                var path = CreateBackup(null, encrypted: true);
                if (path != null) { }
            }
            catch (Exception ex)
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    System.Windows.MessageBox.Show(
                        $"自动备份失败：{ex.Message}",
                        "ApiCargo",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                });
            }
        };
        _autoBackupTimer.AutoReset = true;
        _autoBackupTimer.Start();
    }

    /// <summary>
    /// 停止自动备份。
    /// </summary>
    public void StopAutoBackup()
    {
        _autoBackupTimer?.Stop();
        _autoBackupTimer?.Dispose();
        _autoBackupTimer = null;
    }
}
