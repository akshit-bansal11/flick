import Foundation

/// Reads the shared files under vectors/, which the Rust tests read too. The Rust crates are the reference.
enum Vectors {
    /// The rows of `name`: comments and blank lines dropped, fields split on `|` and trimmed, `{+}` removed and
    /// `\n` turned into a newline.
    static func rows(_ name: String) throws -> [[String]] {
        let text = try String(contentsOf: url(name), encoding: .utf8)
        return text.split(whereSeparator: \.isNewline)
            .map { $0.trimmingCharacters(in: .whitespaces) }
            .filter { !$0.isEmpty && !$0.hasPrefix("#") }
            .map { line in
                line.split(separator: "|", omittingEmptySubsequences: false).map { field in
                    field.trimmingCharacters(in: .whitespaces)
                        .replacingOccurrences(of: "{+}", with: "")
                        .replacingOccurrences(of: "\\n", with: "\n")
                }
            }
    }

    /// The file `vectors/<name>`, found by walking up from this source file.
    static func url(_ name: String) throws -> URL {
        var directory = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        while true {
            let candidate = directory.appendingPathComponent("vectors").appendingPathComponent(name)
            if FileManager.default.fileExists(atPath: candidate.path) {
                return candidate
            }
            let parent = directory.deletingLastPathComponent()
            if parent.path == directory.path {
                throw CocoaError(.fileNoSuchFile)
            }
            directory = parent
        }
    }
}
