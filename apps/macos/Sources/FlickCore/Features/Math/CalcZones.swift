import Foundation

/// What a time-zone question gives (`Conversion` in `math/zones.rs`).
struct CalcZoneAnswer: Equatable, Sendable {
    /// One row per zone, in order: the text shown and copied, such as "7:00 AM SYDNEY" or
    /// "7:00 AM Eastern (New York)".
    let rows: [String]
    /// Shown after the typed text in every row's subtitle: "1:30 read as 24-hour time" and "from your time", joined
    /// by " · "; empty when neither applies.
    let note: String
}

/// Time-zone conversion: "5pm ist in pst", "1:30 indian to sydney", "9am new york to india", "now in usa"
/// (`math/zones.rs`). A place is an IANA city from the system's zone list (`kolkata`, `new york`), a full IANA id
/// (`asia/kolkata`), or a country, demonym or abbreviation from `Resources/zones/zones.tsv`, a byte copy of
/// `crates/features/data/zones.tsv` guarded by `vectors/data-hashes.txt`. A country with several clocks gives one row
/// per zone. A time without am/pm is 24-hour and the note says so; a time without a source place is the Mac's own.
enum CalcZones {
    /// One zone of a place; the label tells the zones of a multi-zone place apart.
    private struct Zone: Sendable {
        let id: String
        let label: String
    }

    /// Most rows one question gives; no place in the table has more zones.
    private static let maxRows = 8
    /// Longest input read, in bytes.
    private static let maxLen = 100
    /// Most words read.
    private static let maxWords = 12
    /// Longest place name looked up, in bytes (the longest IANA id has 32).
    private static let maxName = 40
    /// The IANA areas whose ids give city names; legacy ids work only as full ids or not at all.
    private static let areas: Set<String> = [
        "Africa", "America", "Antarctica", "Arctic", "Asia", "Atlantic", "Australia", "Europe", "Indian", "Pacific",
    ]
    private static let day: Int64 = 86_400

    /// The bytes of the bundled place table.
    static func data() throws -> Data {
        guard let url = Bundle.module.url(forResource: "zones", withExtension: "tsv", subdirectory: "zones") else {
            throw FeatureError.start(id: "math", reason: "zones.tsv is missing from the app")
        }
        return try Data(contentsOf: url)
    }

    /// Lookup key: lowercase, with `_` and `-` read as spaces.
    private static func key<S: StringProtocol>(_ name: S) -> String {
        name.lowercased().replacingOccurrences(of: "_", with: " ").replacingOccurrences(of: "-", with: " ")
    }

    /// Every place name, built once: cities and full ids first, then the table, which wins over a city of the same
    /// name. Two ids with the same city name give the city to the one that sorts first. The table's own ids join the
    /// system list, so a place it names is also a city on a Mac whose list lacks that id.
    private static let places: [String: [Zone]] = {
        let table = (try? data()).map { String(decoding: $0, as: UTF8.self) } ?? ""
        var lines: [(names: [Substring], zones: [Zone])] = []
        for line in table.split(whereSeparator: \.isNewline) where !line.hasPrefix("#") {
            let fields = line.split(separator: "\t", maxSplits: 1, omittingEmptySubsequences: false)
            guard fields.count == 2 else { continue }
            let zones = fields[1].split(separator: ",").map { part in
                let pair = part.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
                return Zone(id: String(pair[0]), label: pair.count > 1 ? String(pair[1]) : "")
            }
            guard zones.allSatisfy({ TimeZone(identifier: $0.id) != nil }) else { continue }
            lines.append((fields[0].split(separator: ",", omittingEmptySubsequences: false), zones))
        }
        var map: [String: [Zone]] = [:]
        for id in Set(TimeZone.knownTimeZoneIdentifiers + lines.flatMap { $0.zones.map(\.id) }).sorted() {
            let parts = id.split(separator: "/")
            guard parts.count > 1, let city = parts.last else { continue }
            let one = [Zone(id: id, label: "")]
            if areas.contains(String(parts[0])), map[key(city)] == nil {
                map[key(city)] = one
            }
            map[key(id)] = one
        }
        for (names, zones) in lines {
            for name in names {
                map[key(name)] = zones
            }
        }
        return map
    }()

    /// Builds the place table off the keystroke path; `MathFeature.start` calls it.
    static func warm() {
        _ = places.count
    }

    /// The zones of the place `words` name.
    private static func place(_ words: ArraySlice<Substring>) -> [Zone]? {
        let name = words.joined(separator: " ")
        guard !name.isEmpty, name.utf8.count <= maxName else { return nil }
        return places[key(name)]
    }

    /// A zone of a multi-zone place as its row shows it: "Eastern (New York)".
    private static func shown(_ zone: Zone) -> String {
        let city = zone.id.split(separator: "/").last.map { $0.replacingOccurrences(of: "_", with: " ") } ?? ""
        return "\(zone.label) (\(city))"
    }

    private static func offset(_ zone: TimeZone, _ seconds: Int64) -> Int64 {
        Int64(zone.secondsFromGMT(for: Date(timeIntervalSince1970: TimeInterval(seconds))))
    }

    private static func floorDiv(_ a: Int64, _ b: Int64) -> Int64 {
        a >= 0 ? a / b : -((-a + b - 1) / b)
    }

    /// "5pm", "5:30pm", "17:30", or a separate "am"/"pm" token: seconds into the day, tokens used and whether am or
    /// pm was given (without it the time is 24-hour).
    private static func time(_ tokens: ArraySlice<Substring>) -> (seconds: Int64, used: Int, ampm: Bool)? {
        guard let first = tokens.first else { return nil }
        var body = first
        var pm: Bool?
        if first.hasSuffix("pm") || first.hasSuffix("am") {
            pm = first.hasSuffix("pm")
            body = first.dropLast(2)
        }
        var used = 1
        if pm == nil, let second = tokens.dropFirst().first, second == "am" || second == "pm" {
            pm = second == "pm"
            used = 2
        }
        var hour: UInt32
        var minute: UInt32 = 0
        if let colon = body.firstIndex(of: ":") {
            guard let h = UInt32(body[..<colon]), let m = UInt32(body[body.index(after: colon)...]) else { return nil }
            hour = h
            minute = m
        } else {
            guard let h = UInt32(body) else { return nil }
            hour = h
        }
        if let pm {
            guard (1...12).contains(hour) else { return nil }
            hour = hour % 12 + (pm ? 12 : 0)
        }
        guard hour < 24, minute < 60 else { return nil }
        return (Int64(hour) * 3600 + Int64(minute) * 60, used, pm != nil)
    }

    /// The earliest instant showing `local` (seconds since the epoch, wall clock) in `zone`; `nil` in a gap.
    private static func instant(_ local: Int64, in zone: TimeZone) -> Int64? {
        let candidates = [offset(zone, local - day), offset(zone, local + day)].map { local - $0 }
        return candidates.filter { $0 + offset(zone, $0) == local }.min()
    }

    /// `seconds` into today in `zone`: the instant and the zone's day number; `nil` in a DST gap.
    private static func at(_ zone: TimeZone, _ now: Int64, _ seconds: Int64) -> (instant: Int64, day: Int64)? {
        let today = floorDiv(now + offset(zone, now), day)
        guard let found = instant(today * day + seconds, in: zone) else { return nil }
        return (found, today)
    }

    /// A wall clock (seconds since the epoch) as "7:05 PM".
    private static func clock(_ wall: Int64) -> String {
        let seconds = wall - floorDiv(wall, day) * day
        let hour = seconds / 3600
        let minute = seconds % 3600 / 60
        let twelve = hour % 12 == 0 ? 12 : hour % 12
        return "\(twelve):\(minute < 10 ? "0" : "")\(minute) \(hour < 12 ? "AM" : "PM")"
    }

    /// Converts a zone expression at `nowMs`, reading a time with no source place in `local` (the Mac's zone; tests
    /// pass a fixed one); `nil` when the text is not one. A multi-zone destination gives a row per zone, a multi-zone
    /// source a row per source zone ("7:30 PM INDIA from Eastern (New York)"); both multi-zone gives nothing.
    static func convert(_ text: String, nowMs: Int64, local: TimeZone = .current) -> CalcZoneAnswer? {
        guard text.utf8.count <= maxLen else { return nil }
        let lower = text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let tokens = lower.split(whereSeparator: \.isWhitespace)
        guard (3...maxWords).contains(tokens.count) else { return nil }
        let now = floorDiv(nowMs, 1000)
        for index in 1..<tokens.count - 1 where tokens[index] == "in" || tokens[index] == "to" {
            if let found = convert(tokens[..<index], tokens[(index + 1)...], now: now, local: local) {
                return found
            }
        }
        return nil
    }

    /// `left` is "now" or a time with an optional source place, `right` the destination place.
    private static func convert(
        _ left: ArraySlice<Substring>, _ right: ArraySlice<Substring>, now: Int64, local: TimeZone
    ) -> CalcZoneAnswer? {
        guard let target = place(right) else { return nil }
        var notes: [String] = []
        // Each source zone: the instant, its day number there, and the row suffix naming it.
        var sources: [(instant: Int64, day: Int64, from: String)] = []
        if left == ["now"] {
            sources = [(now, floorDiv(now + offset(local, now), day), "")]
        } else {
            guard let parsed = time(left), let first = left.first else { return nil }
            if !parsed.ampm {
                notes.append("\(first) read as 24-hour time")
            }
            let rest = left.dropFirst(parsed.used)
            if rest.isEmpty {
                notes.append("from your time")
                guard let start = at(local, now, parsed.seconds) else { return nil }
                sources = [(start.instant, start.day, "")]
            } else {
                guard let origin = place(rest), origin.count == 1 || target.count == 1 else { return nil }
                for zone in origin.prefix(maxRows) {
                    guard let source = TimeZone(identifier: zone.id) else { return nil }
                    // A source zone where the time falls in a DST gap gives no row; the others still do.
                    guard let start = at(source, now, parsed.seconds) else { continue }
                    sources.append((start.instant, start.day, origin.count > 1 ? " from \(shown(zone))" : ""))
                }
                if sources.isEmpty {
                    return nil
                }
            }
        }
        let name = right.joined(separator: " ").uppercased()
        var rows: [String] = []
        for source in sources {
            for zone in target.prefix(maxRows) {
                guard let destination = TimeZone(identifier: zone.id) else { return nil }
                let wall = source.instant + offset(destination, source.instant)
                let shift = floorDiv(wall, day) - source.day
                let note = shift > 0 ? " (next day)" : shift < 0 ? " (previous day)" : ""
                rows.append("\(clock(wall))\(note) \(target.count > 1 ? shown(zone) : name)\(source.from)")
            }
        }
        return CalcZoneAnswer(rows: rows, note: notes.joined(separator: " · "))
    }
}
