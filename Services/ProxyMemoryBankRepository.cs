using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ApiCargo.Services;

/// <summary>检索池中的一条记忆（含解压正文与可选向量）。</summary>
public sealed class MemoryBankPoolEntry
{
    public int PoolIndex { get; set; }
    public string Id { get; set; } = "";
    public string PlainText { get; set; } = "";
    public string CreatedAtIso { get; set; } = "";
    public string KeywordsRaw { get; set; } = "";
    public byte[]? EmbeddingBlob { get; set; }
}

/// <summary>
/// 代理记忆库持久化：按子 Key、客户端分区、日期分片存储 gzip 压缩片段。
/// </summary>
public sealed class ProxyMemoryBankRepository
{
    private readonly string _conn;

    public ProxyMemoryBankRepository(DatabaseService db) => _conn = db.ConnectionString;

    public int CountForDay(string subKeyId, string clientZone, string dateUtc)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "SELECT COUNT(1) FROM ProxyMemoryBankEntries WHERE SubKeyId = @s AND ClientZone = @z AND DateUtc = @d", c);
        cmd.Parameters.AddWithValue("@s", subKeyId);
        cmd.Parameters.AddWithValue("@z", clientZone);
        cmd.Parameters.AddWithValue("@d", dateUtc);
        var n = cmd.ExecuteScalar();
        return n is long l ? (int)l : Convert.ToInt32(n ?? 0);
    }

    public void PruneOlderThan(string subKeyId, string cutoffDateUtc)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "DELETE FROM ProxyMemoryBankEntries WHERE SubKeyId = @s AND DateUtc < @cut", c);
        cmd.Parameters.AddWithValue("@s", subKeyId);
        cmd.Parameters.AddWithValue("@cut", cutoffDateUtc);
        cmd.ExecuteNonQuery();
    }

    public void Insert(
        string id,
        string subKeyId,
        string clientZone,
        string dateUtc,
        string createdAtIso,
        string modelName,
        string traceId,
        byte[] payloadGzip,
        int inputChars,
        string keywordsRaw,
        byte[]? embeddingBlob)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            INSERT INTO ProxyMemoryBankEntries (Id, SubKeyId, ClientZone, DateUtc, CreatedAt, ModelName, TraceId, PayloadGzip, InputChars, KeywordsRaw, EmbeddingBlob)
            VALUES (@id, @sub, @zone, @date, @created, @model, @trace, @blob, @chars, @kw, @emb)", c);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@sub", subKeyId);
        cmd.Parameters.AddWithValue("@zone", clientZone);
        cmd.Parameters.AddWithValue("@date", dateUtc);
        cmd.Parameters.AddWithValue("@created", createdAtIso);
        cmd.Parameters.AddWithValue("@model", modelName ?? "");
        cmd.Parameters.AddWithValue("@trace", traceId ?? "");
        cmd.Parameters.AddWithValue("@blob", payloadGzip);
        cmd.Parameters.AddWithValue("@chars", inputChars);
        cmd.Parameters.AddWithValue("@kw", keywordsRaw ?? "");
        cmd.Parameters.AddWithValue("@emb", embeddingBlob is { Length: > 0 } ? embeddingBlob : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public void UpdateEmbeddingBlob(string id, byte[]? embeddingBlob)
    {
        if (string.IsNullOrWhiteSpace(id) || embeddingBlob == null || embeddingBlob.Length == 0) return;
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(
            "UPDATE ProxyMemoryBankEntries SET EmbeddingBlob = @e WHERE Id = @id", c);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@e", embeddingBlob);
        cmd.ExecuteNonQuery();
    }

    /// <summary>按时间倒序加载检索候选池（用于关键词/向量/混合排序）。</summary>
    public IReadOnlyList<MemoryBankPoolEntry> LoadRetrievalPool(string subKeyId, string clientZone, int poolSize, int maxCharsPerEntry)
    {
        var list = new List<MemoryBankPoolEntry>();
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand(@"
            SELECT Id, PayloadGzip, CreatedAt, KeywordsRaw, EmbeddingBlob FROM ProxyMemoryBankEntries
            WHERE SubKeyId = @s AND ClientZone = @z
            ORDER BY CreatedAt DESC
            LIMIT @lim", c);
        cmd.Parameters.AddWithValue("@s", subKeyId);
        cmd.Parameters.AddWithValue("@z", clientZone);
        cmd.Parameters.AddWithValue("@lim", Math.Clamp(poolSize, 1, 2000));
        using var r = cmd.ExecuteReader();
        var idx = 0;
        while (r.Read())
        {
            var id = r.GetString(0);
            if (r.IsDBNull(1)) continue;
            var gz = (byte[])r.GetValue(1);
            var text = DecompressToString(gz);
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (text.Length > maxCharsPerEntry)
                text = text[..maxCharsPerEntry] + "…";
            var kw = r.IsDBNull(3) ? "" : r.GetString(3);
            byte[]? emb = r.IsDBNull(4) ? null : (byte[])r.GetValue(4);
            list.Add(new MemoryBankPoolEntry
            {
                PoolIndex = idx++,
                Id = id,
                PlainText = text.Trim(),
                CreatedAtIso = r.FieldCount > 2 && !r.IsDBNull(2) ? r.GetString(2) : "",
                KeywordsRaw = kw,
                EmbeddingBlob = emb
            });
        }

        return list;
    }

    public int DeleteAll(string subKeyId)
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM ProxyMemoryBankEntries WHERE SubKeyId = @s", c);
        cmd.Parameters.AddWithValue("@s", subKeyId);
        return cmd.ExecuteNonQuery();
    }

    public int DeleteAllGlobal()
    {
        using var c = new SqliteConnection(_conn);
        c.Open();
        using var cmd = new SqliteCommand("DELETE FROM ProxyMemoryBankEntries", c);
        return cmd.ExecuteNonQuery();
    }

    private static string DecompressToString(byte[] gz)
    {
        try
        {
            using var ms = new MemoryStream(gz);
            using var zip = new GZipStream(ms, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            zip.CopyTo(outMs);
            return Encoding.UTF8.GetString(outMs.ToArray());
        }
        catch
        {
            return "";
        }
    }

    public static byte[] CompressUtf8(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var ms = new MemoryStream();
        using (var zip = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            zip.Write(bytes, 0, bytes.Length);
        }

        return ms.ToArray();
    }
}
