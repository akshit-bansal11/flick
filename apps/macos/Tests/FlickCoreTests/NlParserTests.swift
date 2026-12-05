import XCTest

@testable import FlickCore

final class NlParserTests: XCTestCase {
    private typealias Case = (String, [String], [KnownRoot], [String], DateRange?)

    private let images = ["jpg", "jpeg", "png", "webp", "heic", "gif", "bmp"]
    private let sheets = ["xlsx", "xls", "csv"]
    private let documents = ["docx", "doc", "odt", "rtf", "txt"]
    private let slides = ["pptx", "ppt", "odp"]
    private let videos = ["mp4", "mkv", "mov", "avi", "webm"]
    private let audio = ["mp3", "flac", "wav", "m4a", "ogg"]
    private let archives = ["zip", "7z", "rar", "tar", "gz"]
    private let pdf = ["pdf"]

    private func day(_ year: Int, _ month: Int, _ day: Int) -> CivilDate { CivilDate(year, month, day) }

    private func span(_ from: (Int, Int, Int), _ to: (Int, Int, Int)) -> DateRange? {
        DateRange(day(from.0, from.1, from.2), day(to.0, to.1, to.2))
    }

    private func one(_ at: (Int, Int, Int)) -> DateRange? { span(at, at) }

    // MARK: dates

    func testCivilDateArithmetic() {
        XCTAssertEqual(CivilDate(1970, 1, 1).days, 0)
        XCTAssertEqual(CivilDate(days: 0), CivilDate(1970, 1, 1))
        XCTAssertEqual(CivilDate(2024, 5, 15).weekday, 2, "Wednesday")
        XCTAssertEqual(CivilDate(1970, 1, 1).weekday, 3, "Thursday")
        XCTAssertEqual(CivilDate(2024, 3, 1).adding(days: -1), CivilDate(2024, 2, 29))
        XCTAssertEqual(CivilDate(2023, 3, 1).adding(days: -1), CivilDate(2023, 2, 28))
        XCTAssertEqual(CivilDate.lastDay(year: 2024, month: 12), CivilDate(2024, 12, 31))
        XCTAssertEqual(CivilDate.lastDay(year: 2024, month: 2), CivilDate(2024, 2, 29))
        for days in stride(from: -800_000, through: 800_000, by: 997) {
            XCTAssertEqual(CivilDate(days: days).days, days)
        }
        XCTAssertLessThan(CivilDate(2024, 5, 14), CivilDate(2024, 5, 15))
    }

    // MARK: phrases

    func testPhrases() {
        // today = Wednesday 2024-05-15
        let today = day(2024, 5, 15)
        let none: [String] = []
        let cases: [Case] = [
            ("open my pfp from pictures", none, [.pictures], images, nil),
            ("pdf from yesterday", none, [], pdf, one((2024, 5, 14))),
            ("the invoice i downloaded last week", ["invoice"], [], none, span((2024, 5, 6), (2024, 5, 12))),
            ("screenshots from today", none, [], images, one((2024, 5, 15))),
            ("budget sheet", ["budget"], [], sheets, nil),
            ("resume.pdf", ["resume"], [], pdf, nil),
            ("photos from march", none, [], images, span((2024, 3, 1), (2024, 3, 31))),
            ("song from downloads", none, [.downloads], audio, nil),
            ("that deck from last month", none, [], slides, span((2024, 4, 1), (2024, 4, 30))),
            ("notes on desktop", ["notes"], [.desktop], none, nil),
            ("video from 3 days ago", none, [], videos, one((2024, 5, 12))),
            ("files from monday", none, [], none, one((2024, 5, 13))),
            ("find tax return in my documents", ["tax", "return"], [.documents], none, nil),
            ("show me the report on the desktop", ["report"], [.desktop], none, nil),
            ("get my music from the music folder", none, [.music], audio, nil),
            ("downloads folder zip", none, [.downloads], archives, nil),
            ("archive from this week", none, [], archives, span((2024, 5, 13), (2024, 5, 19))),
            ("slides from this month", none, [], slides, span((2024, 5, 1), (2024, 5, 31))),
            ("spreadsheet from last year", none, [], sheets, span((2023, 1, 1), (2023, 12, 31))),
            ("excel this year", none, [], sheets, span((2024, 1, 1), (2024, 12, 31))),
            ("document from last 7 days", none, [], documents, span((2024, 5, 8), (2024, 5, 15))),
            ("movie called inception", ["inception"], [], videos, nil),
            ("image named logo", ["logo"], [], images, nil),
            ("clip from friday", none, [], videos, one((2024, 5, 10))),
            ("notes from wednesday", ["notes"], [], none, one((2024, 5, 8))),
            ("report in june", ["report"], [], none, span((2023, 6, 1), (2023, 6, 30))),
            ("report in may", ["report"], [], none, span((2024, 5, 1), (2024, 5, 31))),
            ("report in december", ["report"], [], none, span((2023, 12, 1), (2023, 12, 31))),
            ("a .pdf", none, [], pdf, nil),
            (".docx contract", ["contract"], [], ["docx"], nil),
            ("Notes.TXT", ["notes"], [], ["txt"], nil),
            ("PHOTOS FROM PICTURES!", none, [.pictures], images, nil),
            ("budget, sheet.", ["budget"], [], sheets, nil),
            ("pictures folder holiday", ["holiday"], [.pictures], none, nil),
            ("holiday photos from the pictures folder", ["holiday"], [.pictures], images, nil),
            (
                "meeting notes from last month on desktop", ["meeting", "notes"], [.desktop], none,
                span((2024, 4, 1), (2024, 4, 30))
            ),
            (
                "find the pdf called taxes from last year", ["taxes"], [], pdf, span((2023, 1, 1), (2023, 12, 31))
            ),
            ("pic pdf", none, [], images + pdf, nil),
            ("photo photos", none, [], images, nil),
            ("which file was modified yesterday", none, [], none, one((2024, 5, 14))),
            ("hello", ["hello"], [], none, nil),
            ("", none, [], none, nil),
            ("open", none, [], none, nil),
            ("last", none, [], none, nil),
            ("in videos", none, [.videos], none, nil),
            ("ppt from the docs", none, [.documents], slides, nil),
            ("song track 2 days ago", none, [], audio, one((2024, 5, 13))),
            ("report today yesterday", ["report"], [], none, one((2024, 5, 14))),
        ]
        XCTAssertGreaterThanOrEqual(cases.count, 40)
        for (input, terms, roots, exts, modified) in cases {
            let parsed = NlParser.parse(input, today: today)
            XCTAssertEqual(parsed.terms, terms, "terms: \(input)")
            XCTAssertEqual(parsed.roots, roots, "roots: \(input)")
            XCTAssertEqual(parsed.exts, exts, "exts: \(input)")
            XCTAssertEqual(parsed.modified, modified, "modified: \(input)")
        }
    }

    func testTheSameWeekdayIsAWeekAgoAndJanuaryRollsBack() {
        XCTAssertEqual(NlParser.parse("monday", today: day(2024, 5, 13)).modified, one((2024, 5, 6)))
        XCTAssertEqual(
            NlParser.parse("last month", today: day(2024, 1, 10)).modified, span((2023, 12, 1), (2023, 12, 31)))
    }

    func testNaturalDetection() {
        for text in [
            "open my file", "a b c", "from x", "the x", "last", "yesterday", "invoice.pdf in", "My Photo",
        ] {
            XCTAssertTrue(NlParser.isNatural(text), text)
        }
        for text in ["", "budget", "budget sheet", "notes pdf", "Chrome"] {
            XCTAssertFalse(NlParser.isNatural(text), text)
        }
    }

    func testExecutableTypesAreRecognised() {
        for ext in [
            "exe", ".EXE", "bat", "cmd", "ps1", "lnk", "msi", "vbs", "com", "scr", "js", "app", "command", "dmg",
        ] {
            XCTAssertTrue(NlParser.isExecutable(ext), ext)
        }
        for ext in ["pdf", ".png", "txt", ""] {
            XCTAssertFalse(NlParser.isExecutable(ext), ext)
        }
        XCTAssertTrue(NlParser.isExecutable("EXE. "))
        XCTAssertTrue(NlParser.isExecutable("exe:Zone.Identifier"))
    }

    func testOnlyPlainDocumentsAndMediaMayOpenFromAPhrase() {
        for ext in ["pdf", ".PNG", "docx", "mp4", "md", "pdf. "] {
            XCTAssertTrue(NlParser.mayAutoOpen(ext), ext)
        }
        for ext in ["exe", "lnk", "xlsm", "zip", "unknownext", "", "pdf:evil.exe", "app", "sh", "command", "dmg"] {
            XCTAssertFalse(NlParser.mayAutoOpen(ext), ext)
        }
    }
}
