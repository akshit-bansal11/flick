import Foundation

/// One emoji or symbol (`Row` of `crates/features/src/emoji/index.rs`). The Alt-code column is not read: Alt codes
/// are a Windows keyboard feature, hidden on the Mac.
struct EmojiRow: Sendable {
    /// Hyphen-joined hex code points as in the data (the id suffix).
    let hex: String
    /// The character(s) built from `hex`.
    let glyph: String
    /// Lower-case name.
    let name: String
    /// Index into `EmojiIndex.groups`.
    let group: Int
}

/// All rows of the two vendored TSV files, plus how many lines were skipped. Pure; no I/O.
///
/// For the 0.5 ms query budget the ASCII-lowercased names and keywords are also kept as two flat byte buffers, one
/// row after another with a newline after each, and each row has a 64-bit mask of the bytes in its name and
/// keywords. A search skips a row whose mask lacks a byte of the typed words, finds each word in the row's spans with
/// `memmem` and keeps only a bounded, sorted top list.
struct EmojiIndex: Sendable {
    /// Rows in data order.
    let rows: [EmojiRow]
    /// Group names in first-seen order.
    let groups: [String]
    /// Lines skipped: too few columns or an invalid code point.
    let skipped: Int
    /// Every name, each followed by a newline.
    private let names: [UInt8]
    /// Where each row's name starts in `names`, plus the buffer's length.
    private let nameStarts: [Int]
    /// Every keyword list, each followed by a newline.
    private let keywords: [UInt8]
    /// Where each row's keywords start in `keywords`, plus the buffer's length.
    private let keywordStarts: [Int]
    /// For each row, `bit` of every byte in its name and keywords.
    private let masks: [UInt64]

    /// Newline, the row separator of the flat buffers.
    private static let separator: UInt8 = 10

    /// Glyph for hyphen-joined hex code points, `nil` when any part is not a valid scalar.
    static func glyph(_ hex: Substring) -> String? {
        var out = String.UnicodeScalarView()
        for part in hex.split(separator: "-", omittingEmptySubsequences: false) {
            guard let value = UInt32(part, radix: 16), let scalar = Unicode.Scalar(value) else { return nil }
            out.append(scalar)
        }
        return String(out)
    }

    private static func lowered(_ text: Substring) -> [UInt8] {
        text.utf8.map { $0 >= 65 && $0 <= 90 ? $0 + 32 : $0 }
    }

    /// Parses TSV text (`hex name keywords group altcode ...`). Rows that cannot be read are counted in `skipped`,
    /// never an error.
    static func parse(_ sources: [String]) -> EmojiIndex {
        var rows: [EmojiRow] = []
        var groups: [String] = []
        var skipped = 0
        var names: [UInt8] = []
        var nameStarts: [Int] = []
        var keywords: [UInt8] = []
        var keywordStarts: [Int] = []
        var masks: [UInt64] = []
        for source in sources {
            for line in source.split(whereSeparator: \.isNewline) {
                if line.allSatisfy(\.isWhitespace) {
                    continue
                }
                let columns = line.split(separator: "\t", omittingEmptySubsequences: false)
                guard columns.count >= 4, let glyph = glyph(columns[0]) else {
                    skipped += 1
                    continue
                }
                let groupName = String(columns[3])
                let group: Int
                if let at = groups.firstIndex(of: groupName) {
                    group = at
                } else {
                    groups.append(groupName)
                    group = groups.count - 1
                }
                let name = lowered(columns[1])
                let keyword = lowered(columns[2])
                nameStarts.append(names.count)
                names += name
                names.append(separator)
                keywordStarts.append(keywords.count)
                keywords += keyword
                keywords.append(separator)
                masks.append((name + keyword).reduce(0) { $0 | bit($1) })
                rows.append(
                    EmojiRow(
                        hex: String(columns[0]), glyph: glyph, name: String(decoding: name, as: UTF8.self),
                        group: group))
            }
        }
        nameStarts.append(names.count)
        keywordStarts.append(keywords.count)
        return EmojiIndex(
            rows: rows, groups: groups, skipped: skipped, names: names, nameStarts: nameStarts, keywords: keywords,
            keywordStarts: keywordStarts, masks: masks)
    }

    /// One of 64 bits for a byte; a row holding a word has every bit of the word's bytes.
    private static func bit(_ byte: UInt8) -> UInt64 {
        1 << UInt64(byte & 63)
    }

    /// Group label of a row, first letter upper-cased.
    func groupLabel(_ row: EmojiRow) -> String {
        let name = groups[row.group]
        return name.prefix(1).uppercased() + name.dropFirst()
    }

    /// The first `count` rows of the smileys group.
    func smileys(_ count: Int) -> [EmojiRow] {
        guard let group = groups.firstIndex(of: "smileys & emotion") else { return [] }
        return Array(rows.lazy.filter { $0.group == group }.prefix(count))
    }

    /// Row with this hex id.
    func byHex(_ hex: String) -> EmojiRow? {
        rows.first { $0.hex == hex }
    }

    /// Score of `word` in one row's span of a flat buffer: `wordStart` when it starts a word (at the span's start or
    /// after a space), else `inside`, 0 when absent.
    private static func score(
        _ hay: UnsafeBufferPointer<UInt8>, _ span: Range<Int>, _ word: UnsafeBufferPointer<UInt8>,
        wordStart: Int, inside: Int
    ) -> Int {
        guard let base = hay.baseAddress, let needle = word.baseAddress, !word.isEmpty else { return 0 }
        var found = 0
        var at = span.lowerBound
        let end = span.upperBound
        while end - at >= word.count, let raw = memmem(base + at, end - at, needle, word.count) {
            let hit = UnsafeRawPointer(base).distance(to: UnsafeRawPointer(raw))
            if hit == span.lowerBound || base[hit - 1] == 32 {
                return wordStart
            }
            found = inside
            at = hit + 1
        }
        return found
    }

    /// One ranked row: higher `score` first, then the shorter name, then data order.
    private struct Hit {
        let score: Int
        let length: Int
        let at: Int

        func ranks(before other: Hit) -> Bool {
            if score != other.score {
                return score > other.score
            }
            return length != other.length ? length < other.length : at < other.at
        }
    }

    /// True when row `row`'s name starts with `full`; `exact` when it is all of it.
    private func namePrefix(_ row: Int, _ full: [UInt8]) -> (prefix: Bool, exact: Bool) {
        let (start, length) = (nameStarts[row], nameStarts[row + 1] - nameStarts[row] - 1)
        guard length >= full.count, names[start..<(start + full.count)].elementsEqual(full) else {
            return (false, false)
        }
        return (true, length == full.count)
    }

    /// Sum of each word's best score in row `row` (name word prefix 4, keyword word prefix 3, inside the name 2,
    /// inside the keywords 1), `nil` when a word is in neither. `words` are slices of the text behind `typed`.
    private func total(
        _ row: Int, _ typed: UnsafeBufferPointer<UInt8>, _ words: [ArraySlice<UInt8>],
        names nameHay: UnsafeBufferPointer<UInt8>, keywords keywordHay: UnsafeBufferPointer<UInt8>
    ) -> Int? {
        let nameSpan = nameStarts[row]..<(nameStarts[row + 1] - 1)
        let keywordSpan = keywordStarts[row]..<(keywordStarts[row + 1] - 1)
        var total = 0
        for word in words {
            let needle = UnsafeBufferPointer(rebasing: typed[word.startIndex..<word.endIndex])
            var best = EmojiIndex.score(nameHay, nameSpan, needle, wordStart: 4, inside: 2)
            if best < 4 {
                best = max(best, EmojiIndex.score(keywordHay, keywordSpan, needle, wordStart: 3, inside: 1))
            }
            if best == 0 {
                return nil
            }
            total += best
        }
        return total
    }

    /// Best `limit` rows for the words of `text`: every word must be a word prefix or a substring of the name or
    /// keywords (name word prefix 4, keyword word prefix 3, inside the name 2, inside the keywords 1). Exact name
    /// beats name prefix beats keyword; ties go to the shorter name, then data order.
    func search(_ text: String, limit: Int) -> [EmojiRow] {
        let full = EmojiIndex.lowered(Substring(text.trimmingCharacters(in: .whitespacesAndNewlines)))
        // Slices keep their positions in `full`.
        let words = full.split { $0 == 32 || ($0 >= 9 && $0 <= 13) }
        if words.isEmpty || limit <= 0 {
            return []
        }
        // A row holding every word holds every byte of them.
        let wanted = words.joined().reduce(UInt64(0)) { $0 | EmojiIndex.bit($1) }
        var top: [Hit] = []
        top.reserveCapacity(limit + 1)
        full.withUnsafeBufferPointer { typed in
            names.withUnsafeBufferPointer { nameHay in
                keywords.withUnsafeBufferPointer { keywordHay in
                    for row in rows.indices where masks[row] & wanted == wanted {
                        guard let sum = total(row, typed, words, names: nameHay, keywords: keywordHay) else {
                            continue
                        }
                        let start = namePrefix(row, full)
                        let bonus = start.exact ? 100 : start.prefix ? 50 : 0
                        let length = nameStarts[row + 1] - nameStarts[row]
                        let hit = Hit(score: sum + bonus, length: length, at: row)
                        if top.count == limit, let last = top.last, !hit.ranks(before: last) {
                            continue
                        }
                        top.insert(hit, at: top.firstIndex { hit.ranks(before: $0) } ?? top.count)
                        if top.count > limit {
                            top.removeLast()
                        }
                    }
                }
            }
        }
        return top.map { rows[$0.at] }
    }
}
