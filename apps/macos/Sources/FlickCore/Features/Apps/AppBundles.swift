import Foundation

/// One installed application.
public struct AppEntry: Codable, Equatable, Sendable {
    /// Name shown in the list.
    public var name: String
    /// Path of the `.app` bundle.
    public var path: String
    /// `CFBundleIdentifier`, when the bundle names one.
    public var bundleId: String?

    /// An entry with these values.
    public init(name: String, path: String, bundleId: String? = nil) {
        self.name = name
        self.path = path
        self.bundleId = bundleId
    }
}

/// One entry of a folder listing.
public struct AppFolderEntry: Equatable, Sendable {
    /// File or folder name.
    public var name: String
    /// True for a folder (a link to a folder counts).
    public var isFolder: Bool

    /// An entry with these values.
    public init(name: String, isFolder: Bool) {
        self.name = name
        self.isFolder = isFolder
    }
}

/// The folders on disk, as `AppBundles` walks them. Tests pass a literal listing.
public protocol AppFolders: Sendable {
    /// The entries of the folder at `path`, or `nil` when it cannot be read.
    func entries(in path: String) -> [AppFolderEntry]?
}

/// Which `.app` bundles this Mac offers and what each is called. The rules live here, away from `FileManager`, so
/// they are tests over literal listings (as `AppBundles` of Edgepad); the app only supplies the folders and each
/// bundle's Info.plist.
public enum AppBundles {
    /// The folders apps live in, in the order they win a duplicate.
    public static func roots(home: String) -> [String] {
        let user = home.hasSuffix("/") ? String(home.dropLast()) : home
        return [
            "/Applications",
            "/System/Applications",
            "/Applications/Utilities",
            "/System/Applications/Utilities",
            user + "/Applications",
        ]
    }

    /// A folder name that is an application bundle: ends in `.app`, whatever its case, has a name before that, and
    /// is not hidden.
    public static func isBundleName(_ name: String) -> Bool {
        name.count > 4 && !name.hasPrefix(".") && name.lowercased().hasSuffix(".app")
    }

    /// Whether `path` lies inside another bundle (a helper app in `Foo.app/Contents/Library`): a part of an app,
    /// not an app.
    public static func isNested(_ path: String) -> Bool {
        path.split(separator: "/").dropLast().contains { isBundleName(String($0)) }
    }

    /// The name shown: the bundle's display name, else its name, else the file name without `.app`. Blank ones count
    /// as missing.
    public static func name(fileName: String, displayName: String?, bundleName: String?) -> String {
        for candidate in [displayName, bundleName] {
            if let text = candidate?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty {
                return text
            }
        }
        return isBundleName(fileName) ? String(fileName.dropLast(4)) : fileName
    }

    /// The `.app` bundles directly in each root and one folder level below it, never inside another bundle, once
    /// each. A bundle is not entered, and nothing is read deeper than the second level, so a loop of links cannot
    /// go on. `canonical` names the file a path really is, so a bundle reached through two links counts once; the
    /// first path found is the one kept.
    public static func bundlePaths(
        roots: [String], folders: AppFolders, canonical: (String) -> String = { $0 }
    ) -> [String] {
        var seen = Set<String>()
        var found: [String] = []

        func take(_ path: String) {
            if !isNested(path), seen.insert(canonical(path)).inserted {
                found.append(path)
            }
        }

        for root in roots {
            for entry in sorted(folders.entries(in: root)) where entry.isFolder && !entry.name.hasPrefix(".") {
                let path = join(root, entry.name)
                if isBundleName(entry.name) {
                    take(path)
                    continue
                }
                for inner in sorted(folders.entries(in: path)) where inner.isFolder && isBundleName(inner.name) {
                    take(join(path, inner.name))
                }
            }
        }
        return found
    }

    /// The apps on offer, sorted by name (then path) so the list does not depend on the order the disk lists them.
    /// `info` reads a bundle's Info.plist for its display name, bundle name and identifier.
    public static func scan(
        roots: [String],
        folders: AppFolders,
        info: (String) -> (display: String?, bundle: String?, id: String?),
        canonical: (String) -> String = { $0 }
    ) -> [AppEntry] {
        let apps = bundlePaths(roots: roots, folders: folders, canonical: canonical).map { path in
            let read = info(path)
            let file = path.split(separator: "/").last.map(String.init) ?? path
            let shown = name(fileName: file, displayName: read.display, bundleName: read.bundle)
            return AppEntry(name: shown, path: path, bundleId: read.id)
        }
        return apps.sorted {
            let (left, right) = ($0.name.lowercased(), $1.name.lowercased())
            return left != right ? left < right : $0.path < $1.path
        }
    }

    private static func sorted(_ entries: [AppFolderEntry]?) -> [AppFolderEntry] {
        (entries ?? []).sorted { $0.name < $1.name }
    }

    private static func join(_ folder: String, _ name: String) -> String {
        folder.hasSuffix("/") ? folder + name : folder + "/" + name
    }
}
