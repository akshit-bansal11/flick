import XCTest

@testable import FlickCore

private struct FakeFolders: AppFolders {
    let listing: [String: [AppFolderEntry]]

    func entries(in path: String) -> [AppFolderEntry]? { listing[path] }
}

private struct FakeCatalog: AppCatalog {
    let apps: [AppEntry]
    let current: [AppRootStamp]

    func stamps() -> [AppRootStamp] { current }
    func scan() -> [AppEntry] { apps }
}

private func folder(_ name: String) -> AppFolderEntry { AppFolderEntry(name: name, isFolder: true) }
private func file(_ name: String) -> AppFolderEntry { AppFolderEntry(name: name, isFolder: false) }

private func app(_ name: String) -> AppEntry {
    AppEntry(name: name, path: "/Applications/\(name).app", bundleId: "dev.test.\(name)")
}

private func input(_ text: String, _ mode: SearchMode = .command) -> Input {
    Input(raw: text, text: text, mode: mode, seq: 1)
}

final class AppsTests: XCTestCase {
    private let stamps = [AppRootStamp(path: "/Applications", mtime: 10)]

    // MARK: bundle rules

    func testRootsStartWithTheSystemFoldersAndEndWithTheUsers() {
        XCTAssertEqual(
            AppBundles.roots(home: "/Users/me/"),
            [
                "/Applications", "/System/Applications", "/Applications/Utilities",
                "/System/Applications/Utilities", "/Users/me/Applications",
            ])
    }

    func testBundleNamesAndNesting() {
        XCTAssertTrue(AppBundles.isBundleName("Safari.app"))
        XCTAssertTrue(AppBundles.isBundleName("Safari.APP"))
        XCTAssertFalse(AppBundles.isBundleName(".app"))
        XCTAssertFalse(AppBundles.isBundleName(".Hidden.app"))
        XCTAssertFalse(AppBundles.isBundleName("notes.txt"))
        XCTAssertTrue(AppBundles.isNested("/A/Foo.app/Contents/Library/Helper.app"))
        XCTAssertFalse(AppBundles.isNested("/Applications/Foo.app"))
    }

    func testNamePrefersDisplayNameThenBundleNameThenTheFile() {
        XCTAssertEqual(AppBundles.name(fileName: "a.app", displayName: "Shown", bundleName: "Other"), "Shown")
        XCTAssertEqual(AppBundles.name(fileName: "a.app", displayName: "  ", bundleName: "Other"), "Other")
        XCTAssertEqual(AppBundles.name(fileName: "a.app", displayName: nil, bundleName: ""), "a")
    }

    func testBundlePathsOverALiteralListing() {
        let folders = FakeFolders(listing: [
            "/Applications": [
                folder("Utilities"), folder("Safari.app"), file("notes.txt"), folder(".Hidden.app"), folder("Adobe"),
            ],
            "/Applications/Adobe": [folder("Photoshop.app"), file("readme")],
            "/Applications/Utilities": [folder("Terminal.app")],
            "/System/Applications": [folder("Calendar.app")],
            "/Users/me/Applications": [folder("Mine.app")],
        ])
        let found = AppBundles.bundlePaths(roots: AppBundles.roots(home: "/Users/me"), folders: folders)
        XCTAssertEqual(
            found,
            [
                "/Applications/Adobe/Photoshop.app", "/Applications/Safari.app",
                "/Applications/Utilities/Terminal.app", "/System/Applications/Calendar.app",
                "/Users/me/Applications/Mine.app",
            ])
    }

    func testABundleReachedThroughTwoLinksCountsOnce() {
        let folders = FakeFolders(listing: [
            "/Applications": [folder("Link.app"), folder("Real.app")]
        ])
        let found = AppBundles.bundlePaths(
            roots: ["/Applications"], folders: folders,
            canonical: { $0.hasSuffix("Link.app") ? "/Applications/Real.app" : $0 })
        XCTAssertEqual(found, ["/Applications/Link.app"])
    }

    func testScanSortsByNameIgnoringCase() {
        let folders = FakeFolders(listing: ["/Applications": [folder("b.app"), folder("A.app"), folder("c.app")]])
        let apps = AppBundles.scan(
            roots: ["/Applications"], folders: folders,
            info: { path in (display: nil, bundle: path.hasSuffix("c.app") ? "Alpha" : nil, id: "id") })
        XCTAssertEqual(apps.map(\.name), ["A", "Alpha", "b"])
        XCTAssertEqual(apps.first?.bundleId, "id")
    }

    // MARK: index and cache

    func testTheCacheRoundTripsAndOtherDataIsRefused() throws {
        let index = AppIndex(apps: [app("Safari"), app("Notes")], stamps: stamps)
        let back = try XCTUnwrap(AppIndex(decoding: index.encoded()))
        XCTAssertEqual(back.apps, index.apps)
        XCTAssertEqual(back.stamps, stamps)
        XCTAssertNil(AppIndex(decoding: Data("not json".utf8)))
        XCTAssertNil(AppIndex(decoding: Data(#"{"version":2,"stamps":[],"apps":[]}"#.utf8)))
    }

    func testAChangedRootStampMakesTheIndexStale() {
        let index = AppIndex(apps: [], stamps: stamps)
        XCTAssertFalse(index.isStale(against: stamps))
        XCTAssertTrue(index.isStale(against: [AppRootStamp(path: "/Applications", mtime: 11)]))
        XCTAssertTrue(index.isStale(against: []))
    }

    func testTheIndexFindsAnAppByItsPath() {
        let index = AppIndex(apps: [app("Safari")], stamps: [])
        XCTAssertEqual(index.app(at: "/Applications/Safari.app")?.name, "Safari")
        XCTAssertNil(index.app(at: "/Applications/Gone.app"))
    }

    // MARK: matching

    private func index(_ names: [String]) -> AppIndex {
        AppIndex(apps: names.map(app), stamps: stamps)
    }

    func testFuzzyNamesRankAndStayUnderTheCeiling() {
        let apps = index(["Safari", "Spotify", "Terminal", "Visual Studio Code", "Notes"])
        let matcher = FuzzyMatcher()
        XCTAssertEqual(AppsFeature.match("spo", in: apps, matcher: matcher).first?.title, "Spotify")
        XCTAssertEqual(AppsFeature.match("vsc", in: apps, matcher: matcher).first?.title, "Visual Studio Code")
        let exact = AppsFeature.match("Spotify", in: apps, matcher: matcher)
        XCTAssertEqual(exact.first?.title, "Spotify")
        XCTAssertEqual(try XCTUnwrap(exact.first).score, AppsFeature.ceiling, accuracy: 1e-6)
        for item in AppsFeature.match("s", in: apps, matcher: matcher) {
            XCTAssertLessThanOrEqual(item.score, AppsFeature.ceiling)
        }
    }

    func testOneWrongLetterFindsTheAppOnlyFromFourLetters() throws {
        let apps = index(["Spotify", "Notepad"])
        let matcher = FuzzyMatcher()
        for typo in ["spotfy", "spotifu"] {
            XCTAssertEqual(AppsFeature.match(typo, in: apps, matcher: matcher).first?.title, "Spotify", typo)
        }
        // "spotfy" is still a fuzzy hit (letters in order); only "spotifu" needs the one-edit fallback, which scores
        // 0.3 of the ceiling, as in crates/features/src/search.rs.
        let fallback = try XCTUnwrap(AppsFeature.match("spotifu", in: apps, matcher: matcher).first)
        XCTAssertEqual(fallback.score, 0.3 * AppsFeature.ceiling, accuracy: 1e-6)
        XCTAssertTrue(AppsFeature.match("zzz", in: apps, matcher: matcher).isEmpty)
    }

    func testEmptyTextListsEveryAppAtScoreZero() {
        let items = AppsFeature.match("", in: index(["B", "A"]), matcher: FuzzyMatcher())
        XCTAssertEqual(items.map(\.title), ["B", "A"])
        XCTAssertEqual(items.map(\.score), [0, 0])
    }

    func testARowCarriesTheIdActionsAndPayload() {
        let row = AppsFeature.row(app("Safari"))
        XCTAssertEqual(row.id, "app:/Applications/Safari.app")
        XCTAssertEqual(row.kind, .app)
        XCTAssertEqual(row.source, "apps")
        XCTAssertEqual(row.actions, [.primary, .location, .copyPath])
        XCTAssertEqual(row.payload.string("path"), "/Applications/Safari.app")
        XCTAssertEqual(row.payload.string("bundleId"), "dev.test.Safari")
    }

    // MARK: lifecycle

    private func started(_ feature: AppsFeature) async -> (Registry, FeatureCtx, TaskScope) {
        let scope = TaskScope()
        let ctx = FeatureCtx(config: ConfigBox(), store: nil, events: NullEvents(), tasks: scope)
        let registry = Registry()
        await registry.register(feature)
        await registry.applyConfig(Config(), ctx)
        return (registry, ctx, scope)
    }

    func testStartScansInTheBackgroundWritesTheCacheAndExecutesActions() async throws {
        let cache = FileManager.default.temporaryDirectory.appendingPathComponent("flick-apps-\(UUID()).json")
        defer { try? FileManager.default.removeItem(at: cache) }
        let opener = FakeOpener()
        let feature = AppsFeature(
            catalog: FakeCatalog(apps: [app("Safari"), app("Notes")], current: stamps), opener: opener,
            cacheFile: cache)
        let (registry, _, scope) = await started(feature)
        let ready = await eventually { feature.index != nil }
        XCTAssertTrue(ready)
        let wrote = await eventually { FileManager.default.fileExists(atPath: cache.path) }
        XCTAssertTrue(wrote)
        let item = try XCTUnwrap(feature.query(input("saf")).first)
        XCTAssertEqual(item.title, "Safari")
        _ = try await feature.execute(item, Action(kind: .primary))
        _ = try await feature.execute(item, Action(kind: .location))
        let copied = try await feature.execute(item, Action(kind: .copyPath))
        XCTAssertEqual(copied, .copied)
        XCTAssertEqual(
            opener.calls,
            ["open /Applications/Safari.app", "reveal /Applications/Safari.app", "copy /Applications/Safari.app"])
        do {
            _ = try await feature.execute(item, Action(kind: .admin))
            XCTFail("admin is not offered on a Mac")
        } catch {
            XCTAssertEqual(String(describing: error), "unsupported action")
        }
        await registry.stopAll()
        XCTAssertEqual(scope.active, 0)
        XCTAssertNil(feature.index)
        XCTAssertTrue(feature.query(input("saf")).isEmpty)
    }

    func testAFreshCacheStartsTheListBeforeAnyScan() async throws {
        let cache = FileManager.default.temporaryDirectory.appendingPathComponent("flick-apps-\(UUID()).json")
        defer { try? FileManager.default.removeItem(at: cache) }
        try AppIndex(apps: [app("Cached")], stamps: stamps).encoded().write(to: cache)
        let feature = AppsFeature(
            catalog: FakeCatalog(apps: [app("Scanned")], current: stamps), opener: FakeOpener(), cacheFile: cache)
        let (registry, _, _) = await started(feature)
        let ready = await eventually { feature.index != nil }
        XCTAssertTrue(ready)
        XCTAssertEqual(feature.index?.apps.map(\.name), ["Cached"], "same stamps: no rescan")
        await registry.stopAll()
    }

    func testAStaleCacheIsReplacedByAScan() async throws {
        let cache = FileManager.default.temporaryDirectory.appendingPathComponent("flick-apps-\(UUID()).json")
        defer { try? FileManager.default.removeItem(at: cache) }
        try AppIndex(apps: [app("Old")], stamps: [AppRootStamp(path: "/Applications", mtime: 1)]).encoded()
            .write(to: cache)
        let feature = AppsFeature(
            catalog: FakeCatalog(apps: [app("New")], current: stamps), opener: FakeOpener(), cacheFile: cache)
        let (registry, _, _) = await started(feature)
        let swapped = await eventually { feature.index?.apps.map(\.name) == ["New"] }
        XCTAssertTrue(swapped)
        await registry.stopAll()
    }

    // MARK: composition and home

    func testTopKSortedBreaksTiesByLengthThenNameThenOrder() {
        func item(_ title: String, _ score: Float) -> Item {
            Item(id: title, kind: .app, title: title, score: score, source: "apps")
        }
        let sorted = SearchCompose.topKSorted(
            [item("Beta", 1), item("Al", 1), item("alpha", 1), item("Zed", 2), item("ALPHA", 1)], k: 4)
        XCTAssertEqual(sorted.map(\.title), ["Zed", "Al", "Beta", "alpha"])
    }

    func testHomeShowsPinsThenTheNewestRecentsUpToEight() {
        let apps = AppIndex(apps: (0..<12).map { app("App\($0)") }, stamps: [])
        func recent(_ key: String, _ at: Int64, kind: String = "app") -> FrecencyRow {
            FrecencyRow(itemKey: key, kind: kind, score: 1, uses: 1, lastUsedMs: at)
        }
        var recents = (0..<12).map { recent("app:/Applications/App\($0).app", Int64($0)) }
        recents.append(recent("app:/Applications/Gone.app", 100))
        recents.append(recent("file:/Users/me/Notes", 50, kind: "folder"))
        recents.append(recent("command:lock", 99))
        let rows = HomeRows.rows(
            pins: ["app:/Applications/App3.app", "file:/Users/me/a.txt"], recents: recents, apps: apps)
        let newest = (5...11).reversed().map { "app:/Applications/App\($0).app" }
        XCTAssertEqual(
            rows.map(\.id),
            ["app:/Applications/App3.app", "file:/Users/me/a.txt", "file:/Users/me/Notes"] + newest)
        XCTAssertEqual(rows[2].kind, .folder)
        XCTAssertEqual(rows[1].kind, .file)
    }

    // MARK: budgets

    private func bigApps() -> AppIndex {
        AppIndex(
            apps: (0..<2000).map { AppEntry(name: "Application \($0) Studio \($0 % 37) Pro", path: "/A/\($0).app") },
            stamps: [])
    }

    func testCommandMatchSpeedOver2000Apps() {
        let apps = bigApps()
        let matcher = FuzzyMatcher()
        var times: [Double] = []
        for round in 0..<40 {
            let text = round.isMultiple(of: 2) ? "appstu" : "pro 12"
            times.append(milliseconds { _ = AppsFeature.match(text, in: apps, matcher: matcher) })
        }
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 50.0 : 2.0
        let p95 = percentile95(times)
        print("bench: command match p95 \(p95) ms over 2000 apps (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }

    func testAppsQueryAfterPrepareSpeed() async {
        let feature = AppsFeature(
            catalog: FakeCatalog(apps: bigApps().apps, current: stamps), opener: FakeOpener())
        let (registry, _, _) = await started(feature)
        let ready = await eventually { feature.index != nil }
        XCTAssertTrue(ready)
        var times: [Double] = []
        for round in 0..<40 {
            let typed = input(round.isMultiple(of: 2) ? "appstu" : "pro 12")
            await feature.prepare(typed)
            times.append(milliseconds { _ = feature.query(typed) })
        }
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: apps query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
        await registry.stopAll()
    }
}
