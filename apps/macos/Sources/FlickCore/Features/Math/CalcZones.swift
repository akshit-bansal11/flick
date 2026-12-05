import Foundation

/// Time-zone conversion: "5pm ist in pst", "17:30 utc to cet", "now in tokyo" (`math/zones.rs`).
enum CalcZones {
    /// Abbreviation or city to IANA zone. IST is India, CST is US Central, BST is British Summer Time; zones follow
    /// daylight saving time, so "pst" in July is Pacific daylight time.
    private static let zones: [String: String] = [
        "ist": "Asia/Kolkata", "pst": "America/Los_Angeles", "pdt": "America/Los_Angeles", "mst": "America/Denver",
        "mdt": "America/Denver", "cst": "America/Chicago", "cdt": "America/Chicago", "est": "America/New_York",
        "edt": "America/New_York", "cet": "Europe/Paris", "cest": "Europe/Paris", "eet": "Europe/Athens",
        "eest": "Europe/Athens", "gmt": "GMT", "utc": "UTC", "bst": "Europe/London", "jst": "Asia/Tokyo",
        "kst": "Asia/Seoul", "sgt": "Asia/Singapore", "hkt": "Asia/Hong_Kong", "aest": "Australia/Sydney",
        "aedt": "Australia/Sydney", "nzst": "Pacific/Auckland", "tokyo": "Asia/Tokyo", "london": "Europe/London",
        "paris": "Europe/Paris", "berlin": "Europe/Berlin", "delhi": "Asia/Kolkata", "mumbai": "Asia/Kolkata",
        "sydney": "Australia/Sydney", "dubai": "Asia/Dubai", "singapore": "Asia/Singapore",
    ]

    private static let day: Int64 = 86_400

    private static func zone(_ word: String) -> TimeZone? {
        zones[word].flatMap { TimeZone(identifier: $0) }
    }

    private static func offset(_ zone: TimeZone, _ seconds: Int64) -> Int64 {
        Int64(zone.secondsFromGMT(for: Date(timeIntervalSince1970: TimeInterval(seconds))))
    }

    private static func floorDiv(_ a: Int64, _ b: Int64) -> Int64 {
        a >= 0 ? a / b : -((-a + b - 1) / b)
    }

    /// "5pm", "5:30pm", "17:30", or a separate "am"/"pm" token: seconds into the day and tokens used.
    private static func time(_ tokens: [Substring]) -> (seconds: Int64, used: Int)? {
        guard let first = tokens.first else { return nil }
        var body = first
        var pm: Bool?
        if first.hasSuffix("pm") || first.hasSuffix("am") {
            pm = first.hasSuffix("pm")
            body = first.dropLast(2)
        }
        var used = 1
        if pm == nil, tokens.count > 1, tokens[1] == "am" || tokens[1] == "pm" {
            pm = tokens[1] == "pm"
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
        return (Int64(hour) * 3600 + Int64(minute) * 60, used)
    }

    /// The earliest instant showing `local` (seconds since the epoch, wall clock) in `zone`; `nil` in a gap.
    private static func instant(_ local: Int64, in zone: TimeZone) -> Int64? {
        let candidates = [offset(zone, local - day), offset(zone, local + day)].map { local - $0 }
        return candidates.filter { $0 + offset(zone, $0) == local }.min()
    }

    /// Converts a zone expression at `nowMs`; `nil` when it is not one.
    static func convert(_ text: String, nowMs: Int64) -> String? {
        let lower = text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let tokens = lower.split(whereSeparator: \.isWhitespace)
        guard (3...6).contains(tokens.count), let separator = tokens.firstIndex(where: { $0 == "in" || $0 == "to" }),
            tokens.count == separator + 2
        else {
            return nil
        }
        let target = String(tokens[separator + 1])
        guard let destination = zone(target) else { return nil }
        let now = floorDiv(nowMs, 1000)
        let at: Int64
        let sourceDay: Int64
        if tokens[..<separator] == ["now"] {
            at = now
            sourceDay = floorDiv(now, day)
        } else {
            guard let parsed = time(Array(tokens[..<separator])) else { return nil }
            let rest = tokens[parsed.used..<separator]
            let source: TimeZone?
            switch rest.count {
            case 0: source = TimeZone(identifier: "UTC")
            case 1: source = rest.first.flatMap { zone(String($0)) }
            default: source = nil
            }
            guard let source else { return nil }
            sourceDay = floorDiv(now + offset(source, now), day)
            guard let found = instant(sourceDay * day + parsed.seconds, in: source) else { return nil }
            at = found
        }
        let local = at + offset(destination, at)
        let shift = floorDiv(local, day) - sourceDay
        let clock = local - floorDiv(local, day) * day
        let hour = clock / 3600
        let minute = clock % 3600 / 60
        let twelve = hour % 12 == 0 ? 12 : hour % 12
        let shown = "\(twelve):\(minute < 10 ? "0" : "")\(minute) \(hour < 12 ? "AM" : "PM")"
        let note = shift > 0 ? " (next day)" : shift < 0 ? " (previous day)" : ""
        return "\(shown)\(note) \(target.uppercased())"
    }
}
