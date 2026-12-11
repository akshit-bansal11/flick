import XCTest

@testable import FlickCore

final class TomlTests: XCTestCase {
    private func parse(_ text: String) throws -> TomlTable {
        try TomlParser.parse(text)
    }

    func testScalars() throws {
        let table = try parse(
            """
            name = "flick"
            count = 42
            ratio = 0.5
            on = true
            literal = 'C:\\path'
            """)
        XCTAssertEqual(table["name"], .string("flick"))
        XCTAssertEqual(table["count"], .integer(42))
        XCTAssertEqual(table["ratio"], .float(0.5))
        XCTAssertEqual(table["on"], .bool(true))
        XCTAssertEqual(table["literal"], .string("C:\\path"))
    }

    func testStringEscapes() throws {
        let table = try parse(#"s = "a\tb\n\"q\" \u00e9""#)
        XCTAssertEqual(table["s"]?.string, "a\tb\n\"q\" \u{e9}")
    }

    func testTablesDottedKeysAndComments() throws {
        let table = try parse(
            """
            # a comment
            a.b = 1 # trailing
            [x.y]
            z = "w"
            [x]
            q = false
            """)
        XCTAssertEqual(table["a"]?.table?["b"], .integer(1))
        XCTAssertEqual(table["x"]?.table?["y"]?.table?["z"], .string("w"))
        XCTAssertEqual(table["x"]?.table?["q"], .bool(false))
    }

    func testArraysArraysOfTablesAndInlineTables() throws {
        let table = try parse(
            """
            list = [1, 2, 3]
            names = ["a", "b"]
            inline = { k = "v", n = 2 }
            [[rows]]
            id = 1
            [[rows]]
            id = 2
            """)
        XCTAssertEqual(table["list"]?.array, [.integer(1), .integer(2), .integer(3)])
        XCTAssertEqual(table["names"]?.array, [.string("a"), .string("b")])
        XCTAssertEqual(table["inline"]?.table?["n"], .integer(2))
        XCTAssertEqual(table["rows"]?.array?.count, 2)
        XCTAssertEqual(table["rows"]?.array?.last?.table?["id"], .integer(2))
    }

    func testDateTimeKeepsItsText() throws {
        let table = try parse("when = 1979-05-27")
        guard case .datetime(let text)? = table["when"] else {
            return XCTFail("not a date: \(String(describing: table["when"]))")
        }
        XCTAssertEqual(text, "1979-05-27")
        XCTAssertEqual(try parse(TomlWriter.write(table)), table)
    }

    func testBadSyntaxThrows() {
        XCTAssertThrowsError(try parse("schema_version = [")) { error in
            XCTAssertTrue(error is TomlError)
        }
        XCTAssertThrowsError(try parse("a = 1\na = 2"))
        XCTAssertThrowsError(try parse("[t]\n[t]"))
    }

    func testLeadingByteOrderMarkIsSkipped() throws {
        XCTAssertEqual(try parse("\u{FEFF}a = 1")["a"], .integer(1))
    }

    func testWriterSortsKeysAndPutsScalarsBeforeTables() {
        var table = TomlTable()
        table["z"] = .integer(1)
        table["a"] = .integer(2)
        table.edit("sub") { $0["k"] = .string("v") }
        table["m"] = .bool(true)
        XCTAssertEqual(TomlWriter.write(table), "a = 2\nm = true\nz = 1\n\n[sub]\nk = \"v\"\n")
    }

    func testWriterQuotesKeysAndEscapesStrings() throws {
        var table = TomlTable()
        table["plain-key_1"] = .string("x")
        table["needs quotes"] = .string("tab\t quote\" back\\ nl\n ctl\u{01} del\u{7F}")
        let text = TomlWriter.write(table)
        XCTAssertTrue(text.contains("plain-key_1 = "))
        XCTAssertTrue(text.contains("\"needs quotes\" = "))
        XCTAssertEqual(try parse(text), table)
    }

    func testWriterArraysOfTablesAndNestedTables() throws {
        let text =
            """
            top = 1

            [features.web]
            enabled = true

            [[features.web.shortcuts]]
            keyword = "g"

            [[features.web.shortcuts]]
            keyword = "yt"

            [features.web.shortcuts.nested]
            deep = 1
            """
        let table = try parse(text)
        let again = try parse(TomlWriter.write(table))
        XCTAssertEqual(again, table)
        XCTAssertTrue(TomlWriter.write(table).contains("[[features.web.shortcuts]]"))
    }

    func testWriterKeepsEmptyTablesAndEmptyArrays() throws {
        let table = try parse("[empty]\n[other]\nlist = []\ninline = {}")
        XCTAssertEqual(try parse(TomlWriter.write(table)), table)
    }

    func testWriterFloatsStayFloats() throws {
        var table = TomlTable()
        table["whole"] = .float(7)
        table["frac"] = .float(0.6)
        table["huge"] = .float(1e20)
        table["inf"] = .float(.infinity)
        let again = try parse(TomlWriter.write(table))
        XCTAssertEqual(again["whole"], .float(7))
        XCTAssertEqual(again["frac"], .float(0.6))
        XCTAssertEqual(again["huge"], .float(1e20))
        XCTAssertEqual(again["inf"], .float(.infinity))
    }

    func testArrayOfMixedTablesAndScalarsIsWrittenInline() throws {
        var inner = TomlTable()
        inner["k"] = .integer(1)
        var table = TomlTable()
        table["mixed"] = .array([.integer(1), .table(inner)])
        XCTAssertEqual(try parse(TomlWriter.write(table)), table)
    }

    func testWriteThenReadIsIdentityForAWindowsConfigWithBackslashes() throws {
        let text = "[apps]\nskip = [\"target\\\\*\\\\deps\", 'E:\\']\n"
        let table = try parse(text)
        XCTAssertEqual(table["apps"]?.table?["skip"]?.array?.first, .string("target\\*\\deps"))
        XCTAssertEqual(try parse(TomlWriter.write(table)), table)
    }

    func testEditCreatesAndReplacesTables() {
        var table = TomlTable()
        table["a"] = .integer(1)
        table.edit("a") { $0["b"] = .integer(2) }
        XCTAssertEqual(table["a"]?.table?["b"], .integer(2))
        XCTAssertEqual(table.keys, ["a"])
    }
}
