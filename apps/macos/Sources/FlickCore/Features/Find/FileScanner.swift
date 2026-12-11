import Foundation

/// Walks the roots into a `FileStore`.
public enum FileScanner {
    private static let keys: [URLResourceKey] = [.isDirectoryKey, .isPackageKey, .contentModificationDateKey]

    /// Scans `roots`, leaving out hidden names (a dot first) and every folder `skip` excludes with its subtree.
    /// Packages (`.app`, `.pages`) are listed as files and not entered; links are not followed. `isCancelled` is
    /// asked every few hundred entries; a cancelled scan returns `nil`. Stops at `maxIndexedFiles` entries.
    public static func scan(roots: [FileRoot], skip: SkipMatcher, isCancelled: () -> Bool) -> FileStore? {
        var builder = FileStoreBuilder()
        for root in roots {
            if isCancelled() {
                return nil
            }
            guard let top = builder.push(name: root.path, parent: noParent, isDir: true, minutes: 0, root: root.id)
            else { break }
            let url = URL(fileURLWithPath: root.path, isDirectory: true)
            guard
                let walker = FileManager.default.enumerator(
                    at: url, includingPropertiesForKeys: keys, options: [.skipsPackageDescendants],
                    errorHandler: { _, _ in true })
            else { continue }
            // The folder indexes on the way down to the current entry, and their names (the root's excluded).
            var chain: [UInt32] = [top]
            var folders: [String] = []
            for case let entry as URL in walker {
                if builder.count % 256 == 0 && isCancelled() {
                    return nil
                }
                let name = entry.lastPathComponent
                let level = walker.level
                chain.removeLast(max(chain.count - level, 0))
                folders.removeLast(max(folders.count - (level - 1), 0))
                guard chain.count == level, let parent = chain.last else { continue }
                let values = try? entry.resourceValues(forKeys: Set(keys))
                let isFolder = values?.isDirectory ?? false
                let isDir = isFolder && !(values?.isPackage ?? false)
                if name.hasPrefix(".") || (isDir && skip.excludes(parents: folders, name: name)) {
                    if isFolder {
                        walker.skipDescendants()
                    }
                    continue
                }
                let seconds = values?.contentModificationDate?.timeIntervalSince1970 ?? 0
                let minutes = UInt32(clamping: Int(max(seconds, 0) / 60))
                let pushed = builder.push(name: name, parent: parent, isDir: isDir, minutes: minutes, root: root.id)
                guard let index = pushed else { return builder.finish(roots: roots) }
                if isDir {
                    chain.append(index)
                    folders.append(name)
                }
            }
        }
        return builder.finish(roots: roots)
    }
}
