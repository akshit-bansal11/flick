import XCTest

@testable import FlickCore

private final class FakeHandle: FileWatchHandle, @unchecked Sendable {
    private let onStop: @Sendable () -> Void
    private let stopped = Locked(false)

    init(onStop: @escaping @Sendable () -> Void) {
        self.onStop = onStop
    }

    func stop() {
        let first = stopped.withLock { state -> Bool in
            let was = state
            state = true
            return !was
        }
        if first {
            onStop()
        }
    }
}

private final class FakeWatcher: FileWatcher, @unchecked Sendable {
    private let live = Locked(0)
    private let started = Locked(0)
    private let handler = Locked<(@Sendable ([FsEvent]) -> Void)?>(nil)

    var liveStreams: Int { live.withLock { $0 } }
    var startedStreams: Int { started.withLock { $0 } }

    func watch(_ paths: [String], onEvents: @escaping @Sendable ([FsEvent]) -> Void) -> FileWatchHandle? {
        live.withLock { $0 += 1 }
        started.withLock { $0 += 1 }
        handler.withLock { $0 = onEvents }
        return FakeHandle { [live] in live.withLock { $0 -= 1 } }
    }

    func send(_ events: [FsEvent]) {
        handler.withLock { $0 }?(events)
    }
}

final class FindTests: XCTestCase {
    private var directories: [URL] = []

    override func tearDown() {
        for directory in directories {
            try? FileManager.default.removeItem(at: directory)
        }
        directories = []
        super.tearDown()
    }

    /// A temp folder holding `files` (paths relative to it; a trailing `/` makes a folder).
    private func tree(_ files: [String]) throws -> String {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("flick-find-\(UUID())")
        directories.append(root)
        for file in files {
            let url = root.appendingPathComponent(file)
            if file.hasSuffix("/") {
                try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
            } else {
                try FileManager.default.createDirectory(
                    at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try Data("x".utf8).write(to: url)
            }
        }
        return root.path
    }

    private func store(_ rows: [(name: String, parent: Int?, dir: Bool, minutes: UInt32)]) -> FileStore {
        var builder = FileStoreBuilder()
        for row in rows {
            _ = builder.push(
                name: row.name, parent: row.parent.map { UInt32($0) } ?? noParent, isDir: row.dir,
                minutes: row.minutes, root: 0)
        }
        return builder.finish(roots: [FileRoot(id: 0, path: "/r", label: "r")])
    }

    // MARK: skip rules

    func testSkipPatternsMatchTheLastFolderNamesIgnoringCase() {
        let skip = SkipMatcher(entries: ["node_modules", "*cache*", #"target\*\deps"#, "target/*/build"])
        XCTAssertTrue(skip.excludes(parents: ["p"], name: "node_modules"))
        XCTAssertTrue(skip.excludes(parents: ["p"], name: "NODE_MODULES"))
        XCTAssertFalse(skip.excludes(parents: ["p"], name: "node_modules2"))
        XCTAssertTrue(skip.excludes(parents: ["x"], name: "MyCache2"))
        XCTAssertTrue(skip.excludes(parents: [], name: "cache"))
        XCTAssertFalse(skip.excludes(parents: [], name: "cash"))
        XCTAssertTrue(skip.excludes(parents: ["w", "target", "debug"], name: "deps"))
        XCTAssertTrue(skip.excludes(parents: ["w", "target", "release"], name: "build"))
        XCTAssertFalse(skip.excludes(parents: ["w", "target"], name: "release"))
        XCTAssertFalse(skip.excludes(parents: ["w"], name: "deps"))
        XCTAssertFalse(skip.excludes(parents: ["w", "other", "debug"], name: "deps"))
    }

    func testUnusableAndDriveEntriesExcludeNothing() {
        let skip = SkipMatcher(entries: ["", "  ", "*", "**", #"a\\b"#, "E:\\", #"D:\Games"#, "c:"])
        for name in ["a", "b", "Games", "anything", "E:"] {
            XCTAssertFalse(skip.excludes(parents: ["x"], name: name), name)
        }
    }

    func testTheBuiltinListCoversTheMacFolders() {
        let skip = SkipMatcher(entries: SkipMatcher.builtin)
        for name in ["node_modules", ".git", "Library", "site-packages"] {
            XCTAssertTrue(skip.excludes(parents: ["me"], name: name), name)
        }
        XCTAssertTrue(skip.excludes(parents: ["w", "target", "debug"], name: "incremental"))
    }

    func testAWildcardPatternIsLinear() {
        let skip = SkipMatcher(entries: [String(repeating: "*a", count: 120) + "b"])
        let name = String(repeating: "a", count: 250)
        XCTAssertFalse(skip.excludes(parents: [], name: name))
        XCTAssertTrue(SkipMatcher.glob("*a*a*a*b", "xaxaxab"))
        XCTAssertFalse(SkipMatcher.glob("*a*a*a*b", "aaaa"))
        XCTAssertTrue(SkipMatcher.glob("a*b*c", "abxbc"))
        XCTAssertFalse(SkipMatcher.glob("a*b*c", "acb"))
        XCTAssertTrue(SkipMatcher.glob("ab*", "ab"))
        XCTAssertFalse(SkipMatcher.glob("*ab*b", "ab"))
    }

    // MARK: roots

    func testRootsAreTheKnownFoldersThatExistWithVideosMeaningMovies() throws {
        let home = try tree(["Desktop/", "Documents/", "Movies/", "Projects/", "Projects/inner/", "Volume/"])
        var mode = FindMode()
        mode.includeDrives = false
        mode.extraRoots = [
            "~/Projects", "$HOME/Projects/inner", "$HOME/Missing", "relative", "/nope/../x", home + "/Projects/",
        ]
        let roots = FindRoots.resolve(mode, home: home, volumes: [])
        XCTAssertEqual(roots.map(\.label), ["Desktop", "Documents", "Videos", "Projects"])
        XCTAssertEqual(roots.map(\.path), ["Desktop", "Documents", "Movies", "Projects"].map { home + "/" + $0 })
        XCTAssertEqual(roots.map(\.id), [0, 1, 2, 3])
        mode.includeDrives = true
        let withVolume = FindRoots.resolve(mode, home: home, volumes: [home + "/Volume", home + "/Gone"])
        XCTAssertEqual(withVolume.last?.label, "Volume")
        XCTAssertEqual(withVolume.count, 5)
    }

    // MARK: scanning

    func testTheScanSkipsHiddenAndExcludedFoldersAndKeepsParentsFirst() throws {
        let root = try tree([
            "a.txt", ".hidden.txt", "b/c.pdf", "node_modules/x.js", "Library/y.txt", "sub/.git/config",
            "sub/deep/inner.md", "target/debug/deps/z.rlib", "target/debug/keep.txt",
        ])
        let found = try XCTUnwrap(
            FileScanner.scan(
                roots: [FileRoot(id: 0, path: root, label: "t")], skip: SkipMatcher(entries: SkipMatcher.builtin),
                isCancelled: { false }))
        let paths = Set((0..<found.count).map { found.path($0) })
        XCTAssertEqual(
            paths,
            Set(
                [
                    "", "/a.txt", "/b", "/b/c.pdf", "/sub", "/sub/deep", "/sub/deep/inner.md", "/target",
                    "/target/debug", "/target/debug/keep.txt",
                ].map { root + $0 }))
        for at in 0..<found.count {
            if let parent = found.parent(at) {
                XCTAssertLessThan(parent, at)
            }
        }
        let sub = try XCTUnwrap((0..<found.count).first { found.name($0) == "sub" })
        let pdf = try XCTUnwrap((0..<found.count).first { found.name($0) == "c.pdf" })
        XCTAssertTrue(found.isDirectory(sub))
        XCTAssertEqual(found.parentPath(pdf), root + "/b")
    }

    func testACancelledScanReturnsNil() throws {
        let root = try tree(["a.txt"])
        let found = FileScanner.scan(
            roots: [FileRoot(id: 0, path: root, label: "t")], skip: SkipMatcher(entries: []), isCancelled: { true })
        XCTAssertNil(found)
    }

    // MARK: snapshot

    func testTheSnapshotRoundTripsAndDamagedDataIsRefused() throws {
        let original = store([
            (name: "/r", parent: nil, dir: true, minutes: 0), (name: "é.txt", parent: 0, dir: false, minutes: 9),
            (name: "sub", parent: 0, dir: true, minutes: 5), (name: "n.md", parent: 2, dir: false, minutes: 7),
        ])
        let data = FileSnapshot.encode(original)
        let back = try XCTUnwrap(FileSnapshot.decode(data))
        XCTAssertEqual(back.roots, original.roots)
        XCTAssertEqual((0..<back.count).map { back.path($0) }, (0..<original.count).map { original.path($0) })
        XCTAssertEqual(back.modifiedMinutes(3), 7)
        XCTAssertTrue(back.isDirectory(2))
        var wrongVersion = data
        wrongVersion[4] = 99
        XCTAssertNil(FileSnapshot.decode(wrongVersion))
        XCTAssertNil(FileSnapshot.decode(Data("FLKI".utf8)))
        XCTAssertNil(FileSnapshot.decode(data.dropLast(5)))
        XCTAssertNil(FileSnapshot.decode(Data()))
    }

    // MARK: queries

    private var sample: FileStore {
        store([
            (name: "/r", parent: nil, dir: true, minutes: 0),
            (name: "invoice.pdf", parent: 0, dir: false, minutes: 100),
            (name: "Invoices", parent: 0, dir: true, minutes: 50),
            (name: "photo.JPG", parent: 0, dir: false, minutes: 300),
            (name: "notes.md", parent: 2, dir: false, minutes: 200),
            (name: "résumé.pdf", parent: 0, dir: false, minutes: 10),
        ])
    }

    private func titles(_ hits: [FileHit]) -> [String] { hits.map(\.name) }

    func testLettersInOrderFindTheFile() {
        let index = FileIndex()
        index.replace(sample)
        XCTAssertEqual(Set(titles(index.find(FindQuery(text: "invce"))).prefix(2)), ["invoice.pdf", "Invoices"])
        XCTAssertEqual(titles(index.find(FindQuery(text: "resume"))), ["résumé.pdf"])
        XCTAssertTrue(index.find(FindQuery(text: "zzz")).isEmpty)
        XCTAssertTrue(index.find(FindQuery(text: "")).isEmpty, "no text and no filter finds nothing")
        let hit = index.find(FindQuery(text: "notes")).first
        XCTAssertEqual(hit?.path, "/r/Invoices/notes.md")
        XCTAssertEqual(hit?.parent, "/r/Invoices")
    }

    func testFiltersAndRecencyOrder() {
        let index = FileIndex()
        index.replace(sample)
        XCTAssertEqual(titles(index.find(FindQuery(exts: ["PDF"]))), ["invoice.pdf", "résumé.pdf"])
        XCTAssertEqual(titles(index.find(FindQuery(dirsOnly: true))), ["Invoices", "/r"])
        XCTAssertEqual(
            titles(index.find(FindQuery(modifiedAfter: 150 * 60))), ["photo.JPG", "notes.md"], "newest first")
        XCTAssertEqual(
            titles(index.find(FindQuery(modifiedBefore: 100 * 60))), ["invoice.pdf", "Invoices", "résumé.pdf", "/r"])
        XCTAssertEqual(titles(index.find(FindQuery(text: "in", exts: ["pdf"]))), ["invoice.pdf"])
        XCTAssertEqual(index.find(FindQuery(text: "i", limit: 1)).count, 1)
        XCTAssertTrue(index.find(FindQuery(text: "invoice", root: 7)).isEmpty)
    }

    func testTheOverlayAddsAndHidesEntries() {
        let index = FileIndex()
        index.replace(sample)
        index.apply([.upsert(path: "/r/new-invoice.txt", isDir: false, minutes: 500, root: 0)])
        let found = Set(titles(index.find(FindQuery(text: "invoice"))))
        XCTAssertEqual(found, ["invoice.pdf", "Invoices", "new-invoice.txt"])
        index.apply([.remove(path: "/r/invoice.pdf"), .remove(path: "/r/Invoices")])
        XCTAssertEqual(titles(index.find(FindQuery(text: "invoice"))), ["new-invoice.txt"])
        XCTAssertTrue(index.find(FindQuery(text: "notes")).isEmpty, "everything under a removed folder is hidden")
        index.apply([.remove(path: "/r/new-invoice.txt")])
        XCTAssertTrue(index.find(FindQuery(text: "invoice")).isEmpty)
        XCTAssertEqual(index.pendingChanges, 3)
        index.replace(sample)
        XCTAssertEqual(index.pendingChanges, 0)
        XCTAssertEqual(titles(index.find(FindQuery(text: "invce"))).first, "invoice.pdf")
    }

    func testAChangedFileReplacesItsStoreCopy() {
        let index = FileIndex()
        index.replace(sample)
        index.apply([.upsert(path: "/r/invoice.pdf", isDir: false, minutes: 900, root: 0)])
        let hits = index.find(FindQuery(text: "invoice.pdf"))
        XCTAssertEqual(hits.filter { $0.path == "/r/invoice.pdf" }.count, 1)
        XCTAssertEqual(hits.first { $0.path == "/r/invoice.pdf" }?.modified, 900 * 60)
    }

    func testTheLetterSetNeverRulesOutAMatch() {
        for (name, query) in [("Résumé.pdf", "resume"), ("Report-2024.xlsx", "rpt24")] {
            let found = FileIndex()
            var builder = FileStoreBuilder()
            _ = builder.push(name: name, parent: noParent, isDir: false, minutes: 1, root: 0)
            found.replace(builder.finish(roots: []))
            XCTAssertEqual(titles(found.find(FindQuery(text: query))), [name], query)
        }
    }

    // MARK: watcher events

    func testAnEventBecomesAChangeOrANoOp() throws {
        let root = try tree(["a.txt", "dir/b.md", "node_modules/x.js", ".secret"])
        let roots = [FileRoot(id: 3, path: root, label: "t")]
        let skip = SkipMatcher(entries: SkipMatcher.builtin)
        func change(_ path: String) -> FileChange? { FindFeature.change(for: path, roots: roots, skip: skip) }
        guard case .upsert(let path, let isDir, _, let id)? = change(root + "/a.txt") else {
            return XCTFail("an existing file is an upsert")
        }
        XCTAssertEqual(path, root + "/a.txt")
        XCTAssertFalse(isDir)
        XCTAssertEqual(id, 3)
        guard case .upsert(_, let folder, _, _)? = change(root + "/dir") else {
            return XCTFail("a folder is an upsert")
        }
        XCTAssertTrue(folder)
        XCTAssertEqual(change(root + "/gone.txt"), .remove(path: root + "/gone.txt"))
        XCTAssertNil(change(root + "/.secret"))
        XCTAssertNil(change(root + "/node_modules/x.js"))
        XCTAssertNil(change(root + "/node_modules"))
        XCTAssertNil(change(root))
        XCTAssertNil(change("/elsewhere/a.txt"))
        XCTAssertNil(change(root + "x/a.txt"))
    }

    // MARK: lifecycle

    private func config(root: String) -> Config {
        var config = Config()
        config.modes.find.roots = [root]
        config.modes.find.includeDrives = false
        return config
    }

    func testStartScansWatchesAndStopLeavesNothingRunning() async throws {
        let root = try tree(["invoice.pdf", "dir/notes.md"])
        let snapshot = FileManager.default.temporaryDirectory.appendingPathComponent("flick-index-\(UUID()).bin")
        defer { try? FileManager.default.removeItem(at: snapshot) }
        let watcher = FakeWatcher()
        let opener = FakeOpener()
        let feature = FindFeature(
            opener: opener,
            environment: FindFeature.Environment(home: "/nonexistent", snapshotFile: snapshot, watcher: watcher))
        let scope = TaskScope()
        let ctx = FeatureCtx(config: ConfigBox(config(root: root)), store: nil, events: NullEvents(), tasks: scope)
        let registry = Registry()
        await registry.register(feature)
        await registry.applyConfig(ctx.config.current, ctx)
        let scanned = await eventually { feature.index.count >= 4 }
        XCTAssertTrue(scanned)
        let saved = await eventually { FileManager.default.fileExists(atPath: snapshot.path) }
        XCTAssertTrue(saved)
        XCTAssertEqual(watcher.liveStreams, 1)

        let typed = Input(raw: "/invce", text: "invce", mode: .find, seq: 1)
        XCTAssertTrue(feature.query(typed).isEmpty, "nothing before prepare")
        await feature.prepare(typed)
        let row = try XCTUnwrap(feature.query(typed).first)
        XCTAssertEqual(row.title, "invoice.pdf")
        XCTAssertEqual(row.kind, .file)
        XCTAssertEqual(row.source, "files")
        XCTAssertEqual(row.id, "file:\(root)/invoice.pdf")
        XCTAssertTrue(feature.query(Input(raw: "invce", text: "invce", mode: .command, seq: 2)).isEmpty)

        let fresh = root + "/fresh-report.txt"
        try Data("x".utf8).write(to: URL(fileURLWithPath: fresh))
        watcher.send([FsEvent(path: fresh)])
        XCTAssertEqual(feature.index.find(FindQuery(text: "fresh")).map(\.path), [fresh])

        _ = try await feature.execute(row, Action(kind: .primary))
        _ = try await feature.execute(row, Action(kind: .location))
        _ = try await feature.execute(row, Action(kind: .copyPath))
        XCTAssertEqual(
            opener.calls, ["open \(root)/invoice.pdf", "reveal \(root)/invoice.pdf", "copy \(root)/invoice.pdf"])

        await registry.stopAll()
        XCTAssertEqual(watcher.liveStreams, 0, "stop ends the stream")
        XCTAssertEqual(scope.active, 0)
        XCTAssertEqual(feature.index.count, 0)
        XCTAssertTrue(feature.query(typed).isEmpty)
    }

    func testTurningFindOffInConfigStartsNothing() async throws {
        let watcher = FakeWatcher()
        let feature = FindFeature(
            opener: FakeOpener(), environment: FindFeature.Environment(home: "/nonexistent", watcher: watcher))
        var off = Config()
        off.modes.find.enabled = false
        let scope = TaskScope()
        let ctx = FeatureCtx(config: ConfigBox(off), store: nil, events: NullEvents(), tasks: scope)
        let registry = Registry()
        await registry.register(feature)
        await registry.applyConfig(off, ctx)
        XCTAssertEqual(scope.active, 0)
        XCTAssertEqual(watcher.startedStreams, 0)
        await registry.stopAll()
    }

    // MARK: budget

    /// Synthetic paths shaped like a home folder: thousands of folders of a hundred files each.
    private func synthetic(files: Int) -> FileStore {
        let words = [
            "invoice", "report", "photo", "notes", "budget", "meeting", "holiday", "draft", "final", "plan", "image",
            "scan", "resume", "contract", "design", "backup", "archive", "summary", "project", "review", "screenshot",
            "export", "data", "letter", "ticket", "receipt", "slides", "video", "music", "song",
        ]
        let kinds = ["pdf", "docx", "png", "jpg", "txt", "md", "xlsx", "mp4", "zip", "csv"]
        var seed: UInt64 = 0x2545_F491_4F6C_DD1D
        func next(_ bound: Int) -> Int {
            seed = seed &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((seed >> 33) % UInt64(bound))
        }
        var builder = FileStoreBuilder()
        _ = builder.push(name: "/Users/me", parent: noParent, isDir: true, minutes: 0, root: 0)
        var folders: [UInt32] = []
        for at in 0..<(files / 100) {
            let name = "\(words[next(words.count)])-\(words[next(words.count)])-\(at)"
            if let index = builder.push(name: name, parent: 0, isDir: true, minutes: UInt32(next(1_000_000)), root: 0) {
                folders.append(index)
            }
        }
        for at in 0..<files {
            let name = "\(words[next(words.count)])_\(words[next(words.count)])_\(at).\(kinds[next(kinds.count)])"
            _ = builder.push(
                name: name, parent: folders[next(folders.count)], isDir: false, minutes: UInt32(next(1_000_000)),
                root: 0)
        }
        return builder.finish(roots: [FileRoot(id: 0, path: "/Users/me", label: "me")])
    }

    func testFindMatchSpeedOver300kPaths() {
        let debug = _isDebugAssertConfiguration()
        let count = debug ? 20_000 : 300_000
        let big = synthetic(files: count)
        let queries = [
            "invoice", "rpt 2023", "img", "q4 plan", "photo jpg", "holiday", "ns", "resume pdf", "bdgt", "e",
        ]
        var times: [Double] = []
        for round in 0..<(queries.count * 4) {
            let query = FindQuery(text: queries[round % queries.count], limit: 20)
            times.append(milliseconds { _ = FileIndex.run(query, store: big, overlay: FileOverlay()) })
        }
        let budget = debug ? 250.0 : 25.0
        let p95 = percentile95(times)
        print("bench: find p95 \(p95) ms over \(big.count) paths (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
