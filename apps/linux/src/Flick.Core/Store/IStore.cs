namespace Flick;

/// <summary>Which data <see cref="IStore.Clear"/> removes.</summary>
internal enum ClearScope
{
    /// <summary>Frecency and prefix learning.</summary>
    Frecency,

    /// <summary>The natural-language cache.</summary>
    NlCache,

    /// <summary>Clipboard history (pinned rows included).</summary>
    Clipboard,

    /// <summary>Frecency, prefix learning, the NL cache, the rate cache and clipboard history (not secret metadata).</summary>
    All,
}

/// <summary>What <see cref="SqliteStore.Open"/> did to the file.</summary>
/// <param name="Reset">True when a corrupt, unreadable or newer-format file was moved aside and a fresh one created.</param>
internal sealed record OpenReport(bool Reset);

/// <summary>One frecency row. <paramref name="Score"/> is as of <paramref name="LastUsedMs"/>.</summary>
internal sealed record FrecencyRow(string ItemKey, string Kind, double Score, long Uses, long LastUsedMs);

/// <summary>One natural-language cache entry.</summary>
/// <param name="CacheKey">Hash of the normalised phrase and roots.</param>
/// <param name="Phrase">The phrase.</param>
/// <param name="ChosenPath">The chosen path.</param>
/// <param name="Engine">The engine that chose it.</param>
/// <param name="P">Its confidence, if any.</param>
internal sealed record NlCacheEntry(string CacheKey, string Phrase, string ChosenPath, string Engine, double? P);

/// <summary>One cached exchange rate.</summary>
/// <param name="Currency">Currency code.</param>
/// <param name="PerEur">Units per euro.</param>
/// <param name="RateDate">The ECB reference date.</param>
/// <param name="FetchedAt">Fetch time, Unix ms.</param>
internal sealed record RateRow(string Currency, double PerEur, string RateDate, long FetchedAt);

/// <summary>One clipboard history row.</summary>
/// <param name="Id">Row id.</param>
/// <param name="Text">Copied text.</param>
/// <param name="App">Source application (may be empty).</param>
/// <param name="Ts">Copy time, Unix ms.</param>
/// <param name="Pinned">Pinned rows survive pruning.</param>
internal sealed record ClipRow(long Id, string Text, string App, long Ts, bool Pinned);

/// <summary>
/// The store: frecency, prefix learning, the NL cache, exchange rates and clipboard history, in the same tables as the Windows app
/// (<c>crates/launcher-core/src/store.rs</c>). Writes are queued and applied by one writer, batched for up to two seconds
/// (write-behind), so reads see only committed data and can be up to two seconds stale; features keep their own in-memory frecency
/// and update it on launch. <see cref="Flush"/> waits for every queued write; <see cref="Shutdown"/> (or disposing) commits the last
/// batch. A write that fails never throws into the caller: it is counted (<see cref="ErrorCount"/>, <see cref="LastError"/>), and a
/// batch whose commit fails is rolled back and replayed rather than lost.
/// </summary>
internal interface IStore : IDisposable
{
    /// <summary>Number of write failures seen on the writer.</summary>
    long ErrorCount { get; }

    /// <summary>Message of the most recent write failure, if any. Never carries stored text.</summary>
    string? LastError { get; }

    /// <summary>Sets the frecency half-life in days (config <c>features.frecency.half_life_days</c>); at least 1.</summary>
    void SetHalfLifeDays(int days);

    /// <summary>Records a launch, and the prefix choice when <paramref name="prefix"/> is given. Returns false once the store is shut down.</summary>
    bool RecordLaunch(string itemKey, string kind, string? prefix, long tsMs);

    /// <summary>Records that <paramref name="prefix"/> led to <paramref name="itemKey"/>.</summary>
    bool RecordPrefixChoice(string prefix, string itemKey, long tsMs);

    /// <summary>
    /// Deletes data in <paramref name="scope"/>. Unlike other writes this commits immediately (it blocks like <see cref="Flush"/>) so a
    /// privacy clear is never lost to the write-behind window or a crash.
    /// </summary>
    void Clear(ClearScope scope);

    /// <summary>Inserts or refreshes an NL cache entry.</summary>
    bool NlCachePut(NlCacheEntry entry);

    /// <summary>Upserts exchange rates.</summary>
    bool RatesUpsert(IReadOnlyList<RateRow> rows);

    /// <summary>
    /// Records clipboard text. An identical stored text moves to newest instead of duplicating; unpinned rows beyond
    /// <paramref name="cap"/> (oldest first) are pruned in the same write. Text longer than <see cref="SqliteStore.ClipMaxChars"/>
    /// characters is skipped, not truncated.
    /// </summary>
    bool ClipPut(string text, string app, long ts, int cap);

    /// <summary>Deletes one clipboard history row.</summary>
    bool ClipDelete(long id);

    /// <summary>Deletes all clipboard history (pinned included). Commits immediately, like <see cref="Clear"/>.</summary>
    void ClipClear();

    /// <summary>Blocks until every queued write has been applied and committed (or has failed and been counted).</summary>
    void Flush();

    /// <summary>Stops the writer after draining the queue and committing it. Idempotent.</summary>
    void Shutdown();

    /// <summary>Every frecency row, for in-memory ranking.</summary>
    IReadOnlyList<FrecencyRow> LoadFrecency();

    /// <summary>The item most often chosen for <paramref name="prefix"/> (case-insensitive), if any.</summary>
    string? PrefixChoice(string prefix);

    /// <summary>The NL cache entry for <paramref name="cacheKey"/>, if any.</summary>
    NlCacheEntry? NlCacheGet(string cacheKey);

    /// <summary>The newest <paramref name="limit"/> clipboard rows, newest first (committed data only).</summary>
    IReadOnlyList<ClipRow> ClipList(int limit);

    /// <summary>Every cached exchange rate.</summary>
    IReadOnlyList<RateRow> RatesLoad();
}
