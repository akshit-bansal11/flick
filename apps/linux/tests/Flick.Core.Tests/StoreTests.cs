using Microsoft.Data.Sqlite;

namespace Flick;

public class StoreTests
{
    private const long Day = 86_400_000L;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static List<string> Texts(SqliteStore store, int count)
    {
        store.Flush();
        return [.. store.ClipList(count).Select(r => r.Text)];
    }

    private static void RawExecute(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private static object? RawScalar(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = new SqliteCommand(sql, connection);
        return command.ExecuteScalar();
    }

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Fact]
    public void ALaunchIsRecordedWithItsKindAndCount()
    {
        using var store = SqliteStore.OpenInMemory();

        store.RecordLaunch("app:a", "app", null, 1_000);
        store.RecordLaunch("app:a", "app", null, 1_000);
        store.Flush();

        var row = Assert.Single(store.LoadFrecency());
        Assert.Equal("app:a", row.ItemKey);
        Assert.Equal("app", row.Kind);
        Assert.Equal(2, row.Uses);
        Assert.Equal(2.0, row.Score, 9);
        Assert.Equal(1_000, row.LastUsedMs);
    }

    [Fact]
    public void ALaterLaunchAddsOneToTheDecayedScore()
    {
        using var store = SqliteStore.OpenInMemory();

        store.RecordLaunch("app:a", "app", null, 0);
        store.RecordLaunch("app:a", "app", null, 7 * Day);
        store.Flush();

        Assert.Equal(1.5, Assert.Single(store.LoadFrecency()).Score, 9);
    }

    [Fact]
    public void TheHalfLifeSettingChangesTheDecay()
    {
        using var store = SqliteStore.OpenInMemory();
        store.SetHalfLifeDays(14);

        store.RecordLaunch("app:a", "app", null, 0);
        store.RecordLaunch("app:a", "app", null, 14 * Day);
        store.Flush();

        Assert.Equal(1.5, Assert.Single(store.LoadFrecency()).Score, 9);
    }

    [Fact]
    public void ThePrefixChoiceIsTheMostUsedAndCaseInsensitive()
    {
        using var store = SqliteStore.OpenInMemory();

        store.RecordLaunch("app:one", "app", "Fi", 1);
        store.RecordLaunch("app:two", "app", "fi", 2);
        store.RecordLaunch("app:two", "app", "fi", 3);
        store.RecordPrefixChoice("FI", "app:three", 4);
        store.Flush();

        Assert.Equal("app:two", store.PrefixChoice("FI"));
        Assert.Equal("app:two", store.PrefixChoice("fi"));
        Assert.Null(store.PrefixChoice("zz"));
    }

    [Fact]
    public void ATieOnCountGoesToTheNewestChoice()
    {
        using var store = SqliteStore.OpenInMemory();

        store.RecordPrefixChoice("x", "old", 1);
        store.RecordPrefixChoice("x", "new", 2);
        store.Flush();

        Assert.Equal("new", store.PrefixChoice("x"));
    }

    [Fact]
    public void AFlushMakesQueuedWritesVisible()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RecordLaunch("app:a", "app", null, 1);

        store.Flush();

        Assert.Single(store.LoadFrecency());
    }

    [Fact]
    public void ClipboardTextIsDeduplicatedByMovingToNewest()
    {
        using var store = SqliteStore.OpenInMemory();

        store.ClipPut("a", "x", 1, 10);
        store.ClipPut("b", "x", 2, 10);
        store.ClipPut("a", "y", 3, 10);

        Assert.Equal(["a", "b"], Texts(store, 10));
        Assert.Equal("y", store.ClipList(1)[0].App);
    }

    [Fact]
    public void TheClipboardCapPrunesTheOldest()
    {
        using var store = SqliteStore.OpenInMemory();

        for (var i = 0; i < 5; i++)
        {
            store.ClipPut($"t{i}", string.Empty, i, 3);
        }

        Assert.Equal(["t4", "t3", "t2"], Texts(store, 10));
    }

    [Fact]
    public void PinnedClipboardRowsSurvivePruning()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        using (store)
        {
            store.ClipPut("pin", string.Empty, 1, 2);
            store.Flush();
            RawExecute(path, "UPDATE clip_history SET pinned = 1");
            for (var i = 2; i < 6; i++)
            {
                store.ClipPut($"t{i}", string.Empty, i, 2);
            }

            Assert.Equal(["t5", "t4", "pin"], Texts(store, 10));
            Assert.True(store.ClipList(10)[2].Pinned);
        }
    }

    [Fact]
    public void AClipboardRowCanBeDeleted()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("a", string.Empty, 1, 10);
        store.ClipPut("b", string.Empty, 2, 10);
        store.Flush();

        store.ClipDelete(store.ClipList(10)[0].Id);

        Assert.Equal(["a"], Texts(store, 10));
    }

    [Fact]
    public void ClearingTheClipboardLeavesFrecency()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("a", string.Empty, 1, 10);
        store.RecordLaunch("app:x", "app", null, 1);

        store.ClipClear();
        store.Flush();

        Assert.Empty(store.ClipList(10));
        Assert.Single(store.LoadFrecency());
    }

    [Fact]
    public void ClearAllWipesEverythingButSecretMetadata()
    {
        using var store = SqliteStore.OpenInMemory();
        store.ClipPut("a", string.Empty, 1, 10);
        store.RecordLaunch("app:x", "app", "x", 1);
        store.NlCachePut(new NlCacheEntry("k", "phrase", "/p", "laya", 0.9));
        store.RatesUpsert([new RateRow("USD", 1.1, "2026-12-04", 5)]);

        store.Clear(ClearScope.All);

        Assert.Empty(store.ClipList(10));
        Assert.Empty(store.LoadFrecency());
        Assert.Null(store.PrefixChoice("x"));
        Assert.Null(store.NlCacheGet("k"));
        Assert.Empty(store.RatesLoad());
    }

    [Fact]
    public void ClearFrecencyKeepsTheNlCache()
    {
        using var store = SqliteStore.OpenInMemory();
        store.RecordLaunch("app:x", "app", "x", 1);
        store.NlCachePut(new NlCacheEntry("k", "phrase", "/p", "laya", null));

        store.Clear(ClearScope.Frecency);

        Assert.Empty(store.LoadFrecency());
        Assert.Null(store.PrefixChoice("x"));
        Assert.NotNull(store.NlCacheGet("k"));
    }

    [Fact]
    public void AClearIsCommittedWhenItReturns()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        using (store)
        {
            store.RecordLaunch("app:x", "app", null, 1);
            store.Clear(ClearScope.Frecency);
        }

        var (again, _) = SqliteStore.Open(path);
        using (again)
        {
            Assert.Empty(again.LoadFrecency());
        }
    }

    [Fact]
    public void LongClipboardTextIsSkippedNotTruncated()
    {
        using var store = SqliteStore.OpenInMemory();

        Assert.False(store.ClipPut(new string('a', SqliteStore.ClipMaxChars + 1), string.Empty, 1, 10));
        Assert.True(store.ClipPut(new string('b', SqliteStore.ClipMaxChars), string.Empty, 2, 10));
        store.Flush();

        var row = Assert.Single(store.ClipList(10));
        Assert.Equal(SqliteStore.ClipMaxChars, row.Text.Length);
    }

    [Fact]
    public void TheLengthLimitCountsCodePoints()
    {
        using var store = SqliteStore.OpenInMemory();

        // 20,000 characters but 40,000 UTF-16 units: still allowed.
        Assert.True(store.ClipPut(string.Concat(Enumerable.Repeat("\U0001F600", SqliteStore.ClipMaxChars)), string.Empty, 1, 10));
    }

    [Fact]
    public void TheNlCacheCountsHitsAndKeepsAConfidenceOfNone()
    {
        using var store = SqliteStore.OpenInMemory();

        store.NlCachePut(new NlCacheEntry("k", "p1", "/a", "laya", null));
        store.NlCachePut(new NlCacheEntry("k", "p2", "/b", "kev", 0.75));
        store.Flush();

        var entry = store.NlCacheGet("k");
        Assert.Equal(new NlCacheEntry("k", "p2", "/b", "kev", 0.75), entry);
        Assert.Null(store.NlCacheGet("missing"));
    }

    [Fact]
    public void RatesAreUpserted()
    {
        using var store = SqliteStore.OpenInMemory();

        store.RatesUpsert([new RateRow("USD", 1.1, "2026-12-03", 1), new RateRow("INR", 90.0, "2026-12-03", 1)]);
        store.RatesUpsert([new RateRow("USD", 1.2, "2026-12-04", 2)]);
        store.Flush();

        var rates = store.RatesLoad().OrderBy(r => r.Currency, StringComparer.Ordinal).ToList();
        Assert.Equal(["INR", "USD"], rates.Select(r => r.Currency));
        Assert.Equal(new RateRow("USD", 1.2, "2026-12-04", 2), rates[1]);
    }

    [Fact]
    public void ShutdownCommitsTheLastBatchAndStopsWrites()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        store.RecordLaunch("app:a", "app", null, 1);
        store.ClipPut("kept", string.Empty, 1, 10);

        store.Shutdown();
        store.Shutdown();

        Assert.False(store.RecordLaunch("app:b", "app", null, 2));
        store.Flush();
        store.Dispose();

        // Opened at the epoch, so the prune at open (as in Rust) keeps a launch at ts 1.
        var (again, _) = SqliteStore.Open(path, new FixedTime(DateTimeOffset.UnixEpoch));
        using (again)
        {
            Assert.Equal(["app:a"], again.LoadFrecency().Select(r => r.ItemKey));
            Assert.Equal(["kept"], again.ClipList(10).Select(r => r.Text));
        }
    }

    [Fact]
    public void TheStoreIsPrivate()
    {
        using var temp = new TempFolder();
        var folder = temp.File("data");
        var path = Path.Combine(folder, "store.db");

        var (store, report) = SqliteStore.Open(path);
        using (store)
        {
            store.RecordLaunch("app:a", "app", null, 1);
            store.Flush();
        }

        Assert.False(report.Reset);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
    }

    [Fact]
    public void AFailedWriteIsCountedNotThrownAndLaterWritesStillWork()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        using (store)
        {
            RawExecute(path, "CREATE TRIGGER refuse BEFORE INSERT ON frecency BEGIN SELECT RAISE(ABORT, 'refused'); END;");

            Assert.True(store.RecordLaunch("app:a", "app", null, 1));
            store.Flush();

            Assert.Equal(1, store.ErrorCount);
            Assert.Contains("refused", store.LastError, StringComparison.Ordinal);
            Assert.Empty(store.LoadFrecency());

            RawExecute(path, "DROP TRIGGER refuse");
            store.RecordLaunch("app:b", "app", null, 2);
            store.ClipPut("still works", string.Empty, 1, 10);
            store.Flush();

            Assert.Equal(["app:b"], store.LoadFrecency().Select(r => r.ItemKey));
            Assert.Equal(["still works"], store.ClipList(10).Select(r => r.Text));
        }
    }

    [Fact]
    public void OneFailedMessageDoesNotLoseItsBatchMates()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (store, _) = SqliteStore.Open(path);
        using (store)
        {
            RawExecute(path, "CREATE TRIGGER refuse BEFORE INSERT ON nl_cache BEGIN SELECT RAISE(ABORT, 'refused'); END;");

            store.RecordLaunch("app:a", "app", null, 1);
            store.NlCachePut(new NlCacheEntry("k", "p", "/a", "laya", null));
            store.RecordLaunch("app:b", "app", null, 2);
            store.Flush();

            Assert.Equal(1, store.ErrorCount);
            Assert.Equal(["app:a", "app:b"], store.LoadFrecency().Select(r => r.ItemKey).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void OpeningPrunesStaleFrecencyAndKeepsTheRest()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var now = Now();
        var (first, _) = SqliteStore.Open(path);
        using (first)
        {
            first.RecordLaunch("app:old", "app", null, now - (100 * Day));
            first.RecordLaunch("app:recent", "app", null, now - Day);
            // Old, but used so often that its decayed score is still above the 0.05 bar.
            for (var i = 0; i < 2000; i++)
            {
                first.RecordLaunch("app:loved", "app", null, now - (100 * Day));
            }

            first.Flush();
        }

        var (second, _) = SqliteStore.Open(path);
        using (second)
        {
            Assert.Equal(["app:loved", "app:recent"], second.LoadFrecency().Select(r => r.ItemKey).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void OpeningTrimsTheNlCacheToTheNewestFiveHundred()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        var (first, _) = SqliteStore.Open(path, new FixedTime(DateTimeOffset.UtcNow));
        using (first)
        {
            for (var i = 0; i < 520; i++)
            {
                first.NlCachePut(new NlCacheEntry($"k{i}", "p", "/a", "laya", null));
            }

            first.Flush();
        }

        var (second, _) = SqliteStore.Open(path);
        using (second)
        {
            Assert.Equal(500, Enumerable.Range(0, 520).Count(i => second.NlCacheGet($"k{i}") is not null));
        }
    }

    [Fact]
    public void ACorruptFileIsMovedAsideAndReplaced()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        File.WriteAllText(path, "this is not a database, it is long enough to look like a file that was damaged");
        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

        var (store, report) = SqliteStore.Open(path, new FixedTime(now));
        using (store)
        {
            Assert.True(report.Reset);
            store.RecordLaunch("app:a", "app", null, 1);
            store.Flush();
            Assert.Single(store.LoadFrecency());
        }

        var moved = $"{path}.corrupt-{now.ToUnixTimeSeconds()}";
        Assert.True(File.Exists(moved));
        Assert.StartsWith("this is not a database", File.ReadAllText(moved), StringComparison.Ordinal);
    }

    [Fact]
    public void AFileOfAnotherSchemaVersionIsMovedAsideWithItsData()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        RawExecute(path, "CREATE TABLE keep (x TEXT); INSERT INTO keep VALUES ('precious'); PRAGMA user_version = 7;");

        var (store, report) = SqliteStore.Open(path);
        store.Dispose();

        Assert.True(report.Reset);
        var moved = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "store.db.corrupt-*"));
        Assert.Equal("precious", RawScalar(moved, "SELECT x FROM keep"));
    }

    [Fact]
    public void AnExistingStoreOfTheSameVersionKeepsItsRows()
    {
        using var temp = new TempFolder();
        var path = temp.File("store.db");
        RawExecute(path, "CREATE TABLE frecency (item_key TEXT PRIMARY KEY, kind TEXT NOT NULL, score REAL NOT NULL, uses INTEGER NOT NULL DEFAULT 1, last_used INTEGER NOT NULL); INSERT INTO frecency VALUES ('app:a', 'app', 2.0, 3, 10);");

        // Opened at the epoch, so the prune at open (as in Rust) keeps the row used at ts 10.
        var (store, report) = SqliteStore.Open(path, new FixedTime(DateTimeOffset.UnixEpoch));
        using (store)
        {
            Assert.False(report.Reset);
            Assert.Equal(new FrecencyRow("app:a", "app", 2.0, 3, 10), Assert.Single(store.LoadFrecency()));
            store.ClipPut("t", string.Empty, 1, 5);
            store.Flush();
            Assert.Single(store.ClipList(5));
        }
    }

    [Fact]
    public void ManyWritersAndAFlushLoseNothing()
    {
        using var store = SqliteStore.OpenInMemory();

        Parallel.For(0, 200, i => store.RecordLaunch($"app:{i}", "app", null, i));
        store.Flush();

        Assert.Equal(200, store.LoadFrecency().Count);
    }
}
