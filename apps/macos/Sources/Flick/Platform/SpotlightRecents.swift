import FlickCore
import Foundation

/// Recently used files from Spotlight (`kMDItemLastUsedDate`) under the home folder, newest first. With Spotlight
/// indexing off the list is empty, so Open shows no recent rows. Paths stay on this Mac.
struct SpotlightRecents: RecentSource {
    func newest(_ limit: Int) async -> [RecentFile] {
        await withCheckedContinuation { continuation in
            DispatchQueue.main.async {
                MainActor.assumeIsolated { SpotlightRun.start(limit: limit, continuation) }
            }
        }
    }
}

/// One Spotlight query, run on the main thread (NSMetadataQuery needs a run loop). It keeps itself alive until the
/// first gathering ends or the timeout fires, then stops and answers once.
@MainActor
private final class SpotlightRun {
    /// How far back a file counts as recent.
    private static let window: TimeInterval = 90 * 24 * 60 * 60
    /// The Spotlight attribute of the last-used date (`NSMetadataItemLastUsedDateKey`).
    private static let lastUsed = "kMDItemLastUsedDate"
    /// Longest wait for Spotlight, in seconds.
    private static let timeout: TimeInterval = 10

    private let query = NSMetadataQuery()
    private let limit: Int
    private var done: CheckedContinuation<[RecentFile], Never>?
    private var observer: NSObjectProtocol?
    private var keepAlive: SpotlightRun?

    private init(limit: Int, done: CheckedContinuation<[RecentFile], Never>) {
        self.limit = limit
        self.done = done
    }

    static func start(limit: Int, _ done: CheckedContinuation<[RecentFile], Never>) {
        let run = SpotlightRun(limit: limit, done: done)
        run.keepAlive = run
        run.begin()
    }

    private func begin() {
        let since = Date(timeIntervalSinceNow: -SpotlightRun.window)
        query.predicate = NSPredicate(format: "%K >= %@", SpotlightRun.lastUsed, since as NSDate)
        query.searchScopes = [NSMetadataQueryUserHomeScope]
        query.sortDescriptors = [NSSortDescriptor(key: SpotlightRun.lastUsed, ascending: false)]
        observer = NotificationCenter.default.addObserver(
            forName: .NSMetadataQueryDidFinishGathering, object: query, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated { self?.finish() }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + SpotlightRun.timeout) { [weak self] in
            MainActor.assumeIsolated { self?.finish() }
        }
        if !query.start() {
            finish()
        }
    }

    /// Reads the newest results (apps left out) and answers; later calls do nothing.
    private func finish() {
        guard let done else { return }
        self.done = nil
        query.stop()
        if let observer {
            NotificationCenter.default.removeObserver(observer)
        }
        var files: [RecentFile] = []
        for at in 0..<query.resultCount where files.count < limit {
            guard let item = query.result(at: at) as? NSMetadataItem,
                let path = item.value(forAttribute: NSMetadataItemPathKey) as? String, !path.hasSuffix(".app")
            else { continue }
            let type = item.value(forAttribute: NSMetadataItemContentTypeKey) as? String
            files.append(RecentFile(path: path, isDirectory: type == "public.folder"))
        }
        done.resume(returning: files)
        keepAlive = nil
    }
}
