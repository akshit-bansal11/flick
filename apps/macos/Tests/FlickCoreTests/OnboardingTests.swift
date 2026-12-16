import XCTest

@testable import FlickCore

final class OnboardingTests: XCTestCase {
    func testFirstRunShowsUntilItIsCompleteAndNeverTurnsAskOn() {
        var config = Config()
        XCTAssertTrue(FirstRun.shouldShow(config))
        let askBefore = config.modes.query.enabled
        let providersBefore = config.providers
        FirstRun.complete(&config)
        XCTAssertFalse(FirstRun.shouldShow(config))
        XCTAssertEqual(config.modes.query.enabled, askBefore)
        XCTAssertEqual(config.providers, providersBefore)
        XCTAssertFalse(config.general.tutorialDone)
    }

    func testOptionsListTheServersThatAnsweredThenTheSkip() {
        let found = [
            DetectedServer(presetId: "ollama", baseUrl: "http://localhost:11434/v1", models: ["llama3", "qwen"]),
            DetectedServer(presetId: "lmstudio", baseUrl: "http://localhost:1234/v1", models: []),
        ]
        let options = FirstRun.options(found)
        XCTAssertEqual(options.map(\.id), ["ollama", "lmstudio", ""])
        XCTAssertEqual(options.map(\.label), ["Ollama", "LM Studio", "Skip, keep Ask off"])
        XCTAssertEqual(options.map(\.hint), ["llama3, qwen", "No models listed", "Turn it on later in Settings"])
        XCTAssertEqual(FirstRun.options([]).map(\.id), [""])
    }

    func testPickingAServerSwitchesOnlyProviders() {
        func text(_ steps: [(id: String, enabled: Bool)]) -> [String] {
            steps.map { "\($0.id)=\($0.enabled)" }
        }
        XCTAssertEqual(text(FirstRun.switches(chosen: "ollama", previous: "")), ["ollama=true"])
        let moved = FirstRun.switches(chosen: "lmstudio", previous: "ollama")
        XCTAssertEqual(text(moved), ["lmstudio=true", "ollama=false"])
        XCTAssertEqual(text(FirstRun.switches(chosen: "", previous: "ollama")), ["ollama=false"])
        XCTAssertEqual(text(FirstRun.switches(chosen: "ollama", previous: "ollama")), [])
        XCTAssertEqual(text(FirstRun.switches(chosen: "", previous: "")), [])
    }

    func testTourStepsUseMacKeysAndTheUsersHotkeys() {
        let steps = Tour.steps(hotkey: "Alt+Space", explainHotkey: "Alt+Shift+Space")
        XCTAssertEqual(steps.first?.id, "open")
        XCTAssertEqual(steps.last?.id, "done")
        XCTAssertEqual(steps.count, 11)
        XCTAssertEqual(Set(steps.map(\.id)).count, steps.count)
        XCTAssertEqual(steps[0].keys, ["Option+Space"])
        XCTAssertTrue(steps[2].body.contains("Cmd+Enter shows it in Finder"))
        let explain = steps.first { $0.id == "explain" }
        XCTAssertEqual(explain?.keys, ["Option+Shift+Space"])
        let snip = steps.first { $0.id == "snip" }
        XCTAssertEqual(snip?.title, "Snip the screen")
        XCTAssertEqual(snip?.keys, ["Option+Shift+T", "Option+Shift+S", "Option+Shift+C", "Option+Shift+R"])
        XCTAssertTrue(snip?.body.contains("Copy text (Option+Shift+T)") ?? false)
        XCTAssertTrue(snip?.body.contains("Screenshot (Option+Shift+S)") ?? false)
        XCTAssertTrue(snip?.body.contains("Copy colour (Option+Shift+C)") ?? false)
        XCTAssertTrue(snip?.body.contains("Record (Option+Shift+R)") ?? false)
        XCTAssertTrue(snip?.body.contains("AI functions are optional and off") ?? false)
        XCTAssertFalse(snip?.body.contains("Ask about this snip") ?? true)
        for step in steps {
            XCTAssertFalse(step.body.contains("Windows"), step.id)
            XCTAssertFalse(step.body.contains("Ctrl+Alt"), step.id)
            XCTAssertFalse(step.keys.contains(""), step.id)
        }
        XCTAssertEqual(Tour.macKeys("Cmd+Shift+K"), "Shift+Cmd+K")
        XCTAssertEqual(Tour.macKeys("Ctrl+F1"), "Ctrl+F1")
    }

    func testTourStepsForwardBackAndFinish() {
        XCTAssertEqual(Tour.next(0, count: 3), 1)
        XCTAssertEqual(Tour.next(1, count: 3), 2)
        XCTAssertNil(Tour.next(2, count: 3))
        XCTAssertEqual(Tour.previous(0), 0)
        XCTAssertEqual(Tour.previous(2), 1)
        var config = Config()
        Tour.finish(&config)
        XCTAssertTrue(config.general.tutorialDone)
        XCTAssertFalse(config.general.firstRunDone)
    }
}
