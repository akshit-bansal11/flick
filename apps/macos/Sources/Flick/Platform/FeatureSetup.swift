import FlickCore
import Foundation

/// Drops the events features emit: nothing in the Mac app listens yet (the Settings window is milestone 8).
struct DiscardEvents: EventSink {
    func emit(_ name: String, payload: JSONValue) {}
}

/// Registers every built feature with its Mac platform classes. Which of them run is the config's decision
/// (`Registry.applyConfig`).
enum FeatureSetup {
    /// Adds the features to `registry`, in the order their rows are listed on a score tie.
    static func register(in registry: Registry, paths: Paths) async {
        let opener = SystemOpener()
        let home = paths.home.path
        let support = paths.supportDirectory
        let find = FindFeature(
            opener: opener,
            environment: FindFeature.Environment(
                home: home, snapshotFile: support.appendingPathComponent("index-files.bin"),
                volumes: { FeatureSetup.externalVolumes() }, watcher: FsEvents()))
        let features: [Feature] = [
            AppsFeature(
                catalog: ApplicationsCatalog(home: home), opener: opener,
                cacheFile: support.appendingPathComponent("apps.json")),
            find,
            NlFindFeature(index: find.index, opener: opener, home: home),
            SysCmdFeature(exec: MacPower()),
            WebFeature(opener: opener),
            PortsFeature(os: MacProcesses()),
            MediaFeature(backend: MacMediaKeys(), opener: opener),
            CaptureFeature(transport: HttpTransport(), secrets: CaptureKeychain()),
            LinksFeature(opener: opener, home: home),
            SysSettingsFeature(opener: SystemSettingsOpener(), appearance: SystemAppearance()),
        ]
        for feature in features {
            await registry.register(feature)
        }
    }

    /// The mounted volumes that are not the startup disk: external and network drives under /Volumes.
    private static func externalVolumes() -> [String] {
        let keys: [URLResourceKey] = [.volumeIsInternalKey]
        let mounted =
            FileManager.default.mountedVolumeURLs(includingResourceValuesForKeys: keys, options: [.skipHiddenVolumes])
            ?? []
        return mounted.filter { url in
            url.path.hasPrefix("/Volumes/") && (try? url.resourceValues(forKeys: Set(keys)).volumeIsInternal) != true
        }.map(\.path)
    }
}
