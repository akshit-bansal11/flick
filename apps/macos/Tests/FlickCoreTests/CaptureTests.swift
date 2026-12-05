import XCTest

@testable import FlickCore

final class CaptureTests: XCTestCase {
    private let today = CivilDate(2026, 10, 19)
    private let clock = (date: CivilDate(2026, 10, 19), time: ClockTime(9, 5))

    private func parsed(_ text: String) throws -> CaptureParsed {
        let split = try XCTUnwrap(CaptureParse.splitKeyword("log \(text)"))
        return CaptureParse.parse(split.kind, split.rest, today: today)
    }

    private func folder() throws -> URL {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: url) }
        return url
    }

    private func make(
        _ config: Config, transport: CaptureTransport = FakeTransport { _ in nil },
        secrets: FakeSecrets = FakeSecrets(),
        sleeps: Locked<[UInt64]> = Locked([])
    ) throws -> CaptureFeature {
        let feature = CaptureFeature(
            transport: transport, secrets: secrets, now: { [clock] in clock },
            sleep: { ms in sleeps.withLock { $0.append(ms) } })
        let ctx = FeatureCtx(config: ConfigBox(config), store: nil, events: NullEvents(), tasks: TaskScope())
        try feature.start(ctx)
        return feature
    }

    private func markdownConfig(_ file: URL) -> Config {
        var config = Config()
        config.integrations.markdownFile = file.path
        return config
    }

    private func press(_ feature: CaptureFeature, _ text: String, row: Int = 0) async throws -> Outcome {
        let rows = feature.query(commandInput(text))
        return try await feature.execute(rows[row], Action(kind: .primary))
    }

    // MARK: parser

    func testKeywords() throws {
        XCTAssertEqual(CaptureParse.splitKeyword("log 250 lunch")?.kind, .log)
        let note = try XCTUnwrap(CaptureParse.splitKeyword("NOTE hi"))
        XCTAssertEqual(note.kind, .note)
        XCTAssertEqual(note.rest, "hi")
        XCTAssertEqual(CaptureParse.splitKeyword("todo  buy milk")?.rest, "buy milk")
        XCTAssertNil(CaptureParse.splitKeyword("log"))
        XCTAssertNil(CaptureParse.splitKeyword("logs 1 x"))
        XCTAssertEqual(CaptureParse.splitKeyword("tood buy milk")?.kind, .todo)
        XCTAssertEqual(CaptureParse.splitKeyword("noet hi")?.kind, .note)
        XCTAssertNil(CaptureParse.splitKeyword("hello world"))
    }

    func testLogTable() throws {
        let plain = try parsed("250 lunch")
        XCTAssertEqual(plain.amount, 250)
        XCTAssertEqual(plain.text, "lunch")
        let full = try parsed("lunch with ana 12.5 #Food #team yesterday 12:30")
        XCTAssertEqual(full.amount, 12.5)
        XCTAssertEqual(full.text, "lunch with ana")
        XCTAssertEqual(full.tags, ["food", "team"])
        XCTAssertEqual(full.date, CivilDate(2026, 10, 18))
        XCTAssertEqual(full.time, ClockTime(12, 30))
        XCTAssertEqual(try parsed("$9.99 coffee").amount, 9.99)
        XCTAssertEqual(try parsed("1.5k rent").amount, 1500)
        XCTAssertEqual(try parsed("taxi 2026-01-02").date, CivilDate(2026, 1, 2))
        XCTAssertNil(try parsed("taxi 2026-02-30").date)
        XCTAssertNil(try parsed("meet 25:00").time)
    }

    func testNoteAndTodoStayRaw() throws {
        let split = try XCTUnwrap(CaptureParse.splitKeyword("note call 250 people #idea"))
        let note = CaptureParse.parse(split.kind, split.rest, today: today)
        XCTAssertEqual(note.text, "call 250 people #idea")
        XCTAssertNil(note.amount)
        XCTAssertEqual(note.tags, ["idea"])
    }

    func testLinesPreviewsAndFields() throws {
        let now = ClockTime(9, 5)
        XCTAssertEqual(try parsed("250 lunch #food").line(now: now), "- 09:05 lunch (250) #food")
        let todo = try XCTUnwrap(CaptureParse.splitKeyword("todo buy milk"))
        XCTAssertEqual(CaptureParse.parse(todo.kind, todo.rest, today: today).line(now: now), "- [ ] buy milk")
        XCTAssertEqual(try parsed("12.5 tea #x 2026-01-02").preview, "12.50 · tea · #x · 2026-01-02")
        let fields = try parsed("250 lunch #food").fields
        XCTAssertEqual(
            fields,
            .object([
                "kind": .string("log"), "amount": .number(250), "tags": .array([.string("food")]),
                "date": .null, "time": .null,
            ]))
    }

    // MARK: secrets

    func testSecretsAreDetected() {
        let cases: [(String, SecretKind)] = [
            ("sk-a" + "nt-api03-abcdefghijkl", .anthropic),
            ("key sk-p" + "roj-abcdefghijklmnopqrstuvwx", .openAi),
            ("ghp_" + "abcdefghijklmnopqrstuvwxyz0123", .gitHub),
            ("AKIA" + "ABCDEFGHIJKLMNOP", .aws),
            ("xoxb" + "-1234567890-abcdef", .slack),
            ("AIza" + "SyA1234567890abcdefghijklmnopqrstuvw", .google),
            ("Authorization: Bearer abcdefghijklmnop1234", .bearer),
            ("bearer abcdefghijklmnop1234", .bearer),
            ("eyJh" + "bGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.c2lnbmF0dXJl", .jwt),
            ("-----BEGIN RSA PRIVATE KEY-----", .privateKey),
            ("aB3xK9mQ2vL7nP4wR8tY6uI1oE5zC0dF", .generic),
        ]
        for (text, kind) in cases {
            XCTAssertEqual(SecretDetector.looksSecret(text), kind, text)
        }
        XCTAssertEqual(SecretDetector.compiledCount, SecretDetector.sourceCount)
    }

    func testOrdinaryTextIsNotASecret() {
        for text in [
            "", "the quick brown fox jumps over the lazy dog, twice", "/home/user/projects/launcher/src/main.rs",
            "https://example.com/some/path?q=hello", "thisisalongwordwithoutanydigitsatallokay",
            "da39a3ee5e6b4b0d3255bfef95601890afd80709", "risk-a" + "ssessment-template-final.docx",
        ] {
            XCTAssertNil(SecretDetector.looksSecret(text), text)
        }
    }

    // MARK: rows

    func testUnrelatedOrEmptyInputGivesNoRows() throws {
        let feature = try make(Config())
        for text in ["hello", "log", "log   ", "logbook 5"] {
            XCTAssertTrue(feature.query(commandInput(text)).isEmpty, text)
        }
    }

    func testWithoutATargetOneSetupRowOpensSettings() throws {
        let rows = try make(Config()).query(commandInput("log 250 lunch"))
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].title, "Set up quick capture")
        XCTAssertEqual(rows[0].payload.string("open_settings"), "integrations")
    }

    func testOneRowPerConfiguredTargetWithAPreview() throws {
        let dir = try folder()
        var config = markdownConfig(dir.appendingPathComponent("inbox.md"))
        config.integrations.obsidianVault = dir.path
        config.integrations.notionDatabaseId = "db"
        var money = Webhook()
        money.name = "money"
        money.enabled = true
        money.host = "h.test"
        var off = money
        off.name = "off"
        off.enabled = false
        config.integrations.webhooks = [money, off]
        let rows = try make(config).query(commandInput("log 250 lunch #food"))
        XCTAssertEqual(
            rows.map(\.title),
            ["Add to Obsidian daily note", "Append to inbox.md", "Add to Notion", "Send to money"])
        XCTAssertTrue(rows.allSatisfy { $0.subtitle == "250 · lunch · #food" })
    }

    func testQuerySpeed() throws {
        let dir = try folder()
        var config = markdownConfig(dir.appendingPathComponent("a.md"))
        config.integrations.notionDatabaseId = "db"
        let feature = try make(config)
        let input = commandInput("log 250 lunch #food yesterday 12:30")
        let times = (0..<200).map { _ in milliseconds { _ = feature.query(input) } }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: capture query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }

    // MARK: delivery

    func testSecretTextIsBlockedInRowsAndInExecute() async throws {
        let dir = try folder()
        let file = dir.appendingPathComponent("inbox.md")
        let feature = try make(markdownConfig(file))
        let key = "sk-" + String(repeating: "aB3xK9mQ", count: 5)
        let rows = feature.query(commandInput("note my key \(key)"))
        XCTAssertEqual(rows.count, 1)
        XCTAssertEqual(rows[0].title, "Blocked: looks like a secret")
        XCTAssertTrue(rows[0].actions.isEmpty)
        XCTAssertFalse(rows[0].subtitle.contains(key))
        var forged = try XCTUnwrap(feature.query(commandInput("note hi")).first)
        forged.payload = .object(["target": .string("markdown"), "raw": .string("note \(key)")])
        do {
            _ = try await feature.execute(forged, Action(kind: .primary))
            XCTFail("expected a block")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .secretBlocked("capture"))
        }
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
    }

    func testExecuteAppendsToTheMarkdownFile() async throws {
        let file = try folder().appendingPathComponent("inbox.md")
        let feature = try make(markdownConfig(file))
        let outcome = try await press(feature, "log 250 lunch #food")
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(try String(contentsOf: file), "- 09:05 lunch (250) #food\n")
    }

    func testUnclearLogIsCapturedAsTyped() async throws {
        let file = try folder().appendingPathComponent("inbox.md")
        let feature = try make(markdownConfig(file))
        _ = try await press(feature, "log lunch with ana")
        XCTAssertTrue(try String(contentsOf: file).contains("lunch with ana"))
    }

    func testStoppedFeatureHasNoRowsAndRefuses() async throws {
        let file = try folder().appendingPathComponent("a.md")
        let feature = try make(markdownConfig(file))
        let row = try XCTUnwrap(feature.query(commandInput("note hi")).first)
        feature.stop()
        XCTAssertTrue(feature.query(commandInput("note hi")).isEmpty)
        do {
            _ = try await feature.execute(row, Action(kind: .primary))
            XCTFail("expected an error")
        } catch is FeatureError {}
        XCTAssertFalse(FileManager.default.fileExists(atPath: file.path))
    }

    func testMarkdownFixesAMissingNewlineAndNeedsItsFolder() throws {
        let dir = try folder()
        let file = dir.appendingPathComponent("inbox.md")
        try MarkdownFile.append(file.path, "- one")
        try "- one".write(to: file, atomically: true, encoding: .utf8)
        try MarkdownFile.append(file.path, "- two")
        try MarkdownFile.append(file.path, "- three")
        XCTAssertEqual(try String(contentsOf: file), "- one\n- two\n- three\n")
        try MarkdownFile.check(file.path)
        XCTAssertThrowsError(try MarkdownFile.append("", "x"))
        let missing = dir.appendingPathComponent("nope/a.md")
        XCTAssertThrowsError(try MarkdownFile.append(missing.path, "x"))
        XCTAssertFalse(FileManager.default.fileExists(atPath: dir.appendingPathComponent("nope").path))
    }

    func testObsidianNewThenExistingNoteAndFolderCreation() throws {
        let vault = try folder()
        var config = Config()
        config.integrations.obsidianVault = vault.path
        try ObsidianNote.append(config, today, "- 09:00 a")
        try ObsidianNote.append(config, today, "- 09:01 b")
        XCTAssertEqual(
            try String(contentsOf: vault.appendingPathComponent("2026-10-19.md")), "- 09:00 a\n- 09:01 b\n")
        try ObsidianNote.check(config, today)
        config.integrations.obsidianDailyFolder = "Daily/2026"
        config.integrations.obsidianDailyNoteFormat = "YY.MM.DD"
        try ObsidianNote.append(config, today, "- x")
        let note = vault.appendingPathComponent("Daily/2026/26.10.19.md")
        XCTAssertTrue(FileManager.default.fileExists(atPath: note.path))
    }

    func testObsidianEscapesAreRefused() throws {
        let vault = try folder()
        var config = Config()
        config.integrations.obsidianVault = vault.path
        for daily in ["../up", "..", "/abs", "a/../../b"] {
            config.integrations.obsidianDailyFolder = daily
            XCTAssertThrowsError(try ObsidianNote.append(config, today, "- x"), daily) { error in
                guard case CaptureError.notConfigured = error else { return XCTFail("\(error)") }
            }
        }
        config.integrations.obsidianDailyFolder = ""
        config.integrations.obsidianDailyNoteFormat = "../YYYY"
        XCTAssertThrowsError(try ObsidianNote.append(config, today, "- x"))
        let gone = vault.appendingPathComponent("no-vault")
        config.integrations.obsidianVault = gone.path
        config.integrations.obsidianDailyNoteFormat = "YYYY-MM-DD"
        XCTAssertThrowsError(try ObsidianNote.append(config, today, "- x"))
        XCTAssertFalse(FileManager.default.fileExists(atPath: gone.path))
    }

    func testObsidianRefusesALinkedFolderOutOfTheVault() throws {
        let vault = try folder()
        let outside = try folder()
        try FileManager.default.createSymbolicLink(
            at: vault.appendingPathComponent("Daily"), withDestinationURL: outside)
        var config = Config()
        config.integrations.obsidianVault = vault.path
        config.integrations.obsidianDailyFolder = "Daily"
        XCTAssertThrowsError(try ObsidianNote.append(config, today, "- x"))
        XCTAssertTrue(try FileManager.default.contentsOfDirectory(atPath: outside.path).isEmpty)
    }

    // MARK: webhook and notion

    private func webhookConfig(host: String) -> Config {
        var config = Config()
        var hook = Webhook()
        hook.name = "ci"
        hook.enabled = true
        hook.host = host
        config.integrations.webhooks = [hook]
        return config
    }

    func testWebhookGetsTextFieldsAndTime() async throws {
        let transport = FakeTransport { _ in CaptureReply(status: 200) }
        let secrets = FakeSecrets(values: ["webhook.ci@127.0.0.1": "http://127.0.0.1:9/hook/abc"])
        let feature = try make(webhookConfig(host: "127.0.0.1"), transport: transport, secrets: secrets)
        _ = try await press(feature, "log 250 lunch")
        let request = try XCTUnwrap(transport.requests.first)
        XCTAssertEqual(request.method, "POST")
        XCTAssertEqual(request.url.absoluteString, "http://127.0.0.1:9/hook/abc")
        let body = try XCTUnwrap(CaptureJSON.object(try XCTUnwrap(request.body)))
        XCTAssertEqual(body["text"] as? String, "lunch")
        XCTAssertEqual((body["fields"] as? [String: Any])?["amount"] as? Double, 250)
        XCTAssertNotNil(body["time"] as? String)
    }

    func testWebhookHostMismatchAndMissingSecretSendNothing() async throws {
        let transport = FakeTransport { _ in CaptureReply(status: 200) }
        let secrets = FakeSecrets(values: ["webhook.ci@hooks.example.com": "https://evil.example.net/h"])
        let feature = try make(webhookConfig(host: "hooks.example.com"), transport: transport, secrets: secrets)
        do {
            _ = try await press(feature, "note hi")
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("The webhook URL's host does not match the saved host"))
        }
        let bare = try make(webhookConfig(host: "hooks.example.com"), transport: transport)
        do {
            _ = try await press(bare, "note hi")
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("Add the webhook URL first"))
        }
        XCTAssertTrue(transport.requests.isEmpty)
    }

    func testWebhookRefusesPlainHttpOffLoopback() throws {
        XCTAssertThrowsError(try WebhookPost.checked("http://hooks.example.com/h", boundHost: "hooks.example.com"))
        XCTAssertNoThrow(try WebhookPost.checked("https://hooks.example.com/h", boundHost: "HOOKS.example.com"))
        XCTAssertNoThrow(try WebhookPost.checked("http://localhost:3000/h", boundHost: "localhost"))
        XCTAssertThrowsError(try WebhookPost.checked("not a url", boundHost: "x"))
    }

    func testWebhookRetriesServerErrorsTwiceThenGivesUp() async throws {
        let transport = FakeTransport { _ in CaptureReply(status: 503) }
        let secrets = FakeSecrets(values: ["webhook.ci@127.0.0.1": "http://127.0.0.1:9/h"])
        let sleeps = Locked<[UInt64]>([])
        let feature = try make(webhookConfig(host: "127.0.0.1"), transport: transport, secrets: secrets, sleeps: sleeps)
        do {
            _ = try await press(feature, "note hi")
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("The service returned status 503"))
        }
        XCTAssertEqual(transport.requests.count, 3)
        XCTAssertEqual(sleeps.withLock { $0 }, [1000, 3000])
    }

    private static let notionReply: @Sendable (CaptureRequest) -> CaptureReply? = { request in
        let path = request.url.path
        func json(_ text: String) -> CaptureReply { CaptureReply(status: 200, body: Data(text.utf8)) }
        switch (request.method, path) {
        case ("GET", "/v1/databases/db1"): return json(#"{"data_sources":[{"id":"ds1","name":"Money"}]}"#)
        case ("GET", "/v1/data_sources/ds1"):
            return json(
                #"{"properties":{"Name":{"type":"title"},"Cost":{"type":"number"},"When":{"type":"date"},"#
                    + #""Labels":{"type":"multi_select"},"Done":{"type":"checkbox"}}}"#)
        case ("POST", "/v1/pages"): return json(#"{"id":"p"}"#)
        default: return CaptureReply(status: 404)
        }
    }

    func testNotionMapsFieldsByTypeAndCachesTheSchema() async throws {
        let transport = FakeTransport(CaptureTests.notionReply)
        var config = Config()
        config.integrations.notionDatabaseId = "db1"
        let secrets = FakeSecrets(values: ["notion@api.notion.com": "secret_test_token"])
        let feature = try make(config, transport: transport, secrets: secrets)
        _ = try await press(feature, "log 250 lunch #food")
        _ = try await press(feature, "log 5 tea")
        let paths = transport.requests.map { "\($0.method) \($0.url.path)" }
        XCTAssertEqual(
            paths,
            ["GET /v1/databases/db1", "GET /v1/data_sources/ds1", "POST /v1/pages", "POST /v1/pages"])
        let first = transport.requests[2]
        XCTAssertEqual(first.headers["Authorization"], "Bearer secret_test_token")
        XCTAssertEqual(first.headers["Notion-Version"], "2026-03-11")
        let body = try XCTUnwrap(CaptureJSON.object(try XCTUnwrap(first.body)))
        XCTAssertEqual((body["parent"] as? [String: Any])?["data_source_id"] as? String, "ds1")
        let props = try XCTUnwrap(body["properties"] as? [String: Any])
        XCTAssertEqual(Set(props.keys), ["Name", "Cost", "When", "Labels"])
        XCTAssertEqual((props["Cost"] as? [String: Any])?["number"] as? Double, 250)
        let when = (props["When"] as? [String: Any])?["date"] as? [String: Any]
        XCTAssertEqual(when?["start"] as? String, "2026-10-19")
    }

    func testNotionRetriesOnceOn429AndExplainsABadToken() async throws {
        let calls = Locked<Int>(0)
        let transport = FakeTransport { request in
            if request.method == "POST" {
                let attempt = calls.withLock { count -> Int in
                    count += 1
                    return count
                }
                return attempt == 1 ? CaptureReply(status: 429, retryAfter: 0) : CaptureReply(status: 200)
            }
            return CaptureTests.notionReply(request)
        }
        var config = Config()
        config.integrations.notionDatabaseId = "db1"
        let secrets = FakeSecrets(values: ["notion@api.notion.com": "t"])
        let sleeps = Locked<[UInt64]>([])
        let feature = try make(config, transport: transport, secrets: secrets, sleeps: sleeps)
        _ = try await press(feature, "note hi")
        XCTAssertEqual(calls.withLock { $0 }, 2)
        XCTAssertEqual(sleeps.withLock { $0 }, [0])
        let refused = "Notion refused the token - share the database with your integration"
        XCTAssertEqual(NotionSchema.statusError(401), .other(refused))
        let bare = try make(config, transport: transport)
        do {
            _ = try await press(bare, "note hi")
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("Add the Notion token first"))
        }
    }

    func testNotionDatabaseWithoutATitleIsNotConfigured() {
        let schema = NotionSchema(dataSourceId: "x", props: [(name: "Cost", kind: "number")])
        XCTAssertThrowsError(try schema.page(CaptureParsed(kind: .note), today: today))
    }
}
