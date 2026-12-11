using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Flick;

/// <summary>
/// The SQLite-backed <see cref="IStore"/> (Microsoft.Data.Sqlite). One dedicated thread owns the write connection and applies queued
/// messages inside one open transaction that is committed at most two seconds after its first write; reads use a second, query-only
/// connection behind a lock. A file that is corrupt, unreadable or of another format is renamed to <c>&lt;name&gt;.corrupt-&lt;unix ts&gt;</c>
/// (kept, not deleted) and replaced. A commit that fails is rolled back and its messages replayed in the next transaction, up to three
/// times, so a busy or full disk does not silently drop history.
/// </summary>
internal sealed class SqliteStore : IStore, ISecretMeta
{
    /// <summary>Longest clipboard text (in characters) that is stored; longer text is skipped, not truncated.</summary>
    public const int ClipMaxChars = 20_000;

    private const int SchemaVersion = 1;
    private const string SetUserVersion = "PRAGMA user_version = 1;";
    private const int NlCacheMax = 500;
    private const double PruneScore = 0.05;
    private const long PruneAgeDays = 90;
    private const int MaxCommitAttempts = 3;
    private const int SqliteNotADatabase = 26;
    private const int SqliteCorrupt = 11;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS frecency (
          item_key TEXT PRIMARY KEY, kind TEXT NOT NULL, score REAL NOT NULL,
          uses INTEGER NOT NULL DEFAULT 1, last_used INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_frecency_last_used ON frecency(last_used);
        CREATE TABLE IF NOT EXISTS prefix_learning (
          prefix TEXT NOT NULL, item_key TEXT NOT NULL, count INTEGER NOT NULL DEFAULT 1,
          last_used INTEGER NOT NULL, PRIMARY KEY (prefix, item_key)) WITHOUT ROWID;
        CREATE INDEX IF NOT EXISTS idx_prefix_item ON prefix_learning(item_key);
        CREATE TABLE IF NOT EXISTS nl_cache (
          cache_key TEXT PRIMARY KEY, phrase TEXT NOT NULL, chosen_path TEXT NOT NULL,
          engine TEXT NOT NULL, p REAL, hits INTEGER NOT NULL DEFAULT 1,
          created_at INTEGER NOT NULL, last_hit INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS idx_nl_last_hit ON nl_cache(last_hit);
        CREATE TABLE IF NOT EXISTS rate_cache (
          currency TEXT PRIMARY KEY, per_eur REAL NOT NULL, rate_date TEXT NOT NULL,
          fetched_at INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS secret_meta (
          name TEXT PRIMARY KEY, host TEXT NOT NULL, added_at INTEGER NOT NULL, last_used INTEGER);
        CREATE TABLE IF NOT EXISTS clip_history (
          id INTEGER PRIMARY KEY, text TEXT NOT NULL, app TEXT NOT NULL, ts INTEGER NOT NULL,
          pinned INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX IF NOT EXISTS idx_clip_ts ON clip_history(ts);
        """;

    private static readonly TimeSpan WriteBehind = TimeSpan.FromSeconds(2);

    private static long memoryId;

    private readonly TimeProvider time;
    private readonly SqliteConnection writeConnection;
    private readonly SqliteConnection readConnection;
    private readonly BlockingCollection<WriteMessage> queue = new();
    private readonly Thread writer;
    private readonly Lock gate = new();
    private readonly Lock readGate = new();
    private readonly Lock errorGate = new();
    private bool closed;
    private bool disposed;
    private long errors;
    private string? lastError;
    private int halfLifeDays = Frecency.DefaultHalfLifeDays;

    private SqliteStore(SqliteConnection write, SqliteConnection read, TimeProvider time)
    {
        writeConnection = write;
        readConnection = read;
        this.time = time;
        try
        {
            Prune(write, Now(), halfLifeDays);
        }
        catch (SqliteException e)
        {
            RecordError(e);
        }

        writer = new Thread(Run) { IsBackground = true, Name = "flick-store" };
        writer.Start();
    }

    /// <inheritdoc />
    public long ErrorCount
    {
        get
        {
            lock (errorGate)
            {
                return errors;
            }
        }
    }

    /// <inheritdoc />
    public string? LastError
    {
        get
        {
            lock (errorGate)
            {
                return lastError;
            }
        }
    }

    /// <summary>
    /// Opens (or creates, 0600 in a 0700 folder) the store at <paramref name="path"/>. A corrupt or unreadable file is renamed to
    /// <c>&lt;name&gt;.corrupt-&lt;unix ts&gt;</c> and replaced; the report then says so. Throws <see cref="SqliteException"/> or
    /// <see cref="IOException"/> when the database cannot be opened at all (a locked file, a read-only folder): the caller runs without
    /// a store rather than with a wrong one.
    /// </summary>
    public static (SqliteStore Store, OpenReport Report) Open(string path, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        PrivateFile.EnsureFile(path);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        var reset = false;
        SqliteConnection write;
        try
        {
            write = InitWrite(connectionString);
        }
        catch (Exception e) when (e is InvalidDataException || (e is SqliteException s && IsCorrupt(s)))
        {
            MoveAside(path, time.GetUtcNow().ToUnixTimeSeconds());
            PrivateFile.EnsureFile(path);
            write = InitWrite(connectionString);
            reset = true;
        }

        var read = new SqliteConnection(connectionString);
        try
        {
            read.Open();
            Execute(read, "PRAGMA busy_timeout=5000;");
            Execute(read, "PRAGMA query_only=ON;");
        }
        catch (SqliteException)
        {
            read.Dispose();
            write.Dispose();
            throw;
        }

        return (new SqliteStore(write, read, time), new OpenReport(reset));
    }

    /// <summary>Opens a private in-memory store (tests).</summary>
    public static SqliteStore OpenInMemory(TimeProvider? time = null)
    {
        var name = "store_mem_" + Interlocked.Increment(ref memoryId).ToString(CultureInfo.InvariantCulture);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = name, Mode = SqliteOpenMode.Memory, Cache = SqliteCacheMode.Shared, Pooling = false }.ToString();
        var write = new SqliteConnection(connectionString);
        write.Open();
        Execute(write, Schema);
        Execute(write, SetUserVersion);
        var read = new SqliteConnection(connectionString);
        read.Open();
        Execute(read, "PRAGMA query_only=ON;");
        return new SqliteStore(write, read, time ?? TimeProvider.System);
    }

    /// <inheritdoc />
    public void SetHalfLifeDays(int days) => Volatile.Write(ref halfLifeDays, Math.Max(days, 1));

    /// <inheritdoc />
    public bool RecordLaunch(string itemKey, string kind, string? prefix, long tsMs) => Send(new RecordLaunchMessage(itemKey, kind, prefix, tsMs));

    /// <inheritdoc />
    public bool RecordPrefixChoice(string prefix, string itemKey, long tsMs) => Send(new PrefixChoiceMessage(prefix, itemKey, tsMs));

    /// <inheritdoc />
    public void Clear(ClearScope scope)
    {
        if (Send(new ClearMessage(scope)))
        {
            Flush();
        }
    }

    /// <inheritdoc />
    public bool NlCachePut(NlCacheEntry entry) => Send(new NlPutMessage(entry, Now()));

    /// <inheritdoc />
    public bool RatesUpsert(IReadOnlyList<RateRow> rows) => Send(new RatesMessage([.. rows]));

    /// <inheritdoc />
    public bool ClipPut(string text, string app, long ts, int cap) =>
        (text.Length <= ClipMaxChars || text.EnumerateRunes().Count() <= ClipMaxChars) && Send(new ClipPutMessage(text, app, ts, cap));

    /// <inheritdoc />
    public bool ClipDelete(long id) => Send(new ClipDeleteMessage(id));

    /// <inheritdoc />
    public void ClipClear() => Clear(ClearScope.Clipboard);

    /// <inheritdoc />
    public void Flush()
    {
        using var done = new ManualResetEventSlim();
        if (Send(new FlushMessage(done)))
        {
            done.Wait();
        }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        lock (gate)
        {
            if (!closed)
            {
                closed = true;
                queue.CompleteAdding();
            }
        }

        writer.Join();
    }

    /// <inheritdoc />
    public IReadOnlyList<FrecencyRow> LoadFrecency()
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT item_key, kind, score, uses, last_used FROM frecency", readConnection);
            using var reader = command.ExecuteReader();
            var rows = new List<FrecencyRow>();
            while (reader.Read())
            {
                rows.Add(new FrecencyRow(reader.GetString(0), reader.GetString(1), reader.GetDouble(2), reader.GetInt64(3), reader.GetInt64(4)));
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public string? PrefixChoice(string prefix)
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT item_key FROM prefix_learning WHERE prefix = $prefix ORDER BY count DESC, last_used DESC LIMIT 1", readConnection);
            command.Parameters.AddWithValue("$prefix", prefix.ToLowerInvariant());
            return command.ExecuteScalar() as string;
        }
    }

    /// <inheritdoc />
    public NlCacheEntry? NlCacheGet(string cacheKey)
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT cache_key, phrase, chosen_path, engine, p FROM nl_cache WHERE cache_key = $key", readConnection);
            command.Parameters.AddWithValue("$key", cacheKey);
            using var reader = command.ExecuteReader();
            return reader.Read()
                ? new NlCacheEntry(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetDouble(4))
                : null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<ClipRow> ClipList(int limit)
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT id, text, app, ts, pinned FROM clip_history ORDER BY ts DESC, id DESC LIMIT $limit", readConnection);
            command.Parameters.AddWithValue("$limit", limit);
            using var reader = command.ExecuteReader();
            var rows = new List<ClipRow>();
            while (reader.Read())
            {
                rows.Add(new ClipRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4) != 0));
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public void PutSecretMeta(SecretMetaRow row)
    {
        // Committed at once, like a clear: Settings reads the row back right after a key is saved.
        if (Send(new SecretMetaPutMessage(row)))
        {
            Flush();
        }
    }

    /// <inheritdoc />
    public void RemoveSecretMeta(string name)
    {
        if (Send(new SecretMetaRemoveMessage(name)))
        {
            Flush();
        }
    }

    /// <inheritdoc />
    public void TouchSecretMeta(string name, long lastUsed) => Send(new SecretMetaTouchMessage(name, lastUsed));

    /// <inheritdoc />
    public IReadOnlyList<SecretMetaRow> ListSecretMeta()
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT name, host, added_at, last_used FROM secret_meta ORDER BY name", readConnection);
            using var reader = command.ExecuteReader();
            var rows = new List<SecretMetaRow>();
            while (reader.Read())
            {
                rows.Add(new SecretMetaRow(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt64(3)));
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<RateRow> RatesLoad()
    {
        lock (readGate)
        {
            using var command = new SqliteCommand("SELECT currency, per_eur, rate_date, fetched_at FROM rate_cache", readConnection);
            using var reader = command.ExecuteReader();
            var rows = new List<RateRow>();
            while (reader.Read())
            {
                rows.Add(new RateRow(reader.GetString(0), reader.GetDouble(1), reader.GetString(2), reader.GetInt64(3)));
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Shutdown();
        queue.Dispose();
        readConnection.Dispose();
        writeConnection.Dispose();
    }

    private static bool IsCorrupt(SqliteException e) => e.SqliteErrorCode is SqliteNotADatabase or SqliteCorrupt;

    private static int Execute(SqliteConnection connection, string sql)
    {
        using var command = new SqliteCommand(sql, connection);
        return command.ExecuteNonQuery();
    }

    /// <summary>Opens the write connection, checks integrity and creates or verifies the schema. Throws <see cref="InvalidDataException"/> when the file must be replaced.</summary>
    private static SqliteConnection InitWrite(string connectionString)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();
            Execute(connection, "PRAGMA busy_timeout=5000;");
            using (var journal = new SqliteCommand("PRAGMA journal_mode=WAL", connection))
            {
                journal.ExecuteScalar();
            }

            Execute(connection, "PRAGMA synchronous=NORMAL;");
            using (var check = new SqliteCommand("PRAGMA quick_check", connection))
            {
                if (check.ExecuteScalar() as string != "ok")
                {
                    throw new InvalidDataException("store failed its integrity check");
                }
            }

            using (var version = new SqliteCommand("PRAGMA user_version", connection))
            {
                var found = Convert.ToInt64(version.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (found != 0 && found != SchemaVersion)
                {
                    throw new InvalidDataException("store has another schema version");
                }
            }

            Execute(connection, Schema);
            Execute(connection, SetUserVersion);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Renames the unusable file (and drops its stale journal files) so a new one can take its place. The old data stays on disk.</summary>
    private static void MoveAside(string path, long unixSeconds)
    {
        File.Move(path, $"{path}.corrupt-{unixSeconds.ToString(CultureInfo.InvariantCulture)}", overwrite: true);
        foreach (var extension in new[] { "-wal", "-shm" })
        {
            // Stale sidecars of the corrupt file must not attach to the new one.
            File.Delete(path + extension);
        }
    }

    /// <summary>Drops frecency rows unused for 90 days whose decayed score fell under 0.05, and trims the NL cache to its newest 500.</summary>
    private static void Prune(SqliteConnection connection, long now, int halfLife)
    {
        var cutoff = now - (PruneAgeDays * 86_400_000L);
        var stale = new List<string>();
        using (var select = new SqliteCommand("SELECT item_key, score, last_used FROM frecency WHERE last_used < $cutoff", connection))
        {
            select.Parameters.AddWithValue("$cutoff", cutoff);
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                if (Frecency.Decayed(reader.GetDouble(1), reader.GetInt64(2), now, halfLife) < PruneScore)
                {
                    stale.Add(reader.GetString(0));
                }
            }
        }

        foreach (var key in stale)
        {
            using var delete = new SqliteCommand("DELETE FROM frecency WHERE item_key = $key", connection);
            delete.Parameters.AddWithValue("$key", key);
            delete.ExecuteNonQuery();
        }

        using var trim = new SqliteCommand(
            "DELETE FROM nl_cache WHERE cache_key NOT IN (SELECT cache_key FROM nl_cache ORDER BY last_hit DESC LIMIT $max)",
            connection);
        trim.Parameters.AddWithValue("$max", NlCacheMax);
        trim.ExecuteNonQuery();
    }

    private long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

    private bool Send(WriteMessage message)
    {
        lock (gate)
        {
            if (closed)
            {
                return false;
            }

            queue.Add(message);
            return true;
        }
    }

    private void RecordError(Exception e)
    {
        lock (errorGate)
        {
            errors++;
            lastError = e.Message;
        }
    }

    /// <summary>The writer thread: write-behind with one open transaction, replay of a failed batch, drain on shutdown.</summary>
    private void Run()
    {
        // Messages applied inside the open transaction, kept until it commits so a failed commit can replay them.
        var applied = new List<WriteMessage>();
        long? openedAt = null;
        var attempts = 0;

        void Begin()
        {
            if (openedAt is not null)
            {
                return;
            }

            try
            {
                Execute(writeConnection, "BEGIN");
            }
            catch (SqliteException)
            {
                // No transaction: writes go straight to disk one by one, which is slower but loses nothing.
                return;
            }

            openedAt = Stopwatch.GetTimestamp();
            var replay = applied.ToArray();
            applied.Clear();
            foreach (var message in replay)
            {
                Apply(message);
            }
        }

        void Apply(WriteMessage message)
        {
            try
            {
                Handle(message);
                if (openedAt is not null)
                {
                    applied.Add(message);
                }
            }
            catch (SqliteException e)
            {
                RecordError(e);
            }
        }

        void Commit()
        {
            if (openedAt is null)
            {
                return;
            }

            openedAt = null;
            try
            {
                Execute(writeConnection, "COMMIT");
                applied.Clear();
                attempts = 0;
            }
            catch (SqliteException e)
            {
                RecordError(e);
                try
                {
                    Execute(writeConnection, "ROLLBACK");
                }
                catch (SqliteException)
                {
                    // Nothing open to roll back.
                }

                if (++attempts >= MaxCommitAttempts)
                {
                    applied.Clear();
                    attempts = 0;
                }
            }
        }

        while (true)
        {
            int wait;
            if (openedAt is { } start)
            {
                wait = (int)Math.Max(0, (WriteBehind - Stopwatch.GetElapsedTime(start)).TotalMilliseconds);
            }
            else
            {
                wait = applied.Count > 0 ? (int)WriteBehind.TotalMilliseconds : Timeout.Infinite;
            }

            if (!queue.TryTake(out var message, wait))
            {
                if (queue.IsCompleted)
                {
                    break;
                }

                if (openedAt is null)
                {
                    Begin();
                }

                Commit();
                continue;
            }

            if (message is FlushMessage flush)
            {
                Commit();
                flush.Done.Set();
                continue;
            }

            Begin();
            Apply(message);
        }

        // Last chance for a batch that has not committed yet.
        for (var i = 0; i < MaxCommitAttempts && (openedAt is not null || applied.Count > 0); i++)
        {
            Begin();
            Commit();
        }
    }

    private void Handle(WriteMessage message)
    {
        var halfLife = Volatile.Read(ref halfLifeDays);
        switch (message)
        {
            case RecordLaunchMessage m:
                RecordLaunchRow(m, halfLife);
                break;
            case PrefixChoiceMessage m:
                PrefixUpsert(m.Prefix, m.ItemKey, m.TsMs);
                break;
            case ClearMessage m:
                Execute(writeConnection, m.Scope switch
                {
                    ClearScope.Frecency => "DELETE FROM frecency; DELETE FROM prefix_learning;",
                    ClearScope.NlCache => "DELETE FROM nl_cache;",
                    ClearScope.Clipboard => "DELETE FROM clip_history;",
                    ClearScope.All => "DELETE FROM frecency; DELETE FROM prefix_learning; DELETE FROM nl_cache; DELETE FROM rate_cache; DELETE FROM clip_history;",
                    _ => throw new InvalidOperationException("unknown clear scope"),
                });
                break;
            case NlPutMessage m:
                using (var command = new SqliteCommand(
                    """
                    INSERT INTO nl_cache (cache_key, phrase, chosen_path, engine, p, hits, created_at, last_hit)
                    VALUES ($key, $phrase, $path, $engine, $p, 1, $ts, $ts)
                    ON CONFLICT(cache_key) DO UPDATE SET phrase = $phrase, chosen_path = $path, engine = $engine, p = $p,
                      hits = hits + 1, last_hit = $ts
                    """,
                    writeConnection))
                {
                    command.Parameters.AddWithValue("$key", m.Entry.CacheKey);
                    command.Parameters.AddWithValue("$phrase", m.Entry.Phrase);
                    command.Parameters.AddWithValue("$path", m.Entry.ChosenPath);
                    command.Parameters.AddWithValue("$engine", m.Entry.Engine);
                    command.Parameters.AddWithValue("$p", (object?)m.Entry.P ?? DBNull.Value);
                    command.Parameters.AddWithValue("$ts", m.Ts);
                    command.ExecuteNonQuery();
                }

                break;
            case RatesMessage m:
                foreach (var rate in m.Rows)
                {
                    using var command = new SqliteCommand(
                        "INSERT OR REPLACE INTO rate_cache (currency, per_eur, rate_date, fetched_at) VALUES ($currency, $perEur, $date, $fetched)",
                        writeConnection);
                    command.Parameters.AddWithValue("$currency", rate.Currency);
                    command.Parameters.AddWithValue("$perEur", rate.PerEur);
                    command.Parameters.AddWithValue("$date", rate.RateDate);
                    command.Parameters.AddWithValue("$fetched", rate.FetchedAt);
                    command.ExecuteNonQuery();
                }

                break;
            case ClipPutMessage m:
                ClipPutRow(m);
                break;
            case SecretMetaPutMessage m:
                using (var command = new SqliteCommand(
                    "INSERT OR REPLACE INTO secret_meta (name, host, added_at, last_used) VALUES ($name, $host, $added, $used)",
                    writeConnection))
                {
                    command.Parameters.AddWithValue("$name", m.Row.Name);
                    command.Parameters.AddWithValue("$host", m.Row.Host);
                    command.Parameters.AddWithValue("$added", m.Row.AddedAt);
                    command.Parameters.AddWithValue("$used", (object?)m.Row.LastUsed ?? DBNull.Value);
                    command.ExecuteNonQuery();
                }

                break;
            case SecretMetaRemoveMessage m:
                using (var command = new SqliteCommand("DELETE FROM secret_meta WHERE name = $name", writeConnection))
                {
                    command.Parameters.AddWithValue("$name", m.Name);
                    command.ExecuteNonQuery();
                }

                break;
            case SecretMetaTouchMessage m:
                using (var command = new SqliteCommand("UPDATE secret_meta SET last_used = $used WHERE name = $name", writeConnection))
                {
                    command.Parameters.AddWithValue("$used", m.LastUsed);
                    command.Parameters.AddWithValue("$name", m.Name);
                    command.ExecuteNonQuery();
                }

                break;
            case ClipDeleteMessage m:
                using (var command = new SqliteCommand("DELETE FROM clip_history WHERE id = $id", writeConnection))
                {
                    command.Parameters.AddWithValue("$id", m.Id);
                    command.ExecuteNonQuery();
                }

                break;
            default:
                throw new InvalidOperationException("unknown store message");
        }
    }

    private void RecordLaunchRow(RecordLaunchMessage m, int halfLife)
    {
        double? old = null;
        long oldLast = 0;
        using (var select = new SqliteCommand("SELECT score, last_used FROM frecency WHERE item_key = $key", writeConnection))
        {
            select.Parameters.AddWithValue("$key", m.ItemKey);
            using var reader = select.ExecuteReader();
            if (reader.Read())
            {
                old = reader.GetDouble(0);
                oldLast = reader.GetInt64(1);
            }
        }

        var score = Frecency.AfterLaunch(old, oldLast, m.TsMs, halfLife);
        using (var upsert = new SqliteCommand(
            """
            INSERT INTO frecency (item_key, kind, score, uses, last_used) VALUES ($key, $kind, $score, 1, $ts)
            ON CONFLICT(item_key) DO UPDATE SET kind = $kind, score = $score, uses = uses + 1, last_used = $ts
            """,
            writeConnection))
        {
            upsert.Parameters.AddWithValue("$key", m.ItemKey);
            upsert.Parameters.AddWithValue("$kind", m.Kind);
            upsert.Parameters.AddWithValue("$score", score);
            upsert.Parameters.AddWithValue("$ts", m.TsMs);
            upsert.ExecuteNonQuery();
        }

        if (m.Prefix is not null)
        {
            PrefixUpsert(m.Prefix, m.ItemKey, m.TsMs);
        }
    }

    private void PrefixUpsert(string prefix, string itemKey, long ts)
    {
        using var command = new SqliteCommand(
            """
            INSERT INTO prefix_learning (prefix, item_key, count, last_used) VALUES ($prefix, $key, 1, $ts)
            ON CONFLICT(prefix, item_key) DO UPDATE SET count = count + 1, last_used = $ts
            """,
            writeConnection);
        command.Parameters.AddWithValue("$prefix", prefix.ToLowerInvariant());
        command.Parameters.AddWithValue("$key", itemKey);
        command.Parameters.AddWithValue("$ts", ts);
        command.ExecuteNonQuery();
    }

    private void ClipPutRow(ClipPutMessage m)
    {
        int moved;
        using (var update = new SqliteCommand("UPDATE clip_history SET ts = $ts, app = $app WHERE text = $text", writeConnection))
        {
            update.Parameters.AddWithValue("$ts", m.Ts);
            update.Parameters.AddWithValue("$app", m.App);
            update.Parameters.AddWithValue("$text", m.Text);
            moved = update.ExecuteNonQuery();
        }

        if (moved == 0)
        {
            using var insert = new SqliteCommand("INSERT INTO clip_history (text, app, ts) VALUES ($text, $app, $ts)", writeConnection);
            insert.Parameters.AddWithValue("$text", m.Text);
            insert.Parameters.AddWithValue("$app", m.App);
            insert.Parameters.AddWithValue("$ts", m.Ts);
            insert.ExecuteNonQuery();
        }

        using var prune = new SqliteCommand(
            """
            DELETE FROM clip_history WHERE pinned = 0 AND id NOT IN
              (SELECT id FROM clip_history WHERE pinned = 0 ORDER BY ts DESC, id DESC LIMIT $cap)
            """,
            writeConnection);
        prune.Parameters.AddWithValue("$cap", m.Cap);
        prune.ExecuteNonQuery();
    }

    private abstract record WriteMessage;

    private sealed record RecordLaunchMessage(string ItemKey, string Kind, string? Prefix, long TsMs) : WriteMessage;

    private sealed record PrefixChoiceMessage(string Prefix, string ItemKey, long TsMs) : WriteMessage;

    private sealed record ClearMessage(ClearScope Scope) : WriteMessage;

    private sealed record NlPutMessage(NlCacheEntry Entry, long Ts) : WriteMessage;

    private sealed record RatesMessage(RateRow[] Rows) : WriteMessage;

    private sealed record ClipPutMessage(string Text, string App, long Ts, int Cap) : WriteMessage;

    private sealed record ClipDeleteMessage(long Id) : WriteMessage;

    private sealed record SecretMetaPutMessage(SecretMetaRow Row) : WriteMessage;

    private sealed record SecretMetaRemoveMessage(string Name) : WriteMessage;

    private sealed record SecretMetaTouchMessage(string Name, long LastUsed) : WriteMessage;

    private sealed record FlushMessage(ManualResetEventSlim Done) : WriteMessage;
}
