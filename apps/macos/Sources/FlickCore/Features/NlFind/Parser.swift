import Foundation

/// A folder a phrase can point at.
public enum KnownRoot: String, Equatable, Sendable {
    case desktop = "Desktop"
    case documents = "Documents"
    case downloads = "Downloads"
    case pictures = "Pictures"
    case music = "Music"
    case videos = "Videos"
}

/// The result of parsing a natural-language phrase.
public struct Parsed: Equatable, Sendable {
    /// The name words that remain; may be empty (match by the filters alone).
    public var terms: [String] = []
    /// Location roots, in phrase order.
    public var roots: [KnownRoot] = []
    /// Allowed extensions (lowercase, no dot); empty means any type.
    public var exts: [String] = []
    /// The modified-date filter.
    public var modified: DateRange?

    /// An empty result.
    public init() {}
}

/// Stage 1 of ADR-005: the offline natural-language parser, a port of `crates/decision/src/parser.rs`. Everything
/// here is pure: no clock (the day is passed in), no disk, no network.
public enum NlParser {
    private static let markers: Set<String> = ["my", "from", "in", "the", "that", "last", "yesterday"]

    private static let filler: Set<String> = [
        "open", "find", "show", "get", "me", "my", "the", "a", "an", "that", "which", "file", "files", "called",
        "named", "from", "in", "on", "at", "of", "with", "to", "into", "for", "i", "it", "is", "was", "were", "please",
        "and", "about", "this", "last", "downloaded", "saved", "created", "edited", "modified", "folder", "inside",
        "your", "our", "some", "all",
    ]

    private static let prepositions: Set<String> = ["from", "in", "on", "at", "of", "to", "into", "inside"]

    /// Runnable or shell-handled types, to label results. The Windows list plus the Mac ones (apps, scripts,
    /// installers, disk images). Opening is gated by `mayAutoOpen`, not by this list.
    private static let executable: Set<String> = [
        "exe", "bat", "cmd", "ps1", "psm1", "psc1", "ps1xml", "lnk", "url", "pif", "msi", "msp", "mst", "vbs", "vbe",
        "vb", "com", "scr", "js", "jse", "wsf", "wsh", "ws", "msh", "reg", "jar", "hta", "cpl", "msc", "dll", "ocx",
        "sys", "drv", "inf", "chm", "hlp", "scf", "application", "appref-ms", "gadget", "xbap", "appx", "msix",
        "appinstaller", "settingcontent-ms", "library-ms", "search-ms", "diagcab", "job", "website", "iso", "img",
        "vhd", "vhdx", "xll", "xlam", "docm", "xlsm", "pptm",
        "app", "command", "sh", "zsh", "bash", "scpt", "scptd", "workflow", "action", "pkg", "mpkg", "dmg", "terminal",
        "tool", "webloc", "prefpane", "saver", "osax", "kext", "plugin",
    ]

    private static let images = ["jpg", "jpeg", "png", "webp", "heic", "gif", "bmp"]
    private static let sheets = ["xlsx", "xls", "csv"]
    private static let documents = ["docx", "doc", "odt", "rtf", "txt"]
    private static let slides = ["pptx", "ppt", "odp"]
    private static let videos = ["mp4", "mkv", "mov", "avi", "webm"]
    private static let audio = ["mp3", "flac", "wav", "m4a", "ogg"]
    private static let archives = ["zip", "7z", "rar", "tar", "gz"]
    private static let pdf = ["pdf"]

    /// The only types a phrase may open directly: plain documents and media.
    private static let autoOpen: Set<String> = Set(
        images + sheets + documents + slides + videos + audio + pdf + ["md"])

    /// Type words and the extensions they imply.
    private static let types: [(words: Set<String>, exts: [String])] = [
        (
            [
                "photo", "photos", "picture", "pictures", "image", "images", "pic", "pics", "pfp", "screenshot",
                "screenshots",
            ], images
        ),
        (["pdf", "pdfs"], pdf),
        (["sheet", "sheets", "spreadsheet", "spreadsheets", "excel"], sheets),
        (["doc", "docs", "document", "documents", "word"], documents),
        (
            [
                "slide", "slides", "deck", "decks", "presentation", "presentations", "ppt", "powerpoint",
            ], slides
        ),
        (["video", "videos", "clip", "clips", "movie", "movies"], videos),
        (["song", "songs", "music", "audio", "track", "tracks"], audio),
        (["zip", "archive", "archives"], archives),
    ]

    private static let months = [
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october",
        "november", "december",
    ]

    private static let weekdays: [String: Int] = [
        "monday": 0, "mon": 0, "tuesday": 1, "tue": 1, "tues": 1, "wednesday": 2, "wed": 2, "thursday": 3, "thu": 3,
        "thur": 3, "thurs": 3, "friday": 4, "fri": 4, "saturday": 5, "sat": 5, "sunday": 6, "sun": 6,
    ]

    // MARK: words

    /// Lowercase words with everything but letters, digits and dots trimmed from both ends and trailing dots
    /// removed.
    static func tokens(_ input: String) -> [String] {
        func keeps(_ character: Character) -> Bool { character.isLetter || character.isNumber || character == "." }
        var out: [String] = []
        for word in input.split(whereSeparator: \.isWhitespace) {
            var chars = Substring(word)
            while let first = chars.first, !keeps(first) { chars.removeFirst() }
            while let last = chars.last, !keeps(last) { chars.removeLast() }
            while chars.last == "." { chars.removeLast() }
            if !chars.isEmpty {
                out.append(chars.lowercased())
            }
        }
        return out
    }

    /// True when the input has three or more words or contains a marker word (ADR-005).
    public static func isNatural(_ input: String) -> Bool {
        let words = tokens(input)
        return words.count >= 3 || words.contains { markers.contains($0) }
    }

    private static func normalized(_ ext: String) -> String {
        var text = Substring(ext.split(separator: ":", omittingEmptySubsequences: false).first ?? "")
        while let last = text.last, last == "." || last == " " { text.removeLast() }
        while text.first == "." { text.removeFirst() }
        return text.lowercased()
    }

    /// True for extensions (with or without a leading dot, any case) that must never open from a phrase.
    public static func isExecutable(_ ext: String) -> Bool {
        executable.contains(normalized(ext))
    }

    /// True only for allowlisted document and media extensions; everything else goes to the list of choices.
    public static func mayAutoOpen(_ ext: String) -> Bool {
        !ext.contains(":") && autoOpen.contains(normalized(ext))
    }

    // MARK: dates

    private static func rootAlias(_ word: String) -> KnownRoot? {
        switch word {
        case "desktop": return .desktop
        case "documents", "document", "docs": return .documents
        case "downloads", "download": return .downloads
        case "pictures", "picture", "photos", "images": return .pictures
        case "music": return .music
        case "videos", "video": return .videos
        default: return nil
        }
    }

    private static func monthRange(_ year: Int, _ month: Int) -> DateRange {
        DateRange(CivilDate(year, month, 1), CivilDate.lastDay(year: year, month: month))
    }

    private static func single(_ day: CivilDate) -> DateRange { DateRange(day, day) }

    /// The Monday to Sunday week, `back` weeks before the current one.
    private static func weekRange(_ today: CivilDate, _ back: Int) -> DateRange {
        let start = today.adding(days: -(today.weekday + 7 * back))
        return DateRange(start, start.adding(days: 6))
    }

    /// The most recent strictly past occurrence of `weekday` (Monday is 0).
    private static func pastWeekday(_ today: CivilDate, _ weekday: Int) -> CivilDate {
        let back = (today.weekday + 7 - weekday) % 7
        return today.adding(days: -(back == 0 ? 7 : back))
    }

    /// The most recent occurrence of `month` that is not in the future.
    private static func pastMonth(_ today: CivilDate, _ month: Int) -> DateRange {
        monthRange(month <= today.month ? today.year : today.year - 1, month)
    }

    /// Parses a time phrase starting at `words[at]`: the range and the number of words used.
    private static func timePhrase(_ words: [String], _ at: Int, _ today: CivilDate) -> (DateRange, Int)? {
        let word = words[at]
        let next = at + 1 < words.count ? words[at + 1] : nil
        let third = at + 2 < words.count ? words[at + 2] : nil
        switch (word, next) {
        case ("today", _): return (single(today), 1)
        case ("yesterday", _): return (single(today.adding(days: -1)), 1)
        case ("this", "week"?): return (weekRange(today, 0), 2)
        case ("last", "week"?): return (weekRange(today, 1), 2)
        case ("this", "month"?): return (monthRange(today.year, today.month), 2)
        case ("last", "month"?):
            let (year, month) = today.month == 1 ? (today.year - 1, 12) : (today.year, today.month - 1)
            return (monthRange(year, month), 2)
        case ("this", "year"?): return (DateRange(CivilDate(today.year, 1, 1), CivilDate(today.year, 12, 31)), 2)
        case ("last", "year"?):
            return (DateRange(CivilDate(today.year - 1, 1, 1), CivilDate(today.year - 1, 12, 31)), 2)
        case ("last", let count?) where third == "day" || third == "days":
            guard let days = Int(count) else { return nil }
            return (DateRange(today.adding(days: -days), today), 3)
        case (let count, let unit?) where (unit == "day" || unit == "days") && third == "ago":
            guard let days = Int(count) else { return nil }
            return (single(today.adding(days: -days)), 3)
        default:
            if let weekday = weekdays[word] {
                return (single(pastWeekday(today, weekday)), 1)
            }
            return months.firstIndex(of: word).map { (pastMonth(today, $0 + 1), 1) }
        }
    }

    // MARK: parse

    private static func isExtension(_ text: Substring) -> Bool {
        (1...5).contains(text.count) && text.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber) }
            && text.contains { $0.isASCII && $0.isLetter }
    }

    private static func add(_ exts: inout [String], _ more: [String]) {
        for ext in more where !exts.contains(ext) {
            exts.append(ext)
        }
    }

    /// Parses a phrase into name words and filters. `today` is the current day, passed in so tests control it.
    public static func parse(_ input: String, today: CivilDate) -> Parsed {
        let words = tokens(input)
        var parsed = Parsed()
        var at = 0
        while at < words.count {
            let word = words[at]
            // A location: "<preposition> [the|my|your] <root>", or "<root> folder".
            if prepositions.contains(word) {
                var next = at + 1
                while next < words.count, ["the", "my", "your"].contains(words[next]) { next += 1 }
                if next < words.count, let root = rootAlias(words[next]) {
                    parsed.roots.append(root)
                    at = next + 1
                    continue
                }
            }
            if at + 1 < words.count, words[at + 1] == "folder", let root = rootAlias(word) {
                parsed.roots.append(root)
                at += 2
                continue
            }
            if let (range, used) = timePhrase(words, at, today) {
                parsed.modified = range
                at += used
                continue
            }
            if let kind = types.first(where: { $0.words.contains(word) }) {
                add(&parsed.exts, kind.exts)
            } else if word.hasPrefix("."), isExtension(word.dropFirst()) {
                add(&parsed.exts, [String(word.dropFirst())])
            } else if let dot = word.lastIndex(of: "."), dot != word.startIndex,
                isExtension(word[word.index(after: dot)...])
            {
                parsed.terms.append(String(word[..<dot]))
                add(&parsed.exts, [String(word[word.index(after: dot)...])])
            } else if !filler.contains(word) {
                parsed.terms.append(word)
            }
            at += 1
        }
        return parsed
    }
}
