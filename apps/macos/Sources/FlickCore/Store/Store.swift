import Foundation

/// Which data `Store.clear` removes.
public enum ClearScope: Sendable {
    /// Frecency and prefix learning.
    case frecency
    /// The natural-language cache.
    case nlCache
    /// Clipboard history, pinned rows included.
    case clipboard
    /// Frecency, prefix learning, the NL cache, the rate cache and clipboard history (not secret metadata).
    case all
}

/// One clipboard history row.
public struct ClipRow: Equatable, Sendable {
    /// Row id.
    public var id: Int64
    /// Copied text.
    public var text: String
    /// Name of the app it was copied in (may be empty).
    public var app: String
    /// Copy time, Unix ms.
    public var ts: Int64
    /// Pinned rows survive pruning.
    public var pinned: Bool

    /// A row with these values.
    public init(id: Int64, text: String, app: String, ts: Int64, pinned: Bool = false) {
        self.id = id
        self.text = text
        self.app = app
        self.ts = ts
        self.pinned = pinned
    }
}

/// One frecency row. `score` is as of `lastUsedMs`.
public struct FrecencyRow: Equatable, Sendable {
    /// Item key such as `app:<bundle id>`.
    public let itemKey: String
    /// Item kind.
    public let kind: String
    /// Score as of `lastUsedMs`.
    public let score: Double
    /// Number of launches.
    public let uses: Int64
    /// Last launch, Unix ms.
    public let lastUsedMs: Int64
}

/// One natural-language cache entry.
public struct NlCacheEntry: Equatable, Sendable {
    /// Hash of the normalised phrase and roots.
    public var cacheKey: String
    /// The phrase.
    public var phrase: String
    /// The chosen path.
    public var chosenPath: String
    /// The engine that chose it.
    public var engine: String
    /// Confidence, if any.
    public var p: Double?

    /// An entry with these values.
    public init(cacheKey: String, phrase: String, chosenPath: String, engine: String, p: Double?) {
        self.cacheKey = cacheKey
        self.phrase = phrase
        self.chosenPath = chosenPath
        self.engine = engine
        self.p = p
    }
}

/// One cached exchange rate.
public struct RateRow: Equatable, Sendable {
    /// Currency code.
    public var currency: String
    /// Units per euro.
    public var perEur: Double
    /// ECB reference date.
    public var rateDate: String
    /// Fetch time, Unix ms.
    public var fetchedAt: Int64

    /// A rate with these values.
    public init(currency: String, perEur: Double, rateDate: String, fetchedAt: Int64) {
        self.currency = currency
        self.perEur = perEur
        self.rateDate = rateDate
        self.fetchedAt = fetchedAt
    }
}

/// Result of `Store.open`.
public struct OpenReport: Equatable, Sendable {
    /// True when a corrupt or unreadable file was moved aside and a fresh one created.
    public let reset: Bool
}

/// Why the store could not be used.
public enum StoreError: Error, Equatable, CustomStringConvertible {
    /// The store was shut down.
    case closed
    /// SQLite refused; the text is its own message.
    case sqlite(String)
    /// A corrupt file could not be moved aside.
    case moveAside(String)

    /// The message.
    public var description: String {
        switch self {
        case .closed: return "the store is closed"
        case .sqlite(let message): return message
        case .moveAside(let message): return "could not move the damaged store aside: \(message)"
        }
    }
}

/// The SQLite store at `~/Library/Application Support/Flick/store.db`: frecency, prefix learning, the NL cache, the
/// rate cache and clipboard history, with the same tables as the Windows app (`crates/launcher-core/src/store.rs`).
///
/// One serial queue owns the connection. Writes are batched: the first write opens a transaction that is
/// committed at most `writeBehind` later (2 s), so a launch costs no disk sync on the keystroke path. A crash
/// loses at most that window; `flush`, `clear` and `shutdown` commit at once. Reads run on the same queue after the
/// writes queued before them, so they see those writes. Call `shutdown` on app exit.
public final class Store: @unchecked Sendable {
    static let schemaVersion: Int64 = 1
    static let pruneScore = 0.05
    static let pruneAgeDays: Int64 = 90
    static let nlCacheMax: Int64 = 500
    static let defaultHalfLifeDays = 7
    private static let dayMs: Int64 = 86_400_000

    private static let schema = """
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
        """
    /// Longest clipboard text, in Unicode scalars, that is stored; longer text is skipped, not truncated.
    public static let clipMaxChars = 20_000

    private let queue = DispatchQueue(label: "dev.akshitbansal.flick.store")
    private let writeBehind: TimeInterval
    private let clock: @Sendable () -> Int64
    private var database: SqliteDatabase?
    private var inTransaction = false
    private var commitItem: DispatchWorkItem?
    private var halfLifeDays = Store.defaultHalfLifeDays
    private var failures = 0
    private var latestFailure: String?

    /// The time now, Unix ms.
    public static func systemNowMs() -> Int64 {
        Int64(Date().timeIntervalSince1970 * 1000)
    }

    private init(
        _ database: SqliteDatabase, writeBehind: TimeInterval, clock: @escaping @Sendable () -> Int64
    ) {
        self.database = database
        self.writeBehind = writeBehind
        self.clock = clock
        queue.sync { prune(now: clock()) }
    }

    deinit {
        if inTransaction, let database {
            try? database.execute("COMMIT")
        }
        database?.close()
    }

    // MARK: opening

    private enum OpenFailure: Error {
        case reset
    }

    /// Opens (creating when missing) the store at `url`. A corrupt or unreadable file is renamed to
    /// `<name>.corrupt-<unix seconds>` and replaced; the report then has `reset` set.
    public static func open(
        at url: URL, writeBehind: TimeInterval = 2, clock: @escaping @Sendable () -> Int64 = { Store.systemNowMs() },
        fileManager: FileManager = .default
    ) throws -> (store: Store, report: OpenReport) {
        try fileManager.createDirectory(
            at: url.deletingLastPathComponent(), withIntermediateDirectories: true,
            attributes: [.posixPermissions: 0o700])
        var reset = false
        let database: SqliteDatabase
        do {
            database = try initialise(path: url.path)
        } catch let error as SqliteError where error.isCorrupt {
            reset = true
            database = try replaceDamaged(url, now: clock(), fileManager: fileManager)
        } catch OpenFailure.reset {
            reset = true
            database = try replaceDamaged(url, now: clock(), fileManager: fileManager)
        } catch let error as SqliteError {
            throw StoreError.sqlite(error.description)
        }
        let store = Store(database, writeBehind: writeBehind, clock: clock)
        return (store, OpenReport(reset: reset))
    }

    /// A private in-memory store, for tests.
    public static func openInMemory(
        writeBehind: TimeInterval = 2, clock: @escaping @Sendable () -> Int64 = { Store.systemNowMs() }
    ) throws -> Store {
        do {
            return Store(try initialise(path: ":memory:"), writeBehind: writeBehind, clock: clock)
        } catch let error as SqliteError {
            throw StoreError.sqlite(error.description)
        }
    }

    private static func initialise(path: String) throws -> SqliteDatabase {
        let database = try SqliteDatabase(path: path)
        do {
            if path != ":memory:" {
                try database.execute("PRAGMA journal_mode=WAL;")
            }
            try database.execute("PRAGMA synchronous=NORMAL;")
            let check = try database.query("PRAGMA quick_check") { $0.text(0) }
            if check.first != "ok" {
                throw OpenFailure.reset
            }
            let version = try database.query("PRAGMA user_version") { $0.integer(0) }.first ?? 0
            if version != 0 && version != schemaVersion {
                throw OpenFailure.reset
            }
            try database.execute(schema)
            try database.execute("PRAGMA user_version = \(schemaVersion);")
        } catch {
            database.close()
            throw error
        }
        return database
    }

    private static func replaceDamaged(_ url: URL, now: Int64, fileManager: FileManager) throws -> SqliteDatabase {
        let aside = url.deletingLastPathComponent()
            .appendingPathComponent("\(url.lastPathComponent).corrupt-\(now / 1000)")
        do {
            try fileManager.moveItem(at: url, to: aside)
        } catch {
            throw StoreError.moveAside(error.localizedDescription)
        }
        for suffix in ["-wal", "-shm"] {
            // Stale sidecars of the damaged file must not attach to the new one.
            try? fileManager.removeItem(atPath: url.path + suffix)
        }
        do {
            return try initialise(path: url.path)
        } catch let error as SqliteError {
            throw StoreError.sqlite(error.description)
        }
    }

    // MARK: writes

    /// Sets the frecency half-life in days (config `frecency.half_life_days`); at least 1.
    public func setHalfLifeDays(_ days: Int) {
        queue.async { self.halfLifeDays = max(days, 1) }
    }

    /// Records a launch, and the prefix choice when `prefix` is given.
    public func recordLaunch(itemKey: String, kind: String, prefix: String?, atMs: Int64) {
        write { database, halfLife in
            let old = try database.query(
                "SELECT score, last_used FROM frecency WHERE item_key = ?1", [.text(itemKey)]
            ) { ($0.real(0), $0.integer(1)) }.first
            var score = 1.0
            if let old {
                score += Frecency.decayed(old.0, last: old.1, now: atMs, halfLifeDays: Double(halfLife))
            }
            try database.run(
                """
                INSERT INTO frecency (item_key, kind, score, uses, last_used) VALUES (?1, ?2, ?3, 1, ?4)
                ON CONFLICT(item_key) DO UPDATE SET kind = ?2, score = ?3, uses = uses + 1, last_used = ?4
                """, [.text(itemKey), .text(kind), .real(score), .integer(atMs)])
            if let prefix {
                try Store.upsertPrefix(database, prefix, itemKey, atMs)
            }
        }
    }

    /// Records that `prefix` led to `itemKey`.
    public func recordPrefixChoice(prefix: String, itemKey: String, atMs: Int64) {
        write { database, _ in try Store.upsertPrefix(database, prefix, itemKey, atMs) }
    }

    /// Deletes data in `scope`. Unlike other writes this commits at once, so a privacy clear is never lost to the
    /// write-behind window or a crash.
    public func clear(_ scope: ClearScope) {
        write { database, _ in
            switch scope {
            case .frecency:
                try database.execute("DELETE FROM frecency; DELETE FROM prefix_learning;")
            case .nlCache:
                try database.execute("DELETE FROM nl_cache;")
            case .clipboard:
                try database.execute("DELETE FROM clip_history;")
            case .all:
                try database.execute(
                    """
                    DELETE FROM frecency; DELETE FROM prefix_learning; DELETE FROM nl_cache;
                    DELETE FROM rate_cache; DELETE FROM clip_history;
                    """)
            }
        }
        flush()
    }

    /// Inserts or refreshes an NL cache entry.
    public func nlCachePut(_ entry: NlCacheEntry) {
        let now = clock()
        write { database, _ in
            try database.run(
                """
                INSERT INTO nl_cache (cache_key, phrase, chosen_path, engine, p, hits, created_at, last_hit)
                VALUES (?1, ?2, ?3, ?4, ?5, 1, ?6, ?6)
                ON CONFLICT(cache_key) DO UPDATE SET phrase = ?2, chosen_path = ?3, engine = ?4, p = ?5,
                  hits = hits + 1, last_hit = ?6
                """,
                [
                    .text(entry.cacheKey), .text(entry.phrase), .text(entry.chosenPath), .text(entry.engine),
                    entry.p.map { .real($0) } ?? .null, .integer(now),
                ])
        }
    }

    /// Upserts exchange rates.
    public func ratesUpsert(_ rows: [RateRow]) {
        write { database, _ in
            for row in rows {
                try database.run(
                    """
                    INSERT OR REPLACE INTO rate_cache (currency, per_eur, rate_date, fetched_at)
                    VALUES (?1, ?2, ?3, ?4)
                    """, [.text(row.currency), .real(row.perEur), .text(row.rateDate), .integer(row.fetchedAt)])
            }
        }
    }

    /// Records clipboard text. An identical stored text moves to newest instead of duplicating; unpinned rows
    /// beyond `cap` (oldest first) are pruned in the same write. Text longer than `clipMaxChars` is skipped.
    public func clipPut(text: String, app: String, ts: Int64, cap: Int) {
        if text.unicodeScalars.count > Store.clipMaxChars {
            return
        }
        write { database, _ in
            let moved = try database.run(
                "UPDATE clip_history SET ts = ?1, app = ?2 WHERE text = ?3", [.integer(ts), .text(app), .text(text)])
            if moved == 0 {
                try database.run(
                    "INSERT INTO clip_history (text, app, ts) VALUES (?1, ?2, ?3)",
                    [.text(text), .text(app), .integer(ts)])
            }
            try database.run(
                """
                DELETE FROM clip_history WHERE pinned = 0 AND id NOT IN
                (SELECT id FROM clip_history WHERE pinned = 0 ORDER BY ts DESC, id DESC LIMIT ?1)
                """, [.integer(Int64(cap))])
        }
    }

    /// Deletes one clipboard history row.
    public func clipDelete(_ id: Int64) {
        write { database, _ in try database.run("DELETE FROM clip_history WHERE id = ?1", [.integer(id)]) }
    }

    /// Deletes all clipboard history (pinned included), committed at once like `clear`.
    public func clipClear() {
        clear(.clipboard)
    }

    /// Blocks until every queued write is committed.
    public func flush() {
        queue.sync { commit() }
    }

    /// Commits what is queued and closes the connection. Idempotent; later writes are dropped.
    public func shutdown() {
        queue.sync {
            commit()
            database?.close()
            database = nil
        }
    }

    // MARK: reads

    /// Every frecency row, for the in-memory ranking.
    public func loadFrecency() throws -> [FrecencyRow] {
        try read { database in
            try database.query("SELECT item_key, kind, score, uses, last_used FROM frecency") {
                FrecencyRow(
                    itemKey: $0.text(0), kind: $0.text(1), score: $0.real(2), uses: $0.integer(3),
                    lastUsedMs: $0.integer(4))
            }
        }
    }

    /// The item most often chosen for `prefix` (case-insensitive), if any.
    public func prefixChoice(_ prefix: String) throws -> String? {
        try read { database in
            try database.query(
                """
                SELECT item_key FROM prefix_learning WHERE prefix = ?1
                ORDER BY count DESC, last_used DESC LIMIT 1
                """, [.text(prefix.lowercased())]
            ) { $0.text(0) }.first
        }
    }

    /// Looks up an NL cache entry by key.
    public func nlCacheGet(_ cacheKey: String) throws -> NlCacheEntry? {
        try read { database in
            try database.query(
                "SELECT cache_key, phrase, chosen_path, engine, p FROM nl_cache WHERE cache_key = ?1",
                [.text(cacheKey)]
            ) {
                NlCacheEntry(
                    cacheKey: $0.text(0), phrase: $0.text(1), chosenPath: $0.text(2), engine: $0.text(3),
                    p: $0.isNull(4) ? nil : $0.real(4))
            }.first
        }
    }

    /// Every cached exchange rate.
    public func ratesLoad() throws -> [RateRow] {
        try read { database in
            try database.query("SELECT currency, per_eur, rate_date, fetched_at FROM rate_cache") {
                RateRow(currency: $0.text(0), perEur: $0.real(1), rateDate: $0.text(2), fetchedAt: $0.integer(3))
            }
        }
    }

    /// The newest `limit` clipboard rows, newest first.
    public func clipList(_ limit: Int) throws -> [ClipRow] {
        try read { database in
            try database.query(
                "SELECT id, text, app, ts, pinned FROM clip_history ORDER BY ts DESC, id DESC LIMIT ?1",
                [.integer(Int64(limit))]
            ) {
                ClipRow(
                    id: $0.integer(0), text: $0.text(1), app: $0.text(2), ts: $0.integer(3),
                    pinned: $0.integer(4) != 0)
            }
        }
    }

    /// Number of write failures seen so far.
    public var errorCount: Int {
        queue.sync { failures }
    }

    /// Message of the most recent write failure, if any.
    public var lastError: String? {
        queue.sync { latestFailure }
    }

    // MARK: queue-confined helpers

    private func read<T>(_ body: (SqliteDatabase) throws -> T) throws -> T {
        try queue.sync {
            guard let database else { throw StoreError.closed }
            do {
                return try body(database)
            } catch let error as SqliteError {
                throw StoreError.sqlite(error.description)
            }
        }
    }

    private func write(_ body: @escaping (SqliteDatabase, Int) throws -> Void) {
        queue.async {
            guard let database = self.database else { return }
            if !self.inTransaction, (try? database.execute("BEGIN")) != nil {
                self.inTransaction = true
                self.scheduleCommit()
            }
            do {
                try body(database, self.halfLifeDays)
            } catch {
                self.noteFailure(error)
            }
        }
    }

    private func scheduleCommit() {
        let item = DispatchWorkItem { [weak self] in self?.commit() }
        commitItem = item
        queue.asyncAfter(deadline: .now() + writeBehind, execute: item)
    }

    /// Commits the open transaction, if any. Runs on the queue.
    private func commit() {
        commitItem?.cancel()
        commitItem = nil
        guard inTransaction, let database else { return }
        inTransaction = false
        do {
            try database.execute("COMMIT")
        } catch {
            noteFailure(error)
            try? database.execute("ROLLBACK")
        }
    }

    private func noteFailure(_ error: Error) {
        failures += 1
        latestFailure = "\(error)"
    }

    private static func upsertPrefix(_ database: SqliteDatabase, _ prefix: String, _ key: String, _ ms: Int64) throws {
        try database.run(
            """
            INSERT INTO prefix_learning (prefix, item_key, count, last_used) VALUES (?1, ?2, 1, ?3)
            ON CONFLICT(prefix, item_key) DO UPDATE SET count = count + 1, last_used = ?3
            """, [.text(prefix.lowercased()), .text(key), .integer(ms)])
    }

    /// Drops frecency rows that are both older than 90 days and decayed below 0.05, and keeps the 500 newest NL
    /// cache entries. Runs once, when the store opens.
    private func prune(now: Int64) {
        guard let database else { return }
        do {
            let cutoff = now - Store.pruneAgeDays * Store.dayMs
            let candidates = try database.query(
                "SELECT item_key, score, last_used FROM frecency WHERE last_used < ?1", [.integer(cutoff)]
            ) { ($0.text(0), $0.real(1), $0.integer(2)) }
            for (key, score, last) in candidates {
                let decayed = Frecency.decayed(score, last: last, now: now, halfLifeDays: Double(halfLifeDays))
                if decayed < Store.pruneScore {
                    try database.run("DELETE FROM frecency WHERE item_key = ?1", [.text(key)])
                }
            }
            try database.run(
                """
                DELETE FROM nl_cache WHERE cache_key NOT IN
                (SELECT cache_key FROM nl_cache ORDER BY last_hit DESC LIMIT ?1)
                """, [.integer(Store.nlCacheMax)])
        } catch {
            noteFailure(error)
        }
    }
}

/// The `secret_meta` table: names, hosts and times of stored secrets, never a value (ADR-011).
extension Store: SecretMetaStore {
    public func putSecretMeta(_ row: SecretMetaRow) {
        write { database, _ in
            try database.run(
                "INSERT OR REPLACE INTO secret_meta (name, host, added_at, last_used) VALUES (?1, ?2, ?3, ?4)",
                [.text(row.name), .text(row.host), .integer(row.addedAt), row.lastUsed.map { .integer($0) } ?? .null])
        }
    }

    public func removeSecretMeta(_ name: String) {
        write { database, _ in try database.run("DELETE FROM secret_meta WHERE name = ?1", [.text(name)]) }
    }

    public func touchSecretMeta(_ name: String, lastUsed: Int64) {
        write { database, _ in
            try database.run(
                "UPDATE secret_meta SET last_used = ?2 WHERE name = ?1", [.text(name), .integer(lastUsed)])
        }
    }

    public func listSecretMeta() -> [SecretMetaRow] {
        let rows = try? read { database in
            try database.query("SELECT name, host, added_at, last_used FROM secret_meta ORDER BY name") {
                SecretMetaRow(
                    name: $0.text(0), host: $0.text(1), addedAt: $0.integer(2),
                    lastUsed: $0.isNull(3) ? nil : $0.integer(3))
            }
        }
        return rows ?? []
    }
}
