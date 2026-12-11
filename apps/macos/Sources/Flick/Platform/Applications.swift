import FlickCore
import Foundation

/// The application folders as `AppBundles` walks them. A link to a folder counts as a folder, so an app linked into
/// /Applications from another volume is found.
struct DiskFolders: AppFolders {
    func entries(in path: String) -> [AppFolderEntry]? {
        let manager = FileManager.default
        guard let names = try? manager.contentsOfDirectory(atPath: path) else { return nil }
        return names.map { name in
            var isFolder: ObjCBool = false
            let exists = manager.fileExists(atPath: path + "/" + name, isDirectory: &isFolder)
            return AppFolderEntry(name: name, isFolder: exists && isFolder.boolValue)
        }
    }
}

/// The installed apps, read from this Mac's application folders. The rules for which bundles count and what they
/// are called are `AppBundles`, tested on literal listings; this adds the disk and each bundle's Info.plist. Both
/// calls are blocking and run on a background queue (`AppsFeature`).
struct ApplicationsCatalog: AppCatalog {
    private let roots: [String]

    init(home: String = NSHomeDirectory()) {
        roots = AppBundles.roots(home: home)
    }

    func stamps() -> [AppRootStamp] {
        roots.map { root in
            let modified = (try? FileManager.default.attributesOfItem(atPath: root)[.modificationDate]) as? Date
            return AppRootStamp(path: root, mtime: modified?.timeIntervalSince1970 ?? 0)
        }
    }

    func scan() -> [AppEntry] {
        AppBundles.scan(
            roots: roots, folders: DiskFolders(),
            info: { path in
                let bundle = Bundle(path: path)
                return (
                    display: bundle?.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String,
                    bundle: bundle?.object(forInfoDictionaryKey: "CFBundleName") as? String,
                    id: bundle?.bundleIdentifier
                )
            },
            canonical: { URL(fileURLWithPath: $0).resolvingSymlinksInPath().path })
    }
}
