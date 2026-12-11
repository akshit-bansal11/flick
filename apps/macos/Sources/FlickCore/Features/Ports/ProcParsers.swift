import Foundation

/// Parses the output of the tools the Mac reads processes with. Pure, so it is tested from sample text.
public enum ProcParsers {
    /// `lsof -nP -F pfnT` output as pid to connection texts. `proto` is `TCP` or `UDP`. A TCP socket without a
    /// listen state is skipped.
    public static func lsof(_ text: String, proto: String) -> [Int: [String]] {
        var out: [Int: [String]] = [:]
        var pid: Int?
        var name: String?
        var state: String?
        func flush() {
            if let pid, let name, proto == "UDP" || state == "LISTEN" {
                let line = proto == "UDP" ? "UDP \(name)" : "TCP \(name) LISTEN"
                if !(out[pid]?.contains(line) ?? false) {
                    out[pid, default: []].append(line)
                }
            }
            name = nil
            state = nil
        }
        for line in text.split(whereSeparator: \.isNewline) {
            guard let tag = line.first else { continue }
            let rest = String(line.dropFirst())
            switch tag {
            case "p":
                flush()
                pid = Int(rest)
            case "f":
                flush()
            case "n":
                flush()
                name = rest
            case "T" where rest.hasPrefix("ST="): state = String(rest.dropFirst(3))
            default: break
            }
        }
        flush()
        return out
    }

    /// One line of `ps -axww -o pid=,rss=,etime=,comm=`.
    public struct PsRow: Equatable, Sendable {
        /// Process id.
        public var pid: Int
        /// Resident memory in kilobytes.
        public var rssKb: UInt64
        /// Seconds since it started.
        public var upSecs: UInt64
        /// Executable path as `comm` gives it.
        public var path: String

        /// The file name of the executable.
        public var name: String { (path as NSString).lastPathComponent }
    }

    /// `ps -axww -o pid=,rss=,etime=,comm=` output. `comm` is last, so a path with spaces stays whole.
    public static func ps(_ text: String) -> [PsRow] {
        text.split(whereSeparator: \.isNewline).compactMap { line -> PsRow? in
            var rest = Substring(line)
            var fields: [String] = []
            for _ in 0..<3 {
                rest = rest.drop(while: { $0 == " " })
                guard let end = rest.firstIndex(of: " ") else { return nil }
                fields.append(String(rest[..<end]))
                rest = rest[end...]
            }
            let path = rest.trimmingCharacters(in: .whitespaces)
            guard let pid = Int(fields[0]), let rss = UInt64(fields[1]), let up = etime(fields[2]), !path.isEmpty
            else { return nil }
            return PsRow(pid: pid, rssKb: rss, upSecs: up, path: path)
        }
    }

    /// `[[dd-]hh:]mm:ss` as seconds.
    public static func etime(_ text: String) -> UInt64? {
        let halves = text.split(separator: "-", omittingEmptySubsequences: false)
        guard halves.count <= 2 else { return nil }
        var seconds: UInt64 = 0
        if halves.count == 2 {
            guard let days = UInt64(halves[0]) else { return nil }
            seconds = days * 86400
        }
        let clock = halves[halves.count - 1].split(separator: ":", omittingEmptySubsequences: false)
        guard (2...3).contains(clock.count) else { return nil }
        var clockSeconds: UInt64 = 0
        for piece in clock {
            guard let number = UInt64(piece) else { return nil }
            clockSeconds = clockSeconds * 60 + number
        }
        return seconds + clockSeconds
    }

    /// `ps -ww -o pid=,args= -p ...` output as pid to command line.
    public static func args(_ text: String) -> [Int: String] {
        var out: [Int: String] = [:]
        for line in text.split(whereSeparator: \.isNewline) {
            let trimmed = line.drop(while: { $0 == " " })
            guard let space = trimmed.firstIndex(of: " "), let pid = Int(trimmed[..<space]) else { continue }
            out[pid] = trimmed[space...].trimmingCharacters(in: .whitespaces)
        }
        return out
    }

    /// Joins the connection table and the process table into rows. With `nameFilter` (lowercase) every process whose
    /// name contains it; without, only the pids in `conns`. Command lines are filled in later.
    public static func rows(conns: [Int: [String]], ps: [PsRow], nameFilter: String?) -> [ProcRow] {
        ps.compactMap { row in
            if let nameFilter {
                if !row.name.lowercased().contains(nameFilter) { return nil }
            } else if conns[row.pid] == nil {
                return nil
            }
            return ProcRow(
                pid: row.pid, name: row.name, memBytes: row.rssKb * 1024, upSecs: row.upSecs,
                conns: conns[row.pid] ?? [])
        }
    }
}
