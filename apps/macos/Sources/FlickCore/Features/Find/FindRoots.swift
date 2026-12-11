import Foundation

/// Which folders Find indexes.
public enum FindRoots {
    /// The folders of `mode`, in order: the named known folders under `home` ("Videos" is Movies on a Mac, and keeps
    /// its name as the label), the extra roots (`~` and `$HOME` expand), then, when `mode.includeDrives`, the
    /// mounted `volumes`. Folders that do not exist, repeats, and folders inside an earlier root are dropped; ids
    /// follow the order, and roots past 255 are discarded.
    public static func resolve(_ mode: FindMode, home: String, volumes: [String]) -> [FileRoot] {
        var wanted: [(path: String, label: String)] = []
        for name in mode.roots {
            if name.hasPrefix("/") {
                wanted.append((name, (name as NSString).lastPathComponent))
            } else {
                wanted.append((home + "/" + (name == "Videos" ? "Movies" : name), name))
            }
        }
        for extra in mode.extraRoots {
            if let path = expand(extra, home: home) {
                wanted.append((path, (path as NSString).lastPathComponent))
            }
        }
        if mode.includeDrives {
            wanted += volumes.map { ($0, ($0 as NSString).lastPathComponent) }
        }
        var roots: [FileRoot] = []
        for (path, label) in wanted where roots.count < 256 {
            var isFolder: ObjCBool = false
            guard FileManager.default.fileExists(atPath: path, isDirectory: &isFolder), isFolder.boolValue else {
                continue
            }
            if roots.contains(where: { path == $0.path || path.hasPrefix($0.path + "/") }) {
                continue
            }
            roots.append(FileRoot(id: UInt8(roots.count), path: path, label: label))
        }
        return roots
    }

    /// An absolute path from a user entry: a leading `~`, `$HOME` or `${HOME}` becomes `home`. `nil` for anything
    /// not absolute afterwards or holding `..`.
    static func expand(_ entry: String, home: String) -> String? {
        var text = entry.trimmingCharacters(in: .whitespacesAndNewlines)
        for prefix in ["~", "${HOME}", "$HOME"] where text == prefix || text.hasPrefix(prefix + "/") {
            text = home + text.dropFirst(prefix.count)
            break
        }
        guard text.hasPrefix("/"), !text.split(separator: "/").contains("..") else { return nil }
        return text.count > 1 && text.hasSuffix("/") ? String(text.dropLast()) : text
    }
}
