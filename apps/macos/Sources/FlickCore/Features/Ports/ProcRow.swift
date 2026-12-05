import Foundation

/// One process with what it holds, as read from the OS.
public struct ProcRow: Equatable, Sendable {
    /// Process id.
    public var pid: Int
    /// Executable name.
    public var name: String
    /// Resident memory in bytes.
    public var memBytes: UInt64
    /// Seconds since it started.
    public var upSecs: UInt64
    /// Command line, joined.
    public var cmd: String
    /// Port entries such as `TCP 127.0.0.1:3000 LISTEN`.
    public var conns: [String]

    /// A row with these values.
    public init(pid: Int, name: String, memBytes: UInt64, upSecs: UInt64, cmd: String = "", conns: [String] = []) {
        self.pid = pid
        self.name = name
        self.memBytes = memBytes
        self.upSecs = upSecs
        self.cmd = cmd
        self.conns = conns
    }
}

/// Title and subtitle of a row, as `format_row` of `crates/features/src/ports/mod.rs`.
public enum ProcFormat {
    /// Longest command line shown, in characters.
    static let cmdChars = 80

    static func memory(_ bytes: UInt64) -> String {
        let mb: UInt64 = 1024 * 1024
        if bytes >= 1024 * mb {
            return String(format: "%.1f GB", Double(bytes) / Double(1024 * mb))
        }
        return "\(bytes / mb) MB"
    }

    static func uptime(_ secs: UInt64) -> String {
        switch secs {
        case 0...59: return "\(secs) s"
        case 60...3599: return "\(secs / 60) min"
        case 3600...86399: return "\(secs / 3600) h \(secs % 3600 / 60) min"
        default: return "\(secs / 86400) d \(secs % 86400 / 3600) h"
        }
    }

    /// The row's title and subtitle.
    public static func row(_ row: ProcRow, showCmd: Bool) -> (title: String, subtitle: String) {
        var parts: [String] = []
        if !row.conns.isEmpty {
            parts.append(row.conns.joined(separator: ", "))
        }
        parts.append(memory(row.memBytes))
        parts.append("up \(uptime(row.upSecs))")
        if showCmd && !row.cmd.isEmpty {
            let cut = String(row.cmd.prefix(cmdChars))
            parts.append(row.cmd.count > cmdChars ? cut + "…" : cut)
        }
        return ("\(row.name) · PID \(row.pid)", parts.joined(separator: " · "))
    }
}
