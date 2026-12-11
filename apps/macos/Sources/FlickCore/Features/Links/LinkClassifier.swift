import Foundation

/// What typed text points at.
public enum LinkTarget: Equatable, Sendable {
    /// An `http` or `https` URL, normalised.
    case url(String)
    /// An absolute path, with `~` and `$HOME` expanded.
    case path(String)

    /// The normalised text.
    public var text: String {
        switch self {
        case .url(let text), .path(let text): return text
        }
    }

    /// `url` or `path`, as carried in an item's payload.
    public var kind: String {
        switch self {
        case .url: return "url"
        case .path: return "path"
        }
    }
}

/// Decides whether typed text is a link or a path, a port of `classify` in `crates/features/src/links/mod.rs` with
/// Mac paths. Pure: no disk, no environment, no network.
public enum LinkClassifier {
    /// Longest text that is classified at all, and longest normalised target that is offered.
    public static let maxLength = 2048

    /// Top-level domains a bare domain may end in. File extensions that are also domains (`md`, `py`, `rs`, `sh`,
    /// `pl`, `zip`, `mov`) are left out on purpose so file names are not links.
    private static let tlds: Set<String> = [
        "com", "org", "net", "io", "dev", "app", "ai", "co", "in", "uk", "de", "fr", "us", "edu", "gov", "info", "me",
        "tv", "xyz", "tech", "cloud", "site", "online",
    ]

    /// Document, media and archive types a typed path may open directly. Every other file opens its folder instead,
    /// so apps, scripts and unknown types never run.
    private static let safeExtensions: Set<String> = [
        "pdf", "txt", "md", "rtf", "csv", "log", "json", "xml", "yaml", "yml", "toml", "ini", "doc", "docx", "xls",
        "xlsx", "ppt", "pptx", "odt", "ods", "odp", "epub", "png", "jpg", "jpeg", "gif", "webp", "bmp", "svg", "ico",
        "tif", "tiff", "heic", "mp3", "wav", "flac", "ogg", "m4a", "aac", "mp4", "mkv", "mov", "avi", "webm", "wmv",
        "zip", "7z", "rar", "tar", "gz",
    ]

    /// Characters never allowed in a path: they would break any quoting downstream.
    private static let badPathCharacters: Set<Character> = ["<", ">", "\"", "|", "?", "*"]

    /// Classifies `text` as a URL or a path. `home` is the user's home folder, for `~` and `$HOME`.
    public static func classify(_ text: String, home: String) -> LinkTarget? {
        // Control characters (newlines included) are checked before trimming so they cannot hide.
        if text.unicodeScalars.contains(where: { $0.properties.generalCategory == .control }) {
            return nil
        }
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        if trimmed.isEmpty || trimmed.utf8.count > maxLength {
            return nil
        }
        let found = classifyPath(trimmed, home: home).map(LinkTarget.path) ?? classifyURL(trimmed).map(LinkTarget.url)
        // Normalising can grow the text; a target `execute` would refuse to classify again is never offered.
        return found.flatMap { $0.text.utf8.count <= maxLength ? $0 : nil }
    }

    private static func classifyURL(_ text: String) -> String? {
        if text.contains(where: \.isWhitespace) || text.contains("\\") {
            return nil
        }
        let lower = text.lowercased()
        let explicit = lower.hasPrefix("http://") || lower.hasPrefix("https://")
        guard explicit || isBareDomain(text), let parts = URLComponents(string: explicit ? text : "https://" + text)
        else { return nil }
        let scheme = parts.scheme?.lowercased() ?? ""
        // `https://bank.com@evil.com` hides the real host; never offer it.
        guard ["http", "https"].contains(scheme), let host = parts.host?.lowercased(), !host.isEmpty,
            host.unicodeScalars.allSatisfy(\.isASCII), parts.user == nil, parts.password == nil
        else { return nil }
        var out = scheme + "://" + host
        if let port = parts.port, port != (scheme == "http" ? 80 : 443) {
            out += ":\(port)"
        }
        out += parts.percentEncodedPath.isEmpty ? "/" : parts.percentEncodedPath
        out += parts.percentEncodedQuery.map { "?" + $0 } ?? ""
        out += parts.percentEncodedFragment.map { "#" + $0 } ?? ""
        return out
    }

    /// `host[.host]*.tld[:port][/path][?query][#fragment]` with `tld` in the list.
    private static func isBareDomain(_ text: String) -> Bool {
        let authority = text.prefix { !"/?#".contains($0) }
        var host = authority
        if let colon = authority.firstIndex(of: ":") {
            host = authority[..<colon]
            let port = authority[authority.index(after: colon)...]
            if port.isEmpty || port.count > 5 || !port.allSatisfy({ $0.isASCII && $0.isNumber }) {
                return false
            }
        }
        let labels = host.split(separator: ".", omittingEmptySubsequences: false)
        func valid(_ label: Substring) -> Bool {
            !label.isEmpty && label.count <= 63 && !label.hasPrefix("-") && !label.hasSuffix("-")
                && label.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }
        }
        return labels.count >= 2 && labels.allSatisfy(valid) && tlds.contains(labels[labels.count - 1].lowercased())
    }

    private static func classifyPath(_ text: String, home: String) -> String? {
        var expanded = text
        for prefix in ["~", "${HOME}", "$HOME"] where text.hasPrefix(prefix + "/") {
            expanded = home + text.dropFirst(prefix.count)
            break
        }
        guard expanded.hasPrefix("/"), expanded.count > 1, !expanded.contains(where: badPathCharacters.contains),
            !expanded.split(separator: "/").contains("..")
        else { return nil }
        return expanded
    }

    /// True when the last name in `path` has an extension in the safe list. A pure string check, no disk access.
    public static func isSafeDocument(_ path: String) -> Bool {
        var trimmed = Substring(path)
        while trimmed.last == "/" { trimmed.removeLast() }
        let name = trimmed.split(separator: "/").last ?? ""
        guard let dot = name.lastIndex(of: ".") else { return false }
        return safeExtensions.contains(name[name.index(after: dot)...].lowercased())
    }

    /// What Enter opens for an existing canonical path: a folder or a safe document opens itself, any other file
    /// opens the folder that holds it. A package (`.app`, `.bundle`) counts as a file, so a link never runs an app.
    /// Pure, so the decision is testable without the shell.
    public static func openTarget(_ canonical: String, isDirectory: Bool, isPackage: Bool = false) -> String? {
        if (isDirectory && !isPackage) || isSafeDocument(canonical) {
            return canonical
        }
        let parent = (canonical as NSString).deletingLastPathComponent
        return parent.isEmpty ? nil : parent
    }
}
