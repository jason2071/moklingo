using Microsoft.Data.Sqlite;
using MokLingo.Core.Text;

namespace MokLingo.Core.Translation;

/// <summary>
/// SQLite translation cache at %LOCALAPPDATA%\MokLingo\cache.db.
/// Key = provider base URL + model + source/target language + glossary hash + hash of the normalized source text.
/// Changing the provider, model, language or glossary entry misses the old entries automatically.
/// </summary>
public sealed class TranslationCache : IDisposable
{
    private readonly string _connectionString;
    private readonly object _gate = new();

    public TranslationCache(string dbPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(dbPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
        EnsureSchema();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void EnsureSchema()
    {
        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS translations (
                    provider TEXT NOT NULL,
                    model TEXT NOT NULL,
                    src_lang TEXT NOT NULL,
                    dst_lang TEXT NOT NULL,
                    glossary_hash TEXT NOT NULL,
                    source_hash TEXT NOT NULL,
                    source_text TEXT NOT NULL,
                    translation TEXT NOT NULL,
                    created_at INTEGER NOT NULL,
                    PRIMARY KEY (provider, model, src_lang, dst_lang, glossary_hash, source_hash)
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public string BuildScope(string baseUrl, string model, string srcLang, string dstLang, string glossaryHash) =>
        $"{baseUrl.Trim().TrimEnd('/')}|{model.Trim()}|{srcLang}|{dstLang}|{glossaryHash}";

    /// <summary>Looks up many source texts at once. Returns normalized-source-hash -> translation.</summary>
    public Dictionary<string, string> GetMany(string baseUrl, string model, string srcLang, string dstLang, string glossaryHash, IEnumerable<string> sourceTexts)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var hashes = sourceTexts.Select(SourceHash).Where(h => h.Length > 0).Distinct().ToList();
        if (hashes.Count == 0) return result;

        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            var names = new List<string>();
            for (int i = 0; i < hashes.Count; i++)
            {
                names.Add("@h" + i);
                cmd.Parameters.AddWithValue("@h" + i, hashes[i]);
            }
            cmd.Parameters.AddWithValue("@prov", baseUrl.Trim().TrimEnd('/'));
            cmd.Parameters.AddWithValue("@model", model.Trim());
            cmd.Parameters.AddWithValue("@src", srcLang);
            cmd.Parameters.AddWithValue("@dst", dstLang);
            cmd.Parameters.AddWithValue("@gh", glossaryHash);
            cmd.CommandText =
                $"SELECT source_hash, translation FROM translations WHERE provider=@prov AND model=@model AND src_lang=@src AND dst_lang=@dst AND glossary_hash=@gh AND source_hash IN ({string.Join(",", names)})";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);
        }
        return result;
    }

    public void PutMany(string baseUrl, string model, string srcLang, string dstLang, string glossaryHash, IEnumerable<(string Source, string Translation)> pairs)
    {
        var rows = pairs
            .Select(p => (Hash: SourceHash(p.Source), Source: TextNormalizer.Normalize(p.Source), Translation: p.Translation))
            .Where(r => r.Hash.Length > 0 && !string.IsNullOrWhiteSpace(r.Translation))
            .GroupBy(r => r.Hash)
            .Select(g => g.Last())
            .ToList();
        if (rows.Count == 0) return;

        lock (_gate)
        {
            using var conn = Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO translations (provider, model, src_lang, dst_lang, glossary_hash, source_hash, source_text, translation, created_at)
                VALUES (@prov, @model, @src, @dst, @gh, @hash, @text, @tr, @now)
                ON CONFLICT(provider, model, src_lang, dst_lang, glossary_hash, source_hash)
                DO UPDATE SET translation = excluded.translation, source_text = excluded.source_text, created_at = excluded.created_at;
                """;
            var pProv = cmd.Parameters.Add("@prov", SqliteType.Text);
            var pModel = cmd.Parameters.Add("@model", SqliteType.Text);
            var pSrc = cmd.Parameters.Add("@src", SqliteType.Text);
            var pDst = cmd.Parameters.Add("@dst", SqliteType.Text);
            var pGh = cmd.Parameters.Add("@gh", SqliteType.Text);
            var pHash = cmd.Parameters.Add("@hash", SqliteType.Text);
            var pText = cmd.Parameters.Add("@text", SqliteType.Text);
            var pTr = cmd.Parameters.Add("@tr", SqliteType.Text);
            var pNow = cmd.Parameters.Add("@now", SqliteType.Integer);
            pProv.Value = baseUrl.Trim().TrimEnd('/');
            pModel.Value = model.Trim();
            pSrc.Value = srcLang;
            pDst.Value = dstLang;
            pGh.Value = glossaryHash;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var r in rows)
            {
                pHash.Value = r.Hash;
                pText.Value = r.Source;
                pTr.Value = r.Translation;
                pNow.Value = now;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public int Count()
    {
        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM translations";
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    public int Clear()
    {
        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM translations";
            return cmd.ExecuteNonQuery();
        }
    }

    public int Prune(TimeSpan maxAge)
    {
        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM translations WHERE created_at < @cut";
            cmd.Parameters.AddWithValue("@cut", DateTimeOffset.UtcNow.Subtract(maxAge).ToUnixTimeSeconds());
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Hash of the OCR-noise-tolerant cache key (lower-case letters+digits only): "Settings." == "settings" == "Settings".</summary>
    public static string SourceHash(string sourceText)
    {
        var key = TextNormalizer.CacheKey(sourceText);
        return key.Length == 0 ? "" : TextNormalizer.Sha(key);
    }

    /// <summary>All cached translations for one scope (used by the service for fuzzy matching of OCR variants in memory).</summary>
    public List<(string SourceText, string Translation)> GetScope(string baseUrl, string model, string srcLang, string dstLang, string glossaryHash)
    {
        var list = new List<(string, string)>();
        lock (_gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT source_text, translation FROM translations WHERE provider=@prov AND model=@model AND src_lang=@src AND dst_lang=@dst AND glossary_hash=@gh";
            cmd.Parameters.AddWithValue("@prov", baseUrl.Trim().TrimEnd('/'));
            cmd.Parameters.AddWithValue("@model", model.Trim());
            cmd.Parameters.AddWithValue("@src", srcLang);
            cmd.Parameters.AddWithValue("@dst", dstLang);
            cmd.Parameters.AddWithValue("@gh", glossaryHash);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) list.Add((reader.GetString(0), reader.GetString(1)));
        }
        return list;
    }

    public void Dispose()
    {
        // Connections are opened per call; nothing pooled to dispose explicitly.
        SqliteConnection.ClearAllPools();
    }
}
