import XCTest

@testable import FlickCore

private struct NullSink: EventSink {
    func emit(_ name: String, payload: JSONValue) {}
}

private final class Stub: Feature, @unchecked Sendable {
    let id: String
    let fail: Bool
    let modes: [SearchMode]
    let restartOnN: Bool
    /// Microseconds the background task takes to wind down once cancelled.
    let linger: UInt32
    private let lock = NSLock()
    private var startsCount = 0
    private var stopsCount = 0
    private var preparedCount = 0
    private var scopeSeen: TaskScope?

    init(
        _ id: String, fail: Bool = false, modes: [SearchMode] = [.command], restartOnN: Bool = true, linger: UInt32 = 0
    ) {
        self.id = id
        self.fail = fail
        self.modes = modes
        self.restartOnN = restartOnN
        self.linger = linger
    }

    var title: String { "Stub" }
    var versionTag: String { "v0.0.0" }
    var summary: String { "stub" }
    var defaultEnabled: Bool { true }
    var settingsSchema: SettingsSchema {
        let field = Field(key: "n", label: "n", kind: .bool, defaultValue: .bool(false), restart: restartOnN)
        return SettingsSchema(fields: [field])
    }

    var starts: Int { locked { startsCount } }
    var stops: Int { locked { stopsCount } }
    var prepared: Int { locked { preparedCount } }
    var scope: TaskScope? { locked { scopeSeen } }

    private func locked<T>(_ body: () -> T) -> T {
        lock.lock()
        defer { lock.unlock() }
        return body()
    }

    func start(_ ctx: FeatureCtx) throws {
        if fail {
            throw FeatureError.start(id: id, reason: "nope")
        }
        locked {
            startsCount += 1
            scopeSeen = ctx.tasks
        }
        // A background task that only ends when the scope cancels it.
        let linger = self.linger
        ctx.tasks.spawn {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 5_000_000)
            }
            usleep(linger)
        }
    }

    func stop() {
        locked { stopsCount += 1 }
    }

    func prepare(_ input: Input) async {
        locked { preparedCount += 1 }
    }

    func query(_ input: Input) -> [Item] {
        [Item(id: "\(id):1", kind: .command, title: id, source: id)]
    }

    func execute(_ item: Item, _ action: Action) async throws -> Outcome { .done }
}

final class RegistryTests: XCTestCase {
    private func context(_ config: Config = Config()) -> (FeatureCtx, TaskScope) {
        let scope = TaskScope()
        let ctx = FeatureCtx(config: ConfigBox(config), store: nil, events: NullSink(), tasks: scope)
        return (ctx, scope)
    }

    private func input(_ mode: SearchMode = .command) -> Input {
        Input(raw: "x", text: "x", mode: mode, seq: 1)
    }

    func testOnByDefaultThenToggleOffLeavesNoTask() async throws {
        let stub = Stub("a")
        let registry = Registry()
        await registry.register(stub)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        XCTAssertEqual(registry.runningIds(), ["a"])
        XCTAssertEqual(stub.starts, 1)
        let scope = try XCTUnwrap(stub.scope)
        XCTAssertEqual(scope.active, 1, "the feature spawned one background task")

        try await registry.setEnabled("a", false, ctx)
        XCTAssertEqual(scope.active, 0, "off means stopped: no task is left")
        XCTAssertTrue(scope.isCancelled)
        XCTAssertEqual(registry.runningIds(), [])
        XCTAssertEqual(stub.stops, 1)
        XCTAssertTrue(registry.queryAll(input()).isEmpty)
        let views = await registry.views(ctx.config.current)
        XCTAssertEqual(views.first?.status, .stopped)
        XCTAssertFalse(views.first?.enabled ?? true)
    }

    func testStopAllLeavesNoTask() async throws {
        let a = Stub("a")
        let b = Stub("b")
        let registry = Registry()
        await registry.register(a)
        await registry.register(b)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        let scopes = try [XCTUnwrap(a.scope), XCTUnwrap(b.scope)]
        await registry.stopAll()
        XCTAssertEqual(scopes.map(\.active), [0, 0])
    }

    func testTaskScopeShutdownCancelsAndDrains() async {
        let scope = TaskScope()
        scope.spawn {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 5_000_000)
            }
        }
        let child = scope.child()
        child.spawn {
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: 5_000_000)
            }
        }
        XCTAssertEqual(scope.active, 1)
        XCTAssertEqual(child.active, 1)
        await scope.shutdown()
        XCTAssertEqual(scope.active, 0)
        XCTAssertEqual(child.active, 0)
        scope.spawn { XCTFail("a cancelled scope runs nothing") }
        XCTAssertEqual(scope.active, 0)
    }

    func testConfigOffStopsAndOnStartsAgain() async throws {
        let stub = Stub("a")
        let registry = Registry()
        await registry.register(stub)
        var config = Config()
        var table = TomlTable()
        table["enabled"] = .bool(false)
        config.features["a"] = table
        let (ctx, _) = context(config)
        await registry.applyConfig(config, ctx)
        XCTAssertEqual(registry.runningIds(), [])
        XCTAssertEqual(stub.starts, 0)
        try await registry.setEnabled("a", true, ctx)
        XCTAssertEqual(registry.runningIds(), ["a"])
        XCTAssertEqual(ctx.config.current.features["a"]?["enabled"]?.bool, true)
        await registry.stopAll()
        XCTAssertEqual(registry.runningIds(), [])
        let counts = await registry.onCount()
        XCTAssertEqual(counts.running, 0)
        XCTAssertEqual(counts.total, 1)
    }

    func testFailedStartIsSkippedAndKeepsItsError() async throws {
        let bad = Stub("bad", fail: true)
        let good = Stub("good")
        let registry = Registry()
        await registry.register(bad)
        await registry.register(good)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        XCTAssertEqual(registry.runningIds(), ["good"])
        let views = await registry.views(ctx.config.current)
        XCTAssertEqual(views[0].status, .failed)
        XCTAssertTrue(views[0].enabled)
        XCTAssertEqual(views[0].error, "feature bad failed to start: nope")
        try await registry.setEnabled("bad", false, ctx)
        let after = await registry.views(ctx.config.current)
        XCTAssertEqual(after[0].status, .stopped)
        XCTAssertNil(after[0].error)
    }

    func testUnknownIdThrows() async {
        let registry = Registry()
        let (ctx, _) = context()
        do {
            try await registry.setEnabled("nope", true, ctx)
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? FeatureError, .unknown("nope"))
        }
    }

    func testQueryFiltersByModeAndSelection() async {
        let a = Stub("a", modes: [.command])
        let b = Stub("b", modes: [.windows])
        let registry = Registry()
        await registry.register(a)
        await registry.register(b)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        XCTAssertEqual(registry.queryAll(input(.command)).map(\.id), ["a:1"])
        XCTAssertEqual(registry.queryAll(input(.windows)).map(\.id), ["b:1"])
        XCTAssertEqual(registry.querySel(input(.command), .none), [])
        XCTAssertEqual(registry.querySel(input(.command), .ids(["b"])), [], "an id still needs the mode")
        XCTAssertEqual(registry.querySel(input(.windows), .ids(["b"])).map(\.id), ["b:1"])
        XCTAssertTrue(registry.knows("a"))
        XCTAssertFalse(registry.knows("c"))
    }

    func testPrepareRunsOnlyForPickedFeatures() async {
        let a = Stub("a", modes: [.command])
        let b = Stub("b", modes: [.windows])
        let registry = Registry()
        await registry.register(a)
        await registry.register(b)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        await registry.prepareSel(input(.command), .all)
        XCTAssertEqual(a.prepared, 1)
        XCTAssertEqual(b.prepared, 0)
        await registry.prepareSel(input(.command), .ids(["b"]))
        XCTAssertEqual(b.prepared, 0)
    }

    func testOptionsRestartOnlyWhenARestartKeyChanges() async throws {
        let stub = Stub("a")
        let registry = Registry()
        await registry.register(stub)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        var table = TomlTable()
        table["n"] = .bool(true)
        try await registry.setOptions("a", table, ctx)
        XCTAssertEqual(stub.starts, 2, "n is a restart field")
        XCTAssertEqual(stub.stops, 1)
        try await registry.setOptions("a", table, ctx)
        XCTAssertEqual(stub.starts, 2, "no change, no restart")

        var other = table
        other["extra"] = .string("x")
        try await registry.setOptions("a", other, ctx)
        XCTAssertEqual(stub.starts, 2, "extra is not a field, so no restart")
    }

    func testInvalidOptionsAreRejectedAndNotApplied() async {
        let registry = Registry()
        await registry.register(Stub("a"))
        let (ctx, _) = context()
        var table = TomlTable()
        table["n"] = .string("yes")
        do {
            try await registry.setOptions("a", table, ctx)
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? FeatureError, .options("n: expected true or false"))
        }
        XCTAssertNil(ctx.config.current.features["a"]?["n"])
    }

    func testOptionsKeepEnabled() async throws {
        let registry = Registry()
        await registry.register(Stub("a"))
        let (ctx, _) = context()
        try await registry.setEnabled("a", false, ctx)
        var table = TomlTable()
        table["n"] = .bool(true)
        try await registry.setOptions("a", table, ctx)
        XCTAssertEqual(ctx.config.current.features["a"]?["enabled"]?.bool, false)
    }

    func testNeedsRestartDefaultReadsTheSchema() {
        XCTAssertTrue(Stub("a").needsRestart(for: ["n"]))
        XCTAssertFalse(Stub("a").needsRestart(for: ["other"]))
        XCTAssertFalse(Stub("a", restartOnN: false).needsRestart(for: ["n"]))
    }

    // MARK: schema

    func testSchemaRejectsOutOfRangeSecretsAndBadTypes() throws {
        let schema = SettingsSchema(fields: [
            Field(key: "days", label: "Days", kind: .number(min: 1, max: 30, step: 1)),
            Field(key: "key", label: "Key", kind: .secret(nameTemplate: "x/{id}"), restart: true),
            Field(key: "mode", label: "Mode", kind: .select(options: ["a", "b"])),
            Field(key: "list", label: "List", kind: .stringList),
            Field(
                key: "rows", label: "Rows", kind: .keyedList(columns: [Column(key: "k", label: "K")])),
            Field(key: "where", label: "Where", kind: .path),
        ])
        func table(_ edit: (inout TomlTable) -> Void) -> TomlTable {
            var table = TomlTable()
            edit(&table)
            return table
        }
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["days"] = .integer(99) }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["days"] = .string("7") }))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, table { $0["days"] = .float(7.5) }))
        let known = table {
            $0["days"] = .integer(7)
            $0["other"] = .integer(1)
        }
        XCTAssertNoThrow(try SchemaCheck.validate(schema, known))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["key"] = .string("abc") }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["mode"] = .string("c") }))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, table { $0["mode"] = .string("b") }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["list"] = .array([.integer(1)]) }))
        XCTAssertNoThrow(try SchemaCheck.validate(schema, table { $0["list"] = .array([.string("a")]) }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["rows"] = .string("no") }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["rows"] = .array([.integer(1)]) }))
        var row = TomlTable()
        row["k"] = .integer(3)
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["rows"] = .array([.table(row)]) }))
        row["k"] = .string("v")
        XCTAssertNoThrow(try SchemaCheck.validate(schema, table { $0["rows"] = .array([.table(row)]) }))
        XCTAssertThrowsError(try SchemaCheck.validate(schema, table { $0["where"] = .bool(true) }))
    }

    func testConfigBoxUpdatesAtomically() {
        let box = ConfigBox()
        let result = box.update { $0.general.launchAtStartup = true }
        XCTAssertTrue(result.general.launchAtStartup)
        XCTAssertTrue(box.current.general.launchAtStartup)
    }
}

extension RegistryTests {
    /// Off means stopped: switching a feature off while a restart is stopping it leaves it stopped.
    func testSwitchingOffDuringARestartLeavesItStopped() async throws {
        let stub = Stub("a", linger: 300_000)
        let registry = Registry()
        await registry.register(stub)
        let (ctx, _) = context()
        await registry.applyConfig(ctx.config.current, ctx)
        async let restarted: Void = registry.restart("a", ctx)
        let stopping = await eventually { stub.stops == 1 }
        XCTAssertTrue(stopping)
        try await registry.setEnabled("a", false, ctx)
        try await restarted
        XCTAssertEqual(registry.runningIds(), [])
        XCTAssertEqual(stub.starts, 1)
    }
}
