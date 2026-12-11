import XCTest

@testable import FlickCore

final class MediaTests: XCTestCase {
    private func feature(fail: Bool = false) throws -> (MediaFeature, FakeMediaBackend, FakeOpener) {
        let backend = FakeMediaBackend(fail: fail)
        let opener = FakeOpener()
        let media = MediaFeature(backend: backend, opener: opener)
        try media.start(makeCtx())
        return (media, backend, opener)
    }

    func testParseTable() {
        let cases: [(String, MediaAsk?)] = [
            ("play", .cmd(.play)),
            (" PAUSE ", .cmd(.pause)),
            ("next", .cmd(.next)),
            ("prev", .cmd(.previous)),
            ("Previous", .cmd(.previous)),
            ("play Daft Punk on Spotify", .spotify("Daft Punk")),
            ("PLAY lofi on youtube", .youTube("lofi")),
            ("play on spotify", nil),
            ("play lofi", nil),
            ("player", nil),
            ("pla", nil),
            ("", nil),
        ]
        for (text, want) in cases {
            XCTAssertEqual(MediaAsk.parse(text), want, text)
        }
    }

    func testFuzzyVerbs() {
        XCTAssertEqual(MediaAsk.parse("pasue"), .cmd(.pause))
        XCTAssertEqual(MediaAsk.parse("nxet"), .cmd(.next))
    }

    func testAsksTheMacCannotAnswerGiveNoRows() throws {
        let (media, _, _) = try feature()
        for text in ["stop", "np", "now playing", "like", "devices", "queue song", "playlist gym"] {
            XCTAssertTrue(media.query(commandInput(text)).isEmpty, text)
        }
    }

    func testQueryBuildsLinkRows() throws {
        let (media, _, _) = try feature()
        let spotify = try XCTUnwrap(media.query(commandInput("play a&b on spotify")).first)
        XCTAssertEqual(spotify.title, "Search Spotify for a&b")
        XCTAssertEqual(spotify.payload.string("url"), "https://open.spotify.com/search/a%26b")
        let youtube = try XCTUnwrap(media.query(commandInput("play café on youtube")).first)
        XCTAssertEqual(youtube.payload.string("url"), "https://www.youtube.com/results?search_query=caf%C3%A9")
        let next = try XCTUnwrap(media.query(commandInput("next")).first)
        XCTAssertEqual(next.title, "Next track")
        XCTAssertEqual(next.kind, .media)
    }

    func testExecuteSendsTheKeyAndReportsFailure() async throws {
        let (media, backend, _) = try feature()
        let item = try XCTUnwrap(media.query(commandInput("next")).first)
        let outcome = try await media.execute(item, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(backend.sent, [.next])
        let (broken, _, _) = try feature(fail: true)
        do {
            _ = try await broken.execute(item, Action(kind: .primary))
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("Media control failed"))
        }
    }

    func testExecuteOpensTheLink() async throws {
        let (media, backend, opener) = try feature()
        let item = try XCTUnwrap(media.query(commandInput("play x y on youtube")).first)
        _ = try await media.execute(item, Action(kind: .primary))
        XCTAssertEqual(opener.calls, ["url https://www.youtube.com/results?search_query=x%20y"])
        XCTAssertEqual(backend.sent, [])
    }

    func testOtherActionsAreRefused() async throws {
        let (media, _, _) = try feature()
        let item = try XCTUnwrap(media.query(commandInput("next")).first)
        do {
            _ = try await media.execute(item, Action(kind: .kill))
            XCTFail("expected an error")
        } catch let error as FeatureError {
            XCTAssertEqual(error, .other("unsupported action"))
        }
    }
}
