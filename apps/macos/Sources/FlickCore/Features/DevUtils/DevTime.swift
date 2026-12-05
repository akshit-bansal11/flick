import Foundation

/// Unix timestamps and calendar dates (`devutils/time.rs`), on chrono's calendar range.
enum DevTime {
    /// Values at or above this are milliseconds (year 5138 in seconds).
    private static let msFrom: Int64 = 100_000_000_000
    /// chrono's year range.
    private static let years = -262_143...262_142

    private static func floorDiv(_ a: Int64, _ b: Int64) -> Int64 {
        a >= 0 ? a / b : -((-(a + 1)) / b) - 1
    }

    private static func two(_ value: Int64) -> String {
        value < 10 ? "0\(value)" : "\(value)"
    }

    /// chrono's `%Y`: four digits, with a sign outside 0...9999.
    private static func year(_ value: Int) -> String {
        let digits = String(abs(value))
        let padded = String(repeating: "0", count: max(0, 4 - digits.count)) + digits
        if (0...9999).contains(value) {
            return padded
        }
        return (value < 0 ? "-" : "+") + padded
    }

    /// `YYYY-MM-DD`, then `HH:MM:SS` after `separator`, for `seconds` since the epoch shifted by `offset`; `nil`
    /// outside chrono's range.
    static func civil(_ seconds: Int64, separator: String) -> String? {
        let days = floorDiv(seconds, 86_400)
        guard abs(days) < 200_000_000 else { return nil }
        let date = CivilDate(days: Int(days))
        guard years.contains(date.year) else { return nil }
        let clock = seconds - days * 86_400
        return "\(year(date.year))-\(two(Int64(date.month)))-\(two(Int64(date.day)))\(separator)"
            + "\(two(clock / 3600)):\(two(clock % 3600 / 60)):\(two(clock % 60))"
    }

    /// Seconds since the epoch of a value in seconds, or in milliseconds when 12 digits or more.
    private static func seconds(_ n: Int64) -> Int64 {
        n.magnitude >= UInt64(msFrom) ? floorDiv(n, 1000) : n
    }

    /// "YYYY-MM-DD HH:MM:SS UTC".
    static func utc(_ n: Int64) throws -> String {
        guard let text = civil(seconds(n), separator: " ") else { throw DevError.time }
        return text + " UTC"
    }

    /// The same instant in `zone` with its offset: "YYYY-MM-DD HH:MM:SS +05:30".
    static func local(_ n: Int64, zone: TimeZone) throws -> String {
        let instant = seconds(n)
        let offset = Int64(zone.secondsFromGMT(for: Date(timeIntervalSince1970: TimeInterval(instant))))
        guard let text = civil(instant + offset, separator: " ") else { throw DevError.time }
        let sign = offset < 0 ? "-" : "+"
        return "\(text) \(sign)\(two(abs(offset) / 3600)):\(two(abs(offset) % 3600 / 60))"
    }

    private static let datePattern = try? NSRegularExpression(
        pattern: #"^([+-]?[0-9]+)-([0-9]{1,2})-([0-9]{1,2})(?:(?: +|T)([0-9]{1,2}):([0-9]{1,2})(?::([0-9]{1,2}))?)?$"#)

    /// `YYYY-MM-DD`, `YYYY-MM-DD HH:MM` or `YYYY-MM-DD HH:MM:SS` (also with `T`), read as UTC, to Unix seconds.
    static func unix(_ text: String) throws -> Int64 {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        let whole = NSRange(trimmed.startIndex..., in: trimmed)
        guard let regex = datePattern, let match = regex.firstMatch(in: trimmed, range: whole) else {
            throw DevError.time
        }
        func number(_ group: Int) -> Int? {
            guard let range = Range(match.range(at: group), in: trimmed) else { return nil }
            return Int(trimmed[range])
        }
        guard let year = number(1), let month = number(2), let day = number(3), years.contains(year),
            (1...12).contains(month), day >= 1, day <= CivilDate.lastDay(year: year, month: month).day
        else {
            throw DevError.time
        }
        let hour = number(4) ?? 0
        let minute = number(5) ?? 0
        let second = number(6) ?? 0
        guard hour < 24, minute < 60, second < 60 else { throw DevError.time }
        return Int64(CivilDate(year, month, day).days) * 86_400 + Int64(hour * 3600 + minute * 60 + second)
    }
}
