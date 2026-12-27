using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace ClipperZero.Core;

/// <summary>
/// All persistent data in one SQLite file. Members are safe to call from any thread;
/// <see cref="Changed"/> is raised on the calling thread.
/// </summary>
public sealed class ClipStore : IDisposable
{
    private const int SchemaVersion = 1;

    private const string ClipColumns =
        "id, content_type, substr(plain_text, 1, 500), source_app_name, created_at, is_pinned, thumbnail, is_secure, secure_label, expires_at";

    private const string ClipFilter =
        "(@search = '' OR cz_contains(plain_text, @search) OR cz_contains(secure_label, @search))";

    private readonly SqliteConnection _connection;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();

    private ClipStore(SqliteConnection connection, TimeProvider time)
    {
        _connection = connection;
        _time = time;
    }

    /// <summary>Raised after clips or snippets change.</summary>
    public event Action? Changed;

    // ---- Opening ----

    /// <summary>
    /// Opens the database. A file that cannot be used (corrupt, or written by a newer version) is renamed
    /// and a new one is started, so that the app never gets stuck on launch.
    /// </summary>
    public static ClipStore Open(string path, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        try
        {
            return OpenExisting(path, time);
        }
        catch (Exception error) when (error is UnsupportedSchemaException
            || error is SqliteException { SqliteErrorCode: 11 or 26 }) // SQLITE_CORRUPT, SQLITE_NOTADB
        {
            Trace.TraceError($"Database cannot be used, starting a new one: {error.Message}");
            File.Move(path, $"{path}.unusable-{time.GetUtcNow():yyyyMMdd-HHmmss}");
            File.Delete(path + "-journal");
            return OpenExisting(path, time);
        }
    }

    private static ClipStore OpenExisting(string path, TimeProvider time)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            connection.Open();
            connection.CreateFunction("cz_contains", (string? text, string query) => TextSearch.Contains(text, query), isDeterministic: true);
            var store = new ClipStore(connection, time);
            // secure_delete overwrites removed rows, so a secret does not stay in the file after it is encrypted or deleted.
            store.Execute("PRAGMA secure_delete = ON; PRAGMA journal_mode = TRUNCATE;");
            store.Migrate();
            return store;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version"));
        if (version > SchemaVersion) throw new UnsupportedSchemaException(version);
        if (version == SchemaVersion) return;

        using var transaction = _connection.BeginTransaction();
        Execute($"""
            CREATE TABLE clips (
                id TEXT PRIMARY KEY,
                content_type TEXT NOT NULL,
                content BLOB NOT NULL,
                plain_text TEXT,
                thumbnail BLOB,
                source_app_id TEXT,
                source_app_name TEXT,
                created_at INTEGER NOT NULL,
                is_pinned INTEGER NOT NULL DEFAULT 0,
                is_secure INTEGER NOT NULL DEFAULT 0,
                encrypted_content BLOB,
                encrypted_text BLOB,
                secure_label TEXT,
                expires_at INTEGER
            );
            CREATE INDEX clips_created_at ON clips (created_at DESC);

            CREATE TABLE snippets (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                value TEXT NOT NULL,
                encrypted_value BLOB,
                is_secure INTEGER NOT NULL DEFAULT 0,
                created_at INTEGER NOT NULL,
                sort_order INTEGER NOT NULL
            );

            CREATE TABLE excluded_apps (
                app_id TEXT PRIMARY KEY,
                name TEXT NOT NULL
            );
            PRAGMA user_version = {SchemaVersion};
            """);
        transaction.Commit();
    }

    public void Dispose() => _connection.Dispose();

    // ---- Clips ----

    /// <summary>Clips, newest first. An empty search returns everything.</summary>
    public IReadOnlyList<Clip> GetClips(string search = "", int limit = int.MaxValue) =>
        Query($"SELECT {ClipColumns} FROM clips WHERE {ClipFilter} ORDER BY created_at DESC, rowid DESC LIMIT @limit",
            ReadClip, ("@search", search), ("@limit", limit));

    public IReadOnlyList<Clip> GetPinnedClips() =>
        Query($"SELECT {ClipColumns} FROM clips WHERE is_pinned = 1 ORDER BY created_at DESC, rowid DESC", ReadClip);

    public int CountClips(string search = "") =>
        Convert.ToInt32(Scalar($"SELECT COUNT(*) FROM clips WHERE {ClipFilter}", ("@search", search)));

    /// <summary>The stored content, or null if the clip is gone or is secure.</summary>
    public ClipContent? GetClipContent(Guid id) =>
        Query("SELECT content_type, content, plain_text FROM clips WHERE id = @id AND is_secure = 0",
            row => new ClipContent(Enum.Parse<ClipContentType>(row.GetString(0)), row.GetFieldValue<byte[]>(1), GetStringOrNull(row, 2)),
            ("@id", Key(id))).FirstOrDefault();

    public (ClipContentType ContentType, byte[] Content, byte[]? Text)? GetEncryptedClip(Guid id) =>
        Query<(ClipContentType, byte[], byte[]?)?>(
            "SELECT content_type, encrypted_content, encrypted_text FROM clips WHERE id = @id AND is_secure = 1",
            row => (Enum.Parse<ClipContentType>(row.GetString(0)), row.GetFieldValue<byte[]>(1), GetBytesOrNull(row, 2)),
            ("@id", Key(id))).FirstOrDefault();

    public Guid AddClip(NewClip clip, SecureEnvelope? secure = null)
    {
        var id = Guid.NewGuid();
        Execute("""
            INSERT INTO clips (id, content_type, content, plain_text, thumbnail, source_app_id, source_app_name, created_at,
                               is_secure, encrypted_content, encrypted_text, secure_label, expires_at)
            VALUES (@id, @type, @content, @text, @thumbnail, @appId, @appName, @now,
                    @secure, @encryptedContent, @encryptedText, @label, @expires)
            """,
            ("@id", Key(id)),
            ("@type", clip.ContentType.ToString()),
            ("@content", secure is null ? clip.Content : []),
            ("@text", secure is null ? clip.PlainText : secure.MaskedPreview),
            ("@thumbnail", secure is null ? clip.Thumbnail : null),
            ("@appId", clip.SourceAppId),
            ("@appName", clip.SourceAppName),
            ("@now", Now()),
            ("@secure", secure is not null),
            ("@encryptedContent", secure?.EncryptedContent),
            ("@encryptedText", secure?.EncryptedText),
            ("@label", secure?.Label),
            ("@expires", secure?.ExpiresAt?.ToUnixTimeMilliseconds()));
        Changed?.Invoke();
        return id;
    }

    public Guid? FindClip(ClipContentType type, string plainText) =>
        Query("SELECT id FROM clips WHERE content_type = @type AND plain_text = @text AND is_secure = 0 LIMIT 1",
            row => (Guid?)Guid.Parse(row.GetString(0)), ("@type", type.ToString()), ("@text", plainText)).FirstOrDefault();

    /// <summary>Moves a clip to the top of the history.</summary>
    public bool TouchClip(Guid id) =>
        ExecuteAndNotify("UPDATE clips SET created_at = @now WHERE id = @id", ("@now", Now()), ("@id", Key(id)));

    public void SetPinned(Guid id, bool pinned) =>
        ExecuteAndNotify("UPDATE clips SET is_pinned = @pinned WHERE id = @id", ("@pinned", pinned), ("@id", Key(id)));

    public void DeleteClip(Guid id) => ExecuteAndNotify("DELETE FROM clips WHERE id = @id", ("@id", Key(id)));

    /// <summary>Removes everything except pinned clips.</summary>
    public void ClearHistory() => ExecuteAndNotify("DELETE FROM clips WHERE is_pinned = 0");

    /// <summary>Drops the oldest clips above the limit. Pinned and secure clips count towards it but are never dropped.</summary>
    public void EnforceHistoryLimit(int limit)
    {
        var excess = CountClips() - limit;
        if (excess <= 0) return;
        ExecuteAndNotify("""
            DELETE FROM clips WHERE id IN (
                SELECT id FROM clips WHERE is_pinned = 0 AND is_secure = 0 ORDER BY created_at, rowid LIMIT @excess)
            """, ("@excess", excess));
    }

    /// <summary>Removes secure clips whose time is up. A pinned clip stays for as long as it is pinned.</summary>
    public void DeleteExpiredClips() =>
        ExecuteAndNotify("DELETE FROM clips WHERE is_secure = 1 AND is_pinned = 0 AND expires_at < @now", ("@now", Now()));

    public void MakeClipSecure(Guid id, SecureEnvelope secure) =>
        ExecuteAndNotify("""
            UPDATE clips SET is_secure = 1, content = zeroblob(0), thumbnail = NULL, plain_text = @masked,
                encrypted_content = @content, encrypted_text = @text, secure_label = @label, expires_at = @expires
            WHERE id = @id
            """,
            ("@masked", secure.MaskedPreview), ("@content", secure.EncryptedContent), ("@text", secure.EncryptedText),
            ("@label", secure.Label), ("@expires", secure.ExpiresAt?.ToUnixTimeMilliseconds()), ("@id", Key(id)));

    public void MakeClipPlain(Guid id, byte[] content, string? plainText, byte[]? thumbnail) =>
        ExecuteAndNotify("""
            UPDATE clips SET is_secure = 0, content = @content, thumbnail = @thumbnail, plain_text = @text,
                encrypted_content = NULL, encrypted_text = NULL, secure_label = NULL, expires_at = NULL
            WHERE id = @id
            """,
            ("@content", content), ("@thumbnail", thumbnail), ("@text", plainText), ("@id", Key(id)));

    // ---- Snippets ----

    /// <summary>Snippets in the user's order. The value of a secure snippet is never searched.</summary>
    public IReadOnlyList<Snippet> GetSnippets(string search = "") =>
        Query("""
            SELECT id, name, value, created_at, sort_order, is_secure FROM snippets
            WHERE @search = '' OR cz_contains(name, @search) OR (is_secure = 0 AND cz_contains(value, @search))
            ORDER BY sort_order, created_at, id
            """,
            row => new Snippet
            {
                Id = Guid.Parse(row.GetString(0)),
                Name = row.GetString(1),
                Value = row.GetString(2),
                CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(3)),
                SortOrder = row.GetInt32(4),
                IsSecure = row.GetBoolean(5),
            },
            ("@search", search));

    public Guid AddSnippet(string name, string value)
    {
        var id = Guid.NewGuid();
        ExecuteAndNotify("""
            INSERT INTO snippets (id, name, value, created_at, sort_order)
            VALUES (@id, @name, @value, @now, (SELECT COALESCE(MAX(sort_order), -1) + 1 FROM snippets))
            """,
            ("@id", Key(id)), ("@name", name), ("@value", value), ("@now", Now()));
        return id;
    }

    public void RenameSnippet(Guid id, string name) =>
        ExecuteAndNotify("UPDATE snippets SET name = @name WHERE id = @id", ("@name", name), ("@id", Key(id)));

    /// <summary>Changes the text of a snippet. Does nothing for a secure snippet.</summary>
    public void SetSnippetValue(Guid id, string value) =>
        ExecuteAndNotify("UPDATE snippets SET value = @value WHERE id = @id AND is_secure = 0", ("@value", value), ("@id", Key(id)));

    public void DeleteSnippet(Guid id) => ExecuteAndNotify("DELETE FROM snippets WHERE id = @id", ("@id", Key(id)));

    public byte[]? GetEncryptedSnippet(Guid id) =>
        Query("SELECT encrypted_value FROM snippets WHERE id = @id AND is_secure = 1",
            row => row.GetFieldValue<byte[]>(0), ("@id", Key(id))).FirstOrDefault();

    public void MakeSnippetSecure(Guid id, byte[] encryptedValue) =>
        ExecuteAndNotify("UPDATE snippets SET is_secure = 1, value = '', encrypted_value = @value WHERE id = @id",
            ("@value", encryptedValue), ("@id", Key(id)));

    public void MakeSnippetPlain(Guid id, string value) =>
        ExecuteAndNotify("UPDATE snippets SET is_secure = 0, value = @value, encrypted_value = NULL WHERE id = @id",
            ("@value", value), ("@id", Key(id)));

    /// <summary>Puts a snippet first, as happens after it is used.</summary>
    public void PromoteSnippet(Guid id) => Reorder(id, _ => 0);

    /// <summary>Moves a snippet up (negative) or down (positive) in the list.</summary>
    public void MoveSnippet(Guid id, int offset) => Reorder(id, index => index + offset);

    private void Reorder(Guid id, Func<int, int> newIndex)
    {
        lock (_lock)
        {
            var ids = GetSnippets().Select(snippet => snippet.Id).ToList();
            var from = ids.IndexOf(id);
            if (from < 0) return;
            var to = Math.Clamp(newIndex(from), 0, ids.Count - 1);
            ids.RemoveAt(from);
            ids.Insert(to, id);

            using var transaction = _connection.BeginTransaction();
            for (var index = 0; index < ids.Count; index++)
            {
                Execute("UPDATE snippets SET sort_order = @order WHERE id = @id AND sort_order <> @order",
                    ("@order", index), ("@id", Key(ids[index])));
            }
            transaction.Commit();
        }
        Changed?.Invoke();
    }

    // ---- Excluded apps ----

    public IReadOnlyList<ExcludedApp> GetExcludedApps() =>
        Query("SELECT app_id, name FROM excluded_apps ORDER BY name COLLATE NOCASE",
            row => new ExcludedApp(row.GetString(0), row.GetString(1)));

    public void AddExcludedApp(string appId, string name) =>
        Execute("INSERT OR REPLACE INTO excluded_apps (app_id, name) VALUES (@id, @name)",
            ("@id", appId.ToLowerInvariant()), ("@name", name));

    public void RemoveExcludedApp(string appId) =>
        Execute("DELETE FROM excluded_apps WHERE app_id = @id", ("@id", appId.ToLowerInvariant()));

    public bool IsExcluded(string appId) =>
        Scalar("SELECT 1 FROM excluded_apps WHERE app_id = @id", ("@id", appId.ToLowerInvariant())) is not null;

    // ---- Helpers ----

    private static Clip ReadClip(SqliteDataReader row) => new()
    {
        Id = Guid.Parse(row.GetString(0)),
        ContentType = Enum.Parse<ClipContentType>(row.GetString(1)),
        PreviewText = GetStringOrNull(row, 2),
        SourceAppName = GetStringOrNull(row, 3),
        CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(4)),
        IsPinned = row.GetBoolean(5),
        Thumbnail = GetBytesOrNull(row, 6),
        IsSecure = row.GetBoolean(7),
        SecureLabel = GetStringOrNull(row, 8),
        ExpiresAt = row.IsDBNull(9) ? null : DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(9)),
    };

    private static string? GetStringOrNull(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);

    private static byte[]? GetBytesOrNull(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetFieldValue<byte[]>(column);

    private static string Key(Guid id) => id.ToString("D");

    private long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private bool ExecuteAndNotify(string sql, params (string Name, object? Value)[] parameters)
    {
        if (Execute(sql, parameters) == 0) return false;
        Changed?.Invoke();
        return true;
    }

    private int Execute(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_lock)
        {
            using var command = CreateCommand(sql, parameters);
            return command.ExecuteNonQuery();
        }
    }

    private object? Scalar(string sql, params (string Name, object? Value)[] parameters)
    {
        lock (_lock)
        {
            using var command = CreateCommand(sql, parameters);
            return command.ExecuteScalar();
        }
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] parameters)
    {
        lock (_lock)
        {
            using var command = CreateCommand(sql, parameters);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(read(reader));
            return rows;
        }
    }

    private SqliteCommand CreateCommand(string sql, (string Name, object? Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private sealed class UnsupportedSchemaException(int version)
        : Exception($"The database has schema version {version}, which is newer than this app supports.");
}
