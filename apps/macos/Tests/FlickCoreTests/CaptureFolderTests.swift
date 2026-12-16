import XCTest

@testable import FlickCore

/// `commands/snip_files.rs` folder tests, ported, and the first run's folder step.
final class CaptureFolderTests: XCTestCase {
    private let pictures = URL(fileURLWithPath: "/Users/a/Pictures", isDirectory: true)
    private let fine: (URL) -> String? = { _ in nil }

    func testEmptyIsPicturesApp() {
        let shown = CaptureFolderRules.resolve("", pictures: pictures).path
        XCTAssertEqual(shown, "/Users/a/Pictures/\(Brand.displayName)")
        XCTAssertEqual(CaptureFolderRules.resolve(" /Volumes/D/Shots ", pictures: pictures).path, "/Volumes/D/Shots")
    }

    func testAFolderMustBeAFullPathThatCanBeCreated() {
        XCTAssertNil(CaptureFolderRules.check("", creatable: fine))
        XCTAssertNil(CaptureFolderRules.check("/Volumes/D/Shots", creatable: fine))
        XCTAssertEqual(CaptureFolderRules.check("Shots", creatable: fine)?.code, "invalid_folder")
        XCTAssertEqual(CaptureFolderRules.check("~/Shots", creatable: fine)?.code, "invalid_folder")
        let readOnly = CaptureFolderRules.check("/System/Shots") { _ in "/System cannot be written" }
        XCTAssertEqual(readOnly?.code, "invalid_folder")
        XCTAssertTrue(readOnly?.message.contains("/System cannot be written") ?? false)
    }

    func testSetKeepsTheRestOfTheTableAndRefusesABadFolder() throws {
        var config = Config()
        config.features["snip"] = TomlTable(["record_format": .string("wmv")])
        try CaptureFolderRules.set("/Volumes/D/Shots", in: &config, creatable: fine)
        XCTAssertEqual(config.features["snip"]?["folder"], .string("/Volumes/D/Shots"))
        XCTAssertEqual(config.features["snip"]?["record_format"], .string("wmv"))
        XCTAssertThrowsError(try CaptureFolderRules.set("relative", in: &config, creatable: fine))
        XCTAssertEqual(SnipOptions(config).folder, "/Volumes/D/Shots")
        try CaptureFolderRules.set("", in: &config, creatable: fine)
        XCTAssertEqual(SnipOptions(config).folder, "")
    }

    func testInsideTheAppIsFlagged() {
        let app = URL(fileURLWithPath: "/Applications/Flick.app")
        let inside = URL(fileURLWithPath: "/Applications/Flick.app/Contents/x")
        XCTAssertTrue(CaptureFolderRules.isInsideApp(inside, app: app))
        XCTAssertFalse(CaptureFolderRules.isInsideApp(URL(fileURLWithPath: "/Applications/Flick.apps"), app: app))
        XCTAssertFalse(CaptureFolderRules.isInsideApp(pictures, app: app))
    }

    func testFirstRunEndsWithTheSkippableFolderStep() {
        XCTAssertEqual(FirstRun.after(.welcome), .ask)
        XCTAssertEqual(FirstRun.after(.note), .ask)
        XCTAssertEqual(FirstRun.after(.ask), .folder)
        XCTAssertNil(FirstRun.after(.folder))
        // Skipping writes nothing: the folder stays empty, which is the default.
        var config = Config()
        FirstRun.complete(&config)
        XCTAssertEqual(SnipOptions(config).folder, "")
        XCTAssertTrue(config.general.firstRunDone)
    }
}
