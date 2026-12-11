import Foundation

/// Result rows for files and folders.
enum FileItems {
    /// The row of the file or folder at `path`, built from the path alone (no disk access); a missing file is
    /// reported when it is opened. `score` is 0 for the home list.
    static func row(path: String, isDirectory: Bool, score: Float = 0) -> Item {
        let url = URL(fileURLWithPath: path)
        let name = url.lastPathComponent.isEmpty ? path : url.lastPathComponent
        return Item(
            id: "file:\(path)", kind: isDirectory ? .folder : .file, title: name,
            subtitle: url.deletingLastPathComponent().path, score: score, source: "files",
            actions: [.primary, .location, .copyPath], payload: .object(["path": .string(path)]))
    }
}
