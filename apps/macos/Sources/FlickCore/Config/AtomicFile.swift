import Foundation

/// Writes a file so a reader sees the old content or the new content, never half of it.
public enum AtomicFile {
    /// Why a write failed.
    public struct WriteError: Error, Equatable, CustomStringConvertible {
        /// What failed, without file content.
        public let description: String
    }

    /// Writes `data` to `url`: into a sibling `.tmp` file with mode 0600, then renamed over `url`. The folder is
    /// created with mode 0700 when missing. A failed write removes the temp file and leaves `url` as it was.
    public static func write(_ data: Data, to url: URL, fileManager: FileManager = .default) throws {
        let directory = url.deletingLastPathComponent()
        try fileManager.createDirectory(
            at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let temp = url.appendingPathExtension("tmp")
        try? fileManager.removeItem(at: temp)
        guard fileManager.createFile(atPath: temp.path, contents: data, attributes: [.posixPermissions: 0o600]) else {
            throw WriteError(description: "could not create \(temp.lastPathComponent)")
        }
        if rename(temp.path, url.path) != 0 {
            let reason = String(cString: strerror(errno))
            try? fileManager.removeItem(at: temp)
            throw WriteError(description: "could not replace \(url.lastPathComponent): \(reason)")
        }
    }
}
