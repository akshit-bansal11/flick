import Foundation

/// Plain Markdown file target: open, append one line, close. Blocking: call from a background queue.
public enum MarkdownFile {
    private static func expand(_ path: String) -> String {
        (path.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
    }

    /// Appends `line` and a newline to `path`, creating the file. Starts a new line first when the file does not end
    /// with one.
    public static func appendLine(_ path: String, _ line: String) throws {
        let manager = FileManager.default
        var lead = ""
        do {
            if manager.fileExists(atPath: path) {
                let reader = try FileHandle(forReadingFrom: URL(fileURLWithPath: path))
                defer { try? reader.close() }
                let size = try reader.seekToEnd()
                if size > 0 {
                    try reader.seek(toOffset: size - 1)
                    if try reader.read(upToCount: 1)?.first != 0x0A {
                        lead = "\n"
                    }
                }
            } else if !manager.createFile(atPath: path, contents: nil) {
                throw CaptureError.io("create")
            }
            let writer = try FileHandle(forWritingTo: URL(fileURLWithPath: path))
            defer { try? writer.close() }
            try writer.seekToEnd()
            try writer.write(contentsOf: Data((lead + line + "\n").utf8))
        } catch let error as CaptureError {
            throw error
        } catch {
            throw CaptureError.io("write")
        }
    }

    /// The configured file; its folder must already exist.
    static func target(_ file: String) throws -> String {
        let path = expand(file)
        if path.isEmpty {
            throw CaptureError.notConfigured("Set a Markdown file")
        }
        let folder = (path as NSString).deletingLastPathComponent
        var isFolder: ObjCBool = false
        let exists = FileManager.default.fileExists(atPath: folder, isDirectory: &isFolder) && isFolder.boolValue
        if !folder.isEmpty && !exists {
            throw CaptureError.notConfigured("The Markdown file's folder is missing")
        }
        return path
    }

    /// Appends `line` to the configured file.
    public static func append(_ file: String, _ line: String) throws {
        try appendLine(try target(file), line)
    }

    /// Checks the file can be appended to, without writing.
    public static func check(_ file: String) throws {
        let path = try target(file)
        var isFolder: ObjCBool = false
        if FileManager.default.fileExists(atPath: path, isDirectory: &isFolder),
            isFolder.boolValue || !FileManager.default.isWritableFile(atPath: path)
        {
            throw CaptureError.io("not writable")
        }
    }
}

/// Obsidian target: append a line to today's daily note by writing the Markdown file directly. Paths never leave
/// the vault.
public enum ObsidianNote {
    private static let defaultFormat = "YYYY-MM-DD"

    private static func bad(_ message: String) -> CaptureError { .notConfigured(message) }

    /// True for a relative path made only of normal components.
    static func isInside(_ relative: String) -> Bool {
        if relative.isEmpty {
            return true
        }
        if relative.hasPrefix("/") {
            return false
        }
        return relative.split(separator: "/").allSatisfy { $0 != "." && $0 != ".." }
    }

    /// Daily note file name for `date` from an Obsidian-style format (`YYYY`, `YY`, `MM`, `DD`).
    static func fileName(_ format: String, _ date: CivilDate) throws -> String {
        let trimmed = format.trimmingCharacters(in: .whitespacesAndNewlines)
        let pattern = trimmed.isEmpty ? defaultFormat : trimmed
        let name =
            pattern
            .replacingOccurrences(of: "YYYY", with: String(format: "%04d", date.year))
            .replacingOccurrences(of: "YY", with: String(format: "%02d", date.year % 100))
            .replacingOccurrences(of: "MM", with: String(format: "%02d", date.month))
            .replacingOccurrences(of: "DD", with: String(format: "%02d", date.day))
        if name.isEmpty || !isInside(name) || name.contains(where: { "/\\:".contains($0) }) {
            throw bad("The daily note format is not a file name")
        }
        return name + ".md"
    }

    private static func vaultPath(_ vault: String) -> String {
        (vault.trimmingCharacters(in: .whitespacesAndNewlines) as NSString).expandingTildeInPath
    }

    private static func real(_ path: String) -> String {
        URL(fileURLWithPath: path).resolvingSymlinksInPath().path
    }

    private static func within(_ path: String, _ root: String) -> Bool {
        path == root || path.hasPrefix(root + "/")
    }

    /// Where the daily note for `date` lives. Checks the vault exists and the folder stays inside it.
    static func dailyPath(_ config: Config, _ date: CivilDate) throws -> String {
        let integrations = config.integrations
        let vault = vaultPath(integrations.obsidianVault)
        if vault.isEmpty {
            throw bad("Set your Obsidian vault folder")
        }
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: vault, isDirectory: &isFolder), isFolder.boolValue else {
            throw bad("The Obsidian vault folder does not exist")
        }
        let folder = integrations.obsidianDailyFolder.trimmingCharacters(in: .whitespacesAndNewlines)
        if !isInside(folder) {
            throw bad("The daily note folder must be inside the vault")
        }
        let name = try fileName(integrations.obsidianDailyNoteFormat, date)
        let base = folder.isEmpty ? vault : vault + "/" + folder
        return base + "/" + name
    }

    /// Creates the daily folder (the vault exists), confirms it resolves inside the vault, then appends.
    public static func append(_ config: Config, _ date: CivilDate, _ line: String) throws {
        let path = try dailyPath(config, date)
        let folder = (path as NSString).deletingLastPathComponent
        let vault = real(vaultPath(config.integrations.obsidianVault))
        let manager = FileManager.default
        let outside = bad("The daily note folder must be inside the vault")
        // Before creating anything: the deepest existing ancestor must already resolve inside the vault, so a
        // linked folder cannot make the folder creation write elsewhere.
        var existing = folder
        while !manager.fileExists(atPath: existing) && existing != "/" {
            existing = (existing as NSString).deletingLastPathComponent
        }
        if !within(real(existing), vault) {
            throw outside
        }
        do {
            try manager.createDirectory(atPath: folder, withIntermediateDirectories: true)
        } catch {
            throw CaptureError.io("create folder")
        }
        if !within(real(folder), vault) {
            throw outside
        }
        // The note itself must not be a link out of the vault.
        if (try? manager.destinationOfSymbolicLink(atPath: path)) != nil
            || (manager.fileExists(atPath: path) && !within(real(path), vault))
        {
            throw bad("The daily note is a link outside the vault")
        }
        try MarkdownFile.appendLine(path, line)
    }

    /// Checks the note's folder can be written, without writing.
    public static func check(_ config: Config, _ today: CivilDate) throws {
        let path = try dailyPath(config, today)
        let folder = (path as NSString).deletingLastPathComponent
        var isFolder: ObjCBool = false
        let probe =
            FileManager.default.fileExists(atPath: folder, isDirectory: &isFolder) && isFolder.boolValue
            ? folder : vaultPath(config.integrations.obsidianVault)
        if !FileManager.default.isWritableFile(atPath: probe) {
            throw CaptureError.io("not writable")
        }
    }
}
