import XCTest

@testable import FlickCore

final class LinksTests: XCTestCase {
    private let home = "/Users/me"

    private func classify(_ text: String) -> LinkTarget? { LinkClassifier.classify(text, home: home) }

    func testLinksAndPathsAreRecognisedAndNormalised() {
        let cases: [(String, LinkTarget?)] = [
            ("https://github.com/x", .url("https://github.com/x")),
            ("HTTP://Example.com", .url("http://example.com/")),
            ("github.com/x", .url("https://github.com/x")),
            ("example.org", .url("https://example.org/")),
            ("  example.org  ", .url("https://example.org/")),
            ("docs.rs.dev:8080/a?b=c", .url("https://docs.rs.dev:8080/a?b=c")),
            ("http://localhost:3000", .url("http://localhost:3000/")),
            ("https://example.com:443/x", .url("https://example.com/x")),
            ("/Users/me/Docs", .path("/Users/me/Docs")),
            ("~/Downloads", .path("/Users/me/Downloads")),
            ("$HOME/Downloads", .path("/Users/me/Downloads")),
            ("${HOME}/Downloads", .path("/Users/me/Downloads")),
            ("/Applications/Safari.app", .path("/Applications/Safari.app")),
        ]
        for (text, expected) in cases {
            XCTAssertEqual(classify(text), expected, text)
        }
    }

    func testTextThatMustNeverBeALinkOrPath() {
        for text in [
            "", "   ", "/", "~", "$HOME", "$HOMEx/a", "~user/a", "file:///etc/passwd", "javascript:alert(1)",
            "ftp://example.com", "https://bank.com@evil.com", "https://user:pw@example.com", "notes.md", "main.py",
            "archive.zip", "photo.mov", "a.sh", "example.invalid", "http://", "https://", "a b.com", "example.com/a b",
            "/a/../b", "~/../x", "/a/b?c", "/a|b", "/a<b", "/a\"b", "/a*b", "example.com\\x", "relative/path",
            "https://exa mple.com", "bit.ly.", "-a.com", "a-.com", "a..com", "example.com:", "example.com:123456",
            "example.com:80a", "https://bücher.com", "line\nbreak.com", "/a\u{7}b",
        ] {
            XCTAssertNil(classify(text), text)
        }
        XCTAssertNil(classify("https://example.com/" + String(repeating: "a", count: 2100)))
        XCTAssertNil(classify("/" + String(repeating: "a", count: 2100)))
    }

    func testSafeDocumentsOpenThemselvesAndEverythingElseOpensItsFolder() {
        for path in ["/a/b.pdf", "/a/b.PDF", "/a/b.docx", "/a/b.mp4", "/a/b.zip", "/a/b.png", "/a/b.pdf/"] {
            XCTAssertTrue(LinkClassifier.isSafeDocument(path), path)
        }
        for path in ["/a/b.app", "/a/b.sh", "/a/b.command", "/a/b.dmg", "/a/b", "/a/b.pdf.", "/a/.bashrc", "/a"] {
            XCTAssertFalse(LinkClassifier.isSafeDocument(path), path)
        }
        XCTAssertEqual(LinkClassifier.openTarget("/a/b.pdf", isDirectory: false), "/a/b.pdf")
        XCTAssertEqual(LinkClassifier.openTarget("/a/dir.app", isDirectory: true), "/a/dir.app")
        XCTAssertEqual(LinkClassifier.openTarget("/a/run.sh", isDirectory: false), "/a")
        XCTAssertEqual(LinkClassifier.openTarget("/run.command", isDirectory: false), "/")
        XCTAssertEqual(LinkClassifier.openTarget("/a/b.app", isDirectory: true, isPackage: true), "/a")
    }

    /// An app bundle is never launched from a link: Enter opens the folder that holds it.
    func testAppBundleOpensItsFolder() {
        XCTAssertEqual(LinksFeature.resolve("/System/Applications/Calculator.app"), "/System/Applications")
        XCTAssertEqual(LinksFeature.resolve("/System/Applications"), "/System/Applications")
    }

    private func item(_ feature: LinksFeature, _ text: String) -> Item? {
        feature.query(Input(raw: text, text: text, mode: .command, seq: 1)).first
    }

    func testTheRowSaysOpenFolderForAnythingNotASafeDocument() throws {
        let feature = LinksFeature(opener: FakeOpener(), home: home)
        let folder = try XCTUnwrap(item(feature, "~/Downloads"))
        XCTAssertEqual(folder.title, "Open folder /Users/me/Downloads")
        XCTAssertEqual(folder.subtitle, "Path")
        let doc = try XCTUnwrap(item(feature, "~/a.pdf"))
        XCTAssertEqual(doc.title, "Open /Users/me/a.pdf")
        let link = try XCTUnwrap(item(feature, "github.com"))
        XCTAssertEqual(link.title, "Open https://github.com/")
        XCTAssertEqual(link.subtitle, "Link")
        XCTAssertEqual(link.id, "links:https://github.com/")
        XCTAssertEqual(link.source, "links")
        XCTAssertNil(item(feature, "hello"))
    }

    func testEnterOpensALinkAndRevalidatesThePayload() async throws {
        let opener = FakeOpener()
        let feature = LinksFeature(opener: opener, home: home)
        let link = try XCTUnwrap(item(feature, "github.com/x"))
        let outcome = try await feature.execute(link, Action(kind: .primary))
        XCTAssertEqual(outcome, .hideLauncher)
        XCTAssertEqual(opener.calls, ["url https://github.com/x"])
        var forged = link
        forged.payload = .object(["target": .string("file:///etc/passwd"), "type": .string("url")])
        var wrongType = link
        wrongType.payload = .object(["target": .string("github.com"), "type": .string("path")])
        for bad in [forged, wrongType] {
            do {
                _ = try await feature.execute(bad, Action(kind: .primary))
                XCTFail("a payload that does not classify must not open")
            } catch {
                XCTAssertEqual(String(describing: error), "not a link or path")
            }
        }
        do {
            _ = try await feature.execute(link, Action(kind: .copyPath))
            XCTFail("only Enter opens")
        } catch {
            XCTAssertEqual(String(describing: error), "unsupported action")
        }
        XCTAssertEqual(opener.calls.count, 1)
    }

    func testAPathOpensItsRealLocationAndAProgramOpensItsFolder() async throws {
        let base = FileManager.default.temporaryDirectory.appendingPathComponent("flick-links-\(UUID())")
        defer { try? FileManager.default.removeItem(at: base) }
        try FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        let doc = base.appendingPathComponent("a.pdf")
        let script = base.appendingPathComponent("run.command")
        try Data("x".utf8).write(to: doc)
        try Data("#!/bin/sh".utf8).write(to: script)
        let link = base.appendingPathComponent("alias.pdf")
        try FileManager.default.createSymbolicLink(at: link, withDestinationURL: script)
        let opener = FakeOpener()
        let feature = LinksFeature(opener: opener, home: home)
        let real = { (url: URL) in url.resolvingSymlinksInPath().path }
        for (typed, opens) in [
            (doc.path, real(doc)), (script.path, real(base)), (base.path, real(base)),
            (link.path, real(base)),
        ] {
            let row = try XCTUnwrap(item(feature, typed))
            _ = try await feature.execute(row, Action(kind: .primary))
            XCTAssertEqual(opener.calls.last, "open \(opens)", typed)
        }
        let gone = try XCTUnwrap(item(feature, base.path + "/missing.pdf"))
        do {
            _ = try await feature.execute(gone, Action(kind: .primary))
            XCTFail("a missing path must not open")
        } catch {
            XCTAssertEqual(String(describing: error), "That path does not exist")
        }
        XCTAssertEqual(opener.calls.count, 4)
    }
}
