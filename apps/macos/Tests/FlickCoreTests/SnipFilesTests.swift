import XCTest

@testable import FlickCore

/// `crates/snip/src/{encode,files}.rs` tests and the F, A and E rows of `vectors/snip.txt` (the Windows-path U rows
/// are pinned here in POSIX spelling).
final class SnipFilesTests: XCTestCase {
    private let dir = URL(fileURLWithPath: "/tmp/captures", isDirectory: true)

    /// Indices written as `a;b`, `a..b` or `-`.
    private func taken(_ text: String) -> [Int] {
        if text == "-" {
            return []
        }
        if let range = text.range(of: "..") {
            let (low, high) = (Int(text[..<range.lowerBound]) ?? 0, Int(text[range.upperBound...]) ?? 0)
            return Array(low...high)
        }
        return text.split(separator: ";").compactMap { Int($0) }
    }

    /// Writes with every name in `taken` already on disk; the name chosen, or `err`.
    private func written(_ stem: String, _ ext: String, taken: [Int]) -> String {
        let names = Set(taken.map { SnipFiles.name(stem, $0, ext) })
        let put: (Data, URL) throws -> Void = { _, file in
            if names.contains(file.lastPathComponent) {
                throw CocoaError(.fileWriteFileExists)
            }
        }
        do {
            return try SnipFiles.write(Data(), in: dir, stem: stem, ext: ext, put: put).lastPathComponent
        } catch {
            return "err"
        }
    }

    func testFileNamesFollowTheVectors() throws {
        for row in try Vectors.rows("snip.txt") where row[0] == "F" {
            let parts = row[2].split(separator: " ").compactMap { Int($0) }
            let stem = "\(row[1])-\(SnipFiles.stamp(parts))"
            XCTAssertEqual(written(stem, row[3], taken: taken(row[4])), row[5], row.joined(separator: " | "))
        }
    }

    func testAreasAndFormatsParseAsTheVectorsSay() throws {
        for row in try Vectors.rows("snip.txt") where row[0] == "A" {
            let text = row[2] == "-" ? "" : row[2]
            switch row[1] {
            case "area": XCTAssertEqual(SnipArea(rawValue: text) == nil ? "err" : "ok", row[3], text)
            case "shot_format": XCTAssertEqual(SnipFormat.parse(text) == nil ? "err" : "ok", row[3], text)
            default: continue  // Sound and record formats come with Record.
            }
        }
        for row in try Vectors.rows("snip.txt") where row[0] == "E" && row[1] == "shot_format" {
            XCTAssertEqual(SnipFormat.parse(row[2])?.ext, row[3])
        }
    }

    func testASecondShotInTheSameSecondGetsMinusOne() {
        XCTAssertEqual(written("shot-20261215-093000", "png", taken: [0]), "shot-20261215-093000-1.png")
        XCTAssertEqual(written("shot-20261215-093000", "png", taken: Array(0..<100)), "err")
    }

    func testSaveMessagesNameWhatFailed() {
        let saved = SnipError.save("disk full").message
        XCTAssertEqual(saved, "Could not save the screenshot: disk full. It is on the clipboard.")
        XCTAssertEqual(SnipError.saveRecording("disk full").message, "Could not create the recording file: disk full")
        let put: (Data, URL) throws -> Void = { _, _ in throw CocoaError(.fileWriteOutOfSpace) }
        XCTAssertThrowsError(
            try SnipFiles.write(
                Data(), in: dir, stem: "rec", ext: "mp4", failure: SnipError.saveRecording, put: put, remove: { _ in })
        ) { error in
            XCTAssertTrue((error as? SnipError)?.message.hasPrefix("Could not create the recording file") == true)
        }
    }

    func testAFailedWriteRemovesThePartialFile() {
        var removed: [URL] = []
        let put: (Data, URL) throws -> Void = { _, _ in throw CocoaError(.fileWriteOutOfSpace) }
        XCTAssertThrowsError(
            try SnipFiles.write(
                Data([1]), in: dir, stem: "shot-x", ext: "png", put: put, remove: { removed.append($0) })
        ) { error in
            XCTAssertEqual((error as? SnipError)?.code, "save")
        }
        XCTAssertEqual(removed.map(\.lastPathComponent), ["shot-x.png"])
    }

    func testWritesARealFileOnce() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let first = try SnipFiles.write(Data([1]), in: folder, stem: "shot-a", ext: "png")
        let second = try SnipFiles.write(Data([2]), in: folder, stem: "shot-a", ext: "png")
        XCTAssertEqual([first, second].map(\.lastPathComponent), ["shot-a.png", "shot-a-1.png"])
        XCTAssertEqual(try Data(contentsOf: first), Data([1]))
    }

    func testStampIsLocalTimeWithZeroPadding() {
        XCTAssertEqual(SnipFiles.stamp([2026, 1, 5, 9, 3, 7]), "20260105-090307")
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "UTC") ?? calendar.timeZone
        XCTAssertEqual(SnipFiles.stamp(Date(timeIntervalSince1970: 0), calendar: calendar), "19700101-000000")
    }

    func testInsideIsWholeComponentsWithoutCase() {
        XCTAssertTrue(SnipFiles.isInside("/Users/a/Flick", "/Users/a/Flick"))
        XCTAssertTrue(SnipFiles.isInside("/Users/a/Flick/shots", "/Users/a/Flick"))
        XCTAssertTrue(SnipFiles.isInside("/USERS/A/FLICK/Shots", "/users/a/flick"))
        XCTAssertTrue(SnipFiles.isInside("/Users/a/Flick/x/../b", "/Users/a/Flick"))
        XCTAssertFalse(SnipFiles.isInside("/Users/a/Flick2", "/Users/a/Flick"))
        XCTAssertFalse(SnipFiles.isInside("/Users/a/Other", "/Users/a/Flick"))
        XCTAssertFalse(SnipFiles.isInside("/Users/a/Flick", "/Users/a/Flick/shots"))
        XCTAssertFalse(SnipFiles.isInside("/Users/a/Flick", ""))
    }

    func testFormatsOfferedAreWhatImageIoWritesWithPngAsTheFallback() {
        let types = ["public.jpeg", "public.png", "com.microsoft.bmp", "public.tiff"]
        let offered = SnipFormat.offered(types: types)
        XCTAssertEqual(offered, [.png, .jpg, .bmp])
        XCTAssertEqual(SnipFormat.effective("webp", offered: offered), .png)
        XCTAssertEqual(SnipFormat.effective("jpg", offered: offered), .jpg)
        XCTAssertEqual(SnipFormat.effective("gif", offered: offered), .png)
        XCTAssertEqual(SnipFormat.jpg.mime, "image/jpeg")
        XCTAssertEqual(SnipFormat.compression(0), 0.01)
        XCTAssertEqual(SnipFormat.compression(150), 1)
        XCTAssertEqual(
            SnipFiles.defaultDir(pictures: URL(fileURLWithPath: "/Users/a/Pictures"), app: "Flick").path,
            "/Users/a/Pictures/Flick")
    }
}
