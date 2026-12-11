import Foundation
import SQLite3

/// A SQLite failure. `code` is the primary result code; the message is SQLite's own and holds no row data.
struct SqliteError: Error, CustomStringConvertible {
    let code: Int32
    let message: String

    var description: String { "sqlite \(code): \(message)" }

    /// True when the file is not a database or is damaged.
    var isCorrupt: Bool { code == SQLITE_NOTADB || code == SQLITE_CORRUPT }
}

/// A value bound to a statement parameter.
enum SqliteValue {
    case null
    case integer(Int64)
    case real(Double)
    case text(String)
}

/// One result row, valid only inside the closure of `SqliteDatabase.query`.
struct SqliteRow {
    fileprivate let statement: OpaquePointer?

    func integer(_ column: Int32) -> Int64 {
        sqlite3_column_int64(statement, column)
    }

    func real(_ column: Int32) -> Double {
        sqlite3_column_double(statement, column)
    }

    func text(_ column: Int32) -> String {
        guard let bytes = sqlite3_column_text(statement, column) else { return "" }
        // By byte count, not up to the first NUL, so text holding a NUL comes back whole.
        let count = Int(sqlite3_column_bytes(statement, column))
        return String(decoding: UnsafeBufferPointer(start: bytes, count: count), as: UTF8.self)
    }

    func isNull(_ column: Int32) -> Bool {
        sqlite3_column_type(statement, column) == SQLITE_NULL
    }
}

/// A thin wrapper over the system libsqlite3 C API: one connection, no sharing between threads. The caller
/// serialises access (the store runs it on one queue).
final class SqliteDatabase {
    private var handle: OpaquePointer?

    /// Opens (creating when missing) the database at `path`; `:memory:` gives a private in-memory database.
    init(path: String) throws {
        let flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_NOMUTEX
        let code = sqlite3_open_v2(path, &handle, flags, nil)
        if code != SQLITE_OK {
            let error = SqliteError(code: code & 0xFF, message: SqliteDatabase.message(handle))
            sqlite3_close(handle)
            handle = nil
            throw error
        }
        sqlite3_busy_timeout(handle, 5000)
    }

    deinit {
        sqlite3_close(handle)
    }

    /// Closes the connection now; later calls throw.
    func close() {
        sqlite3_close(handle)
        handle = nil
    }

    /// Runs one or more statements without parameters.
    func execute(_ sql: String) throws {
        let code = sqlite3_exec(handle, sql, nil, nil, nil)
        if code != SQLITE_OK {
            throw failure(code)
        }
    }

    /// Runs one statement with parameters, to completion; returns the number of rows it changed.
    @discardableResult
    func run(_ sql: String, _ values: [SqliteValue] = []) throws -> Int {
        let statement = try prepare(sql, values)
        defer { sqlite3_finalize(statement) }
        let code = sqlite3_step(statement)
        if code != SQLITE_DONE && code != SQLITE_ROW {
            throw failure(code)
        }
        return Int(sqlite3_changes(handle))
    }

    /// Runs a query and maps every row.
    func query<T>(_ sql: String, _ values: [SqliteValue] = [], _ map: (SqliteRow) -> T) throws -> [T] {
        let statement = try prepare(sql, values)
        defer { sqlite3_finalize(statement) }
        var out: [T] = []
        while true {
            let code = sqlite3_step(statement)
            if code == SQLITE_DONE {
                return out
            }
            if code != SQLITE_ROW {
                throw failure(code)
            }
            out.append(map(SqliteRow(statement: statement)))
        }
    }

    private func prepare(_ sql: String, _ values: [SqliteValue]) throws -> OpaquePointer? {
        var statement: OpaquePointer?
        let code = sqlite3_prepare_v2(handle, sql, -1, &statement, nil)
        if code != SQLITE_OK {
            sqlite3_finalize(statement)
            throw failure(code)
        }
        for (offset, value) in values.enumerated() {
            let index = Int32(offset + 1)
            switch value {
            case .null: sqlite3_bind_null(statement, index)
            case .integer(let number): sqlite3_bind_int64(statement, index, number)
            case .real(let number): sqlite3_bind_double(statement, index, number)
            case .text(let text):
                // The UTF-8 byte count, not -1: SQLite would stop at the first NUL and store a cut text.
                let length = Int32(text.utf8.count)
                _ = text.withCString { sqlite3_bind_text(statement, index, $0, length, SqliteDatabase.transient) }
            }
        }
        return statement
    }

    private func failure(_ code: Int32) -> SqliteError {
        SqliteError(code: code & 0xFF, message: SqliteDatabase.message(handle))
    }

    private static func message(_ handle: OpaquePointer?) -> String {
        guard let handle, let text = sqlite3_errmsg(handle) else { return "unknown error" }
        return String(cString: text)
    }

    /// `SQLITE_TRANSIENT`: SQLite copies the text before the call returns. The C macro is not imported.
    private static let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
}
