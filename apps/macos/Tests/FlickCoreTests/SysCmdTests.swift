import XCTest

@testable import FlickCore

final class SysCmdTests: XCTestCase {
    private func setup(missing: Set<String> = []) throws -> (SysCmdFeature, FakeSysExec, FakeClock) {
        let exec = FakeSysExec(missing: missing)
        let clock = FakeClock()
        let feature = SysCmdFeature(exec: exec, clock: clock)
        try feature.start(makeCtx())
        return (feature, exec, clock)
    }

    private func top(_ feature: SysCmdFeature, _ text: String) -> Item? {
        feature.query(commandInput(text)).max { $0.score < $1.score }
    }

    private func press(_ feature: SysCmdFeature, _ item: Item, _ token: String? = nil) async throws -> Outcome {
        try await feature.execute(item, Action(kind: .primary, confirmToken: token))
    }

    private func token(_ outcome: Outcome, file: StaticString = #filePath, line: UInt = #line) -> String {
        guard case .needsConfirm(let token, let expires) = outcome else {
            XCTFail("expected needsConfirm, got \(outcome)", file: file, line: line)
            return ""
        }
        XCTAssertEqual(expires, 3000, file: file, line: line)
        return token
    }

    func testFirstEnterNeverRunsSecondRunsOnceAndTokenIsSingleUse() async throws {
        let (feature, exec, clock) = try setup()
        let item = try XCTUnwrap(top(feature, "shut"))
        let issued = token(try await press(feature, item))
        XCTAssertEqual(exec.ran, [])
        clock.set(3500)
        let outcome = try await press(feature, item, issued)
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(exec.ran, ["shutdown"])
        _ = token(try await press(feature, item, issued))
        XCTAssertEqual(exec.ran.count, 1)
    }

    func testExpiredTokenNeedsANewConfirm() async throws {
        let (feature, exec, clock) = try setup()
        let item = try XCTUnwrap(top(feature, "restart"))
        let issued = token(try await press(feature, item))
        clock.set(1000 + 3100)
        _ = token(try await press(feature, item, issued))
        XCTAssertEqual(exec.ran, [])
    }

    func testTokenIsBoundToItsCommand() async throws {
        let (feature, exec, _) = try setup()
        let restart = try XCTUnwrap(top(feature, "reboot"))
        let trash = try XCTUnwrap(top(feature, "empty bin"))
        let issued = token(try await press(feature, restart))
        _ = token(try await press(feature, trash, issued))
        XCTAssertEqual(exec.ran, [])
    }

    func testAllFourGuardedCommandsNeedTheSecondEnter() async throws {
        let (feature, exec, _) = try setup()
        for text in ["restart", "shut down", "sign out", "empty trash"] {
            let item = try XCTUnwrap(top(feature, text))
            XCTAssertEqual(item.subtitle, "Press Enter twice to confirm", text)
            _ = token(try await press(feature, item))
        }
        XCTAssertEqual(exec.ran, [])
    }

    func testStopForgetsPendingTokens() async throws {
        let (feature, exec, _) = try setup()
        let item = try XCTUnwrap(top(feature, "restart"))
        let issued = token(try await press(feature, item))
        feature.stop()
        try feature.start(makeCtx())
        _ = token(try await press(feature, item, issued))
        XCTAssertEqual(exec.ran, [])
    }

    func testUnguardedRunsOnceAndErrorsAreReadable() async throws {
        let (feature, exec, _) = try setup()
        let lock = try XCTUnwrap(top(feature, "lock"))
        let outcome = try await press(feature, lock)
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(exec.ran, ["lock"])
        let wifi = try XCTUnwrap(top(feature, "wifi on"))
        do {
            _ = try await press(feature, wifi)
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertTrue("\(error)".contains("denied"), "\(error)")
        }
    }

    func testCommandRowsOnlyForSupportedCommands() throws {
        let (feature, _, _) = try setup(missing: ["bluetooth_on", "bluetooth_off", "wifi_on", "wifi_off"])
        XCTAssertNil(top(feature, "bt off"))
        XCTAssertTrue(feature.query(commandInput("wifi")).isEmpty)
        XCTAssertTrue(feature.query(commandInput("hib")).isEmpty)
        XCTAssertEqual(top(feature, "shut")?.title, "Shut down")
        XCTAssertEqual(top(feature, "restart finder")?.title, "Restart Finder")
        XCTAssertEqual(top(feature, "empty trash")?.title, "Empty Trash")
        let (all, _, _) = try setup()
        XCTAssertEqual(top(all, "bt off")?.title, "Bluetooth off")
        XCTAssertEqual(top(all, "off")?.source, "syscmd")
        XCTAssertTrue(all.query(commandInput("xyz")).isEmpty)
        XCTAssertTrue(all.query(commandInput("   ")).isEmpty)
    }

    func testFuzzyQueriesFindCommands() throws {
        let (feature, _, _) = try setup()
        XCTAssertEqual(top(feature, "slep")?.title, "Sleep")
        XCTAssertEqual(top(feature, "shtdwn")?.title, "Shut down")
        XCTAssertEqual(top(feature, "blutooth off")?.title, "Bluetooth off")
        XCTAssertEqual(top(feature, "sleeo")?.title, "Sleep")
        XCTAssertEqual(top(feature, "lock")?.title, "Lock")
        XCTAssertTrue(feature.query(commandInput("ab")).allSatisfy { $0.score >= 0.6 })
    }

    func testOffMeansStopped() async throws {
        let scope = TaskScope()
        let feature = SysCmdFeature(exec: FakeSysExec(), clock: FakeClock())
        try feature.start(makeCtx(scope))
        let item = try XCTUnwrap(top(feature, "restart"))
        _ = token(try await press(feature, item))
        XCTAssertEqual(scope.active, 1)
        feature.stop()
        await scope.shutdown()
        XCTAssertEqual(scope.active, 0)
    }

    func testQuerySpeed() throws {
        let (feature, _, _) = try setup()
        let texts = ["slep", "shtdwn", "blutooth off", "lock", "wifi", "xyzzy"]
        let inputs = texts.map(commandInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: syscmd query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }

    func testWifiDeviceIsReadFromNetworksetupOutput() {
        let text = """
            Hardware Port: Ethernet Adapter (en4)
            Device: en4
            Ethernet Address: aa:bb

            Hardware Port: Wi-Fi
            Device: en0
            Ethernet Address: cc:dd
            """
        XCTAssertEqual(NetworkSetup.wifiDevice(text), "en0")
        XCTAssertNil(NetworkSetup.wifiDevice("Hardware Port: Thunderbolt\nDevice: en5\n"))
        XCTAssertNil(NetworkSetup.wifiDevice(""))
    }

    func testGuardRejectsAMissingOrUnknownToken() {
        let guardian = ConfirmGuard(clock: FakeClock())
        XCTAssertFalse(guardian.redeem(nil, key: "a"))
        XCTAssertFalse(guardian.redeem("nope", key: "a"))
        guard case .needsConfirm(let issued, _) = guardian.issue(key: "a") else { return XCTFail("no token") }
        XCTAssertTrue(guardian.redeem(issued, key: "a"))
        XCTAssertFalse(guardian.redeem(issued, key: "a"))
    }
}
