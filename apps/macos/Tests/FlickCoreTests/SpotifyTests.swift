import XCTest

@testable import FlickCore

/// A loopback session fed by the test: lines queued by `push`, replies recorded.
private final class FakeSession: LoopbackSession, @unchecked Sendable {
    let lines = Locked<[String]>([])
    let replies = Locked<[String]>([])
    let closed = Locked(false)

    func push(_ line: String) {
        lines.withLock { $0.append(line) }
    }

    func nextRequestLine() async -> String? {
        lines.withLock { $0.isEmpty ? nil : $0.removeFirst() }
    }

    func reply(status: String, body: String) async {
        replies.withLock { $0.append(status) }
    }

    func close() {
        closed.withLock { $0 = true }
    }
}

/// Hands out `session`, or refuses as a taken port; records the port asked for.
private struct FakeLoopback: LoopbackListener {
    let session: FakeSession
    var busy = false
    let ports = Locked<[UInt16]>([])

    func open(port: UInt16, seconds: Int) throws -> LoopbackSession {
        ports.withLock { $0.append(port) }
        if busy {
            throw LoopbackError.portBusy
        }
        return session
    }
}

final class SpotifyTests: XCTestCase {
    // Split so a scanner never sees one whole token.
    private let refreshValue = "rt-" + "0123456789" + "abcdef"
    private let rotatedValue = "rt-" + "rotated987" + "654321"
    private let accessValue = "at-" + "abcdefghij" + "klmnop"

    private func tokenJSON(refresh: String?) -> String {
        let extra = refresh.map { ",\"refresh_token\":\"\($0)\"" } ?? ""
        return "{\"access_token\":\"\(accessValue)\",\"expires_in\":3600\(extra)}"
    }

    private func make(
        clientId: String = "client-1", stored: String? = nil,
        _ answer: @escaping @Sendable (CaptureRequest) -> CaptureReply?
    ) -> (SpotifyClient, FakeTransport, FakeSecretBackend) {
        var config = Config()
        config.integrations.spotifyClientId = clientId
        config.integrations.spotifyRedirectPort = 51234
        let backend = FakeSecretBackend()
        if let stored, let name = SpotifyClient.refreshName {
            _ = backend.write(account: name.full, value: Data(stored.utf8))
        }
        let transport = FakeTransport(answer)
        let client = SpotifyClient(
            transport: transport, secrets: SecretStore(backend: backend, meta: nil), config: ConfigBox(config),
            accounts: "https://accounts.test", api: "https://api.test/v1")
        return (client, transport, backend)
    }

    private func form(_ request: CaptureRequest) -> String {
        String(decoding: request.body ?? Data(), as: UTF8.self)
    }

    // MARK: PKCE

    func testPkceVectorsFromRfc7636() {
        let bytes: [UInt8] = [
            116, 24, 223, 180, 151, 153, 224, 37, 79, 250, 96, 125, 216, 173, 187, 186, 22, 212, 37, 77, 105, 214,
            191, 240, 91, 88, 5, 88, 83, 132, 141, 121,
        ]
        let verifier = SpotifyAuth.verifier(bytes)
        XCTAssertEqual(verifier, "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")
        XCTAssertEqual(SpotifyAuth.challenge(verifier), "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM")
    }

    func testFreshVerifierIsLongRandomAndUrlSafe() {
        let first = SpotifyAuth.newVerifier()
        XCTAssertEqual(first.count, 86)
        XCTAssertTrue((43...128).contains(first.count))
        XCTAssertNotEqual(first, SpotifyAuth.newVerifier())
        XCTAssertFalse(first.contains { "+/=".contains($0) })
        XCTAssertNotEqual(SpotifyAuth.newState(), SpotifyAuth.newState())
    }

    func testAuthorizeUrlCarriesTheChallengeAndRedirect() throws {
        let url = try XCTUnwrap(
            SpotifyAuth.authorizeURL(
                base: "https://accounts.test", clientId: "cid", redirect: SpotifyAuth.redirect(port: 5000),
                state: "st", verifier: "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"))
        let text = url.absoluteString
        XCTAssertTrue(text.hasPrefix("https://accounts.test/authorize?client_id=cid&response_type=code"))
        XCTAssertTrue(text.contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A5000%2Fcallback"))
        XCTAssertTrue(text.contains("code_challenge_method=S256"))
        XCTAssertTrue(text.contains("code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"))
        XCTAssertTrue(text.contains("state=st"))
    }

    // MARK: callback

    func testCallbackCases() {
        let ok = "GET /callback?code=abc&state=st HTTP/1.1"
        XCTAssertEqual(SpotifyAuth.parseCallback(ok, state: "st"), .code("abc"))
        XCTAssertEqual(SpotifyAuth.parseCallback(ok, state: "other"), .ignore)
        XCTAssertEqual(
            SpotifyAuth.parseCallback("GET /callback?error=access_denied&state=st HTTP/1.1", state: "st"), .denied)
        XCTAssertEqual(SpotifyAuth.parseCallback("GET /callback?error=x&state=no HTTP/1.1", state: "st"), .ignore)
        XCTAssertEqual(SpotifyAuth.parseCallback("GET /favicon.ico HTTP/1.1", state: "st"), .ignore)
        XCTAssertEqual(SpotifyAuth.parseCallback("POST /callback?code=a&state=st HTTP/1.1", state: "st"), .ignore)
        XCTAssertEqual(SpotifyAuth.parseCallback("GET /callback?code=&state=st HTTP/1.1", state: "st"), .ignore)
        XCTAssertEqual(SpotifyAuth.parseCallback("", state: "st"), .ignore)
    }

    func testWaitCallbackAnswers404ThenTakesTheCode() async throws {
        let session = FakeSession()
        session.push("GET /favicon.ico HTTP/1.1")
        session.push("GET /callback?code=c9&state=good HTTP/1.1")
        let code = try await SpotifyAuth.waitCallback(session, state: "good")
        XCTAssertEqual(code, "c9")
        XCTAssertEqual(session.replies.withLock { $0 }, ["404 Not Found", "200 OK"])
    }

    func testWaitCallbackEndsCancelledWhenTheWaitRunsOut() async {
        let session = FakeSession()
        session.push("GET /callback?code=c9&state=forged HTTP/1.1")
        do {
            _ = try await SpotifyAuth.waitCallback(session, state: "good")
            XCTFail("expected cancel")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .authCancelled)
        }
    }

    // MARK: sign-in and tokens

    func testConnectExchangesTheCodeAndStoresTheRefreshToken() async throws {
        let token = tokenJSON(refresh: refreshValue)
        let (client, transport, backend) = make { request in
            switch request.url.path {
            case "/api/token": return CaptureReply(status: 200, body: Data(token.utf8))
            case "/v1/me": return CaptureReply(status: 200, body: Data("{\"display_name\":\"Ada\"}".utf8))
            default: return nil
            }
        }
        let session = FakeSession()
        let loopback = FakeLoopback(session: session)
        let name = try await client.connect(loopback: loopback) { url in
            let items = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []
            let state = items.first { $0.name == "state" }?.value ?? ""
            session.push("GET /callback?code=c1&state=\(state) HTTP/1.1")
        }
        XCTAssertEqual(name, "Ada")
        XCTAssertEqual(loopback.ports.withLock { $0 }, [51234])
        XCTAssertTrue(client.isConnected)
        XCTAssertTrue(session.closed.withLock { $0 })
        let exchange = try XCTUnwrap(transport.requests.first)
        XCTAssertEqual(exchange.method, "POST")
        XCTAssertEqual(exchange.headers["Content-Type"], "application/x-www-form-urlencoded")
        let body = form(exchange)
        XCTAssertTrue(body.contains("grant_type=authorization_code"))
        XCTAssertTrue(body.contains("code=c1"))
        XCTAssertTrue(body.contains("redirect_uri=http%3A%2F%2F127.0.0.1%3A51234%2Fcallback"))
        XCTAssertTrue(body.contains("client_id=client-1"))
        XCTAssertTrue(body.contains("code_verifier="))
        let account = try XCTUnwrap(SpotifyClient.refreshName).full
        XCTAssertEqual(account, "integration.spotify.refresh@accounts.spotify.com")
        XCTAssertEqual(backend.read(account: account), Data(refreshValue.utf8))
        let me = try XCTUnwrap(transport.requests.last)
        XCTAssertEqual(me.headers["Authorization"], "Bearer " + accessValue)
    }

    func testConnectNeedsAClientIdAndSendsNothingWithout() async {
        let (client, transport, _) = make(clientId: "  ") { _ in nil }
        do {
            _ = try await client.connect(loopback: FakeLoopback(session: FakeSession())) { _ in }
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .noClientId)
        }
        XCTAssertTrue(transport.requests.isEmpty)
    }

    func testATakenPortSaysSoAsWindowsDoesAndSendsNothing() async {
        let (client, transport, _) = make { _ in nil }
        let loopback = FakeLoopback(session: FakeSession(), busy: true)
        do {
            _ = try await client.connect(loopback: loopback) { _ in XCTFail("no browser on a taken port") }
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .portBusy(51234))
            let shown = "Port 51234 is in use \u{2014} close the app using it and retry"
            XCTAssertEqual(String(describing: error), shown)
        }
        XCTAssertTrue(transport.requests.isEmpty)
    }

    func testRedirectUsesTheConfiguredPort() {
        XCTAssertEqual(SpotifyAuth.redirect(port: 43919), "http://127.0.0.1:43919/callback")
        XCTAssertEqual(Config().integrations.spotifyRedirectPort, 43919)
    }

    func testRefreshesOnceOn401AndRotatesTheRefreshToken() async throws {
        let first = tokenJSON(refresh: nil)
        let rotated = tokenJSON(refresh: rotatedValue)
        let tokenCalls = Locked(0)
        let apiCalls = Locked(0)
        let (client, transport, backend) = make(stored: refreshValue) { request in
            if request.url.path == "/api/token" {
                let call = tokenCalls.withLock { count -> Int in
                    count += 1
                    return count
                }
                return CaptureReply(status: 200, body: Data((call == 1 ? first : rotated).utf8))
            }
            let call = apiCalls.withLock { count -> Int in
                count += 1
                return count
            }
            if call == 1 {
                return CaptureReply(status: 401)
            }
            return jsonReply(200, "{\"devices\":[{\"id\":\"d1\",\"name\":\"Mac\",\"type\":\"Computer\"}]}")
        }
        let found = try await client.devices()
        XCTAssertEqual(found, [SpotifyNamed(id: "d1", name: "Mac", detail: "Computer")])
        XCTAssertEqual(tokenCalls.withLock { $0 }, 2)
        XCTAssertTrue(form(transport.requests[0]).contains("grant_type=refresh_token"))
        let account = try XCTUnwrap(SpotifyClient.refreshName).full
        XCTAssertEqual(backend.read(account: account), Data(rotatedValue.utf8))
    }

    func testConcurrentCallsWithAnExpiredTokenRefreshOnce() async throws {
        let token = tokenJSON(refresh: rotatedValue)
        let tokenCalls = Locked(0)
        let (client, _, _) = make(stored: refreshValue) { request in
            if request.url.path == "/api/token" {
                tokenCalls.withLock { $0 += 1 }
                // Slow enough that the second call arrives while this refresh still runs.
                Thread.sleep(forTimeInterval: 0.3)
                return jsonReply(200, token)
            }
            return jsonReply(200, "{\"devices\":[]}")
        }
        async let first = client.devices()
        async let second = client.devices()
        _ = try await (first, second)
        XCTAssertEqual(tokenCalls.withLock { $0 }, 1)
    }

    func testPersistent401StopsAfterOneRefresh() async {
        let token = tokenJSON(refresh: nil)
        let (client, transport, _) = make(stored: refreshValue) { request in
            jsonReply(request.url.path == "/api/token" ? 200 : 401, token)
        }
        do {
            _ = try await client.devices()
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .api(401))
        }
        XCTAssertEqual(transport.requests.count, 4)
    }

    func testInvalidGrantForgetsTheConnection() async throws {
        let (client, _, backend) = make(stored: refreshValue) { _ in
            CaptureReply(status: 400, body: Data("{\"error\":\"invalid_grant\"}".utf8))
        }
        await client.load()
        XCTAssertTrue(client.isConnected)
        do {
            _ = try await client.devices()
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .notConnected)
        }
        XCTAssertFalse(client.isConnected)
        let account = try XCTUnwrap(SpotifyClient.refreshName).full
        XCTAssertNil(backend.read(account: account))
    }

    func testNotConnectedSendsNothing() async {
        let (client, transport, _) = make { _ in nil }
        do {
            try await client.like()
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? SpotifyError, .notConnected)
        }
        XCTAssertTrue(transport.requests.isEmpty)
    }

    func testNoActiveDeviceFallsBackToTheTrackPage() async throws {
        let token = tokenJSON(refresh: nil)
        let (client, _, _) = make(stored: refreshValue) { request in
            switch request.url.path {
            case "/api/token":
                return jsonReply(200, token)
            case "/v1/search":
                return jsonReply(200, "{\"tracks\":{\"items\":[{\"uri\":\"spotify:track:abc123\"}]}}")
            default:
                return jsonReply(404, "{\"error\":{\"status\":404,\"reason\":\"NO_ACTIVE_DEVICE\"}}")
            }
        }
        let played = try await client.playQuery("song")
        XCTAssertEqual(played, .fallback("https://open.spotify.com/track/abc123"))
    }

    func testPlaylistsFilterByName() async throws {
        let token = tokenJSON(refresh: nil)
        let lists =
            "{\"items\":[{\"name\":\"Gym Mix\",\"uri\":\"spotify:playlist:1\"},{\"name\":\"Sleep\","
            + "\"uri\":\"spotify:playlist:2\"},null]}"
        let (client, transport, _) = make(stored: refreshValue) { request in
            jsonReply(200, request.url.path == "/api/token" ? token : lists)
        }
        let found = try await client.playlists("gym")
        XCTAssertEqual(found, [SpotifyNamed(id: "spotify:playlist:1", name: "Gym Mix", detail: "")])
        XCTAssertEqual(transport.requests.last?.url.query, "limit=50")
    }

    func testTrackWebLinkTakesOnlyTrackUris() {
        XCTAssertEqual(MediaLinks.spotifyWeb(uri: "spotify:track:A1b2"), "https://open.spotify.com/track/A1b2")
        XCTAssertNil(MediaLinks.spotifyWeb(uri: "spotify:album:A1b2"))
        XCTAssertNil(MediaLinks.spotifyWeb(uri: "spotify:track:../x"))
        XCTAssertNil(MediaLinks.spotifyWeb(uri: "spotify:track:"))
    }

    // MARK: YouTube

    func testYoutubeFirstMapsTheVideoAndFallsBack() async {
        let key = SecretString("yt-" + "key")
        let hit = FakeTransport { _ in
            CaptureReply(status: 200, body: Data("{\"items\":[{\"id\":{\"videoId\":\"abc_12-3\"}}]}".utf8))
        }
        let url = await YoutubeSearch.first(hit, key: key, query: "lofi beats")
        XCTAssertEqual(url, "https://www.youtube.com/watch?v=abc_12-3")
        let sent = hit.requests.first?.url.absoluteString ?? ""
        XCTAssertTrue(sent.hasPrefix("https://www.googleapis.com/youtube/v3/search?part=snippet&type=video"))
        XCTAssertTrue(sent.contains("maxResults=1&q=lofi%20beats&key=yt-key"))
        let refused = FakeTransport { _ in CaptureReply(status: 403) }
        let none = await YoutubeSearch.first(refused, key: key, query: "x")
        XCTAssertNil(none)
        XCTAssertNil(YoutubeSearch.watchURL(Data("{\"items\":[{\"id\":{\"videoId\":\"a/b\"}}]}".utf8)))
    }

    func testYoutubeApiOffSendsNothing() async {
        let (client, transport, backend) = make { _ in nil }
        if let name = SpotifyClient.youtubeName {
            _ = backend.write(account: name.full, value: Data("yt-key".utf8))
        }
        let url = await client.youtubeFirst("x")
        XCTAssertNil(url)
        XCTAssertTrue(transport.requests.isEmpty)
    }

    // MARK: media rows

    func testConnectedRowsAppearOnlyWhenConnected() async throws {
        let (client, _, _) = make(stored: refreshValue) { _ in nil }
        let media = MediaFeature(backend: FakeMediaBackend(), opener: FakeOpener(), spotify: client)
        XCTAssertTrue(media.query(commandInput("queue song")).isEmpty)
        XCTAssertEqual(media.query(commandInput("play x on spotify")).count, 1)
        await client.load()
        XCTAssertEqual(media.query(commandInput("queue song")).first?.title, "Queue song on Spotify")
        XCTAssertEqual(media.query(commandInput("like")).first?.payload.string("sp"), "like")
        XCTAssertEqual(media.query(commandInput("devices")).first?.title, "Spotify devices")
        XCTAssertEqual(media.query(commandInput("playlist gym")).first?.payload.string("q"), "gym")
        let rows = media.query(commandInput("play x on spotify"))
        XCTAssertEqual(rows.map(\.title), ["Play x on Spotify", "Search Spotify for x"])
    }

    func testSettingsBindTheYoutubeKeyAndCheckTheClientId() throws {
        var config = Config()
        let youtube = try XCTUnwrap(SpotifyClient.youtubeName)
        XCTAssertNoThrow(try SecretSettings.validate(config, youtube, acknowledged: true))
        // The refresh token is written by the sign-in only, never from the key dialog.
        let refresh = try XCTUnwrap(SpotifyClient.refreshName)
        XCTAssertThrowsError(try SecretSettings.validate(config, refresh, acknowledged: true))
        try IntegrationSettings.set(.spotifyClientId, " abc123 ", in: &config) { _ in false }
        XCTAssertEqual(config.integrations.spotifyClientId, "abc123")
        XCTAssertThrowsError(try IntegrationSettings.set(.spotifyClientId, "bad id!", in: &config) { _ in false })
    }

    func testMediaParsesTheConnectedAsks() {
        XCTAssertEqual(MediaAsk.parse("Queue  Song "), .queue("Song"))
        XCTAssertEqual(MediaAsk.parse("playlist gym mix"), .playlist("gym mix"))
        XCTAssertEqual(MediaAsk.parse("queue"), nil)
        XCTAssertEqual(MediaAsk.parse("LIKE"), .like)
        XCTAssertEqual(MediaAsk.parse(" devices"), .devices)
    }
}

/// A reply with `json` as its body.
private func jsonReply(_ status: Int, _ json: String) -> CaptureReply {
    CaptureReply(status: status, body: Data(json.utf8))
}
