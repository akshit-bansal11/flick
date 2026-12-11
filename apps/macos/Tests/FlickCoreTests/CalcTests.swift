import CryptoKit
import XCTest

@testable import FlickCore

/// A wall clock stuck at one instant.
struct PinnedUnixClock: UnixClock {
    var ms: Int64

    func unixMs() -> Int64 { ms }
}

/// Noon UTC on 2026-`month`-15, the instants the Rust writer uses.
func midMonthMs(_ month: Int) -> Int64 {
    Int64(CivilDate(2026, month, 15).days) * 86_400_000 + 43_200_000
}

final class CalcTests: XCTestCase {
    /// Inputs this port declines on purpose (no row where Windows shows one). Empty: every calc row must match.
    private let declined: Set<String> = []

    /// The row math/mod.rs shows without currency rates (a time-zone answer's rows joined by " ; "; no calc input is
    /// one), with Berlin as the Mac's zone like the Rust writer.
    private func answer(_ text: String, _ nowMs: Int64) -> String? {
        let berlin = TimeZone(identifier: "Europe/Berlin") ?? .current
        return CalcZones.convert(text, nowMs: nowMs, local: berlin)?.rows.joined(separator: " ; ")
            ?? CalcEval.evaluate(text)
    }

    func testCalcVectors() throws {
        let rows = try Vectors.rows("calc.txt")
        XCTAssertGreaterThan(rows.count, 150)
        for row in rows {
            switch row[0] {
            case "C":
                let got = answer(row[1], midMonthMs(1))
                if got == nil {
                    XCTAssertTrue(declined.contains(row[1]), "\(row[1]): no row, Windows shows \(row[2])")
                } else {
                    XCTAssertEqual(got, row[2], row[1])
                }
            default:
                XCTFail("unknown row \(row)")
            }
        }
    }

    func testRejectVectors() throws {
        let rows = try Vectors.rows("calc-reject.txt")
        XCTAssertGreaterThan(rows.count, 20)
        for row in rows {
            switch row[0] {
            case "R":
                let input = row.count > 1 ? row[1] : ""
                XCTAssertNil(answer(input, midMonthMs(1)), input)
            default:
                XCTFail("unknown row \(row)")
            }
        }
    }

    // The Rust unit tests of calc.rs, so the engine is checked before the vector files exist.
    func testArithmeticUnitsAndBases() {
        XCTAssertEqual(CalcEval.evaluate("2+2*3"), "8")
        XCTAssertTrue(CalcEval.evaluate("2.5 kg to lb")?.hasPrefix("5.51") ?? false)
        XCTAssertTrue(CalcEval.evaluate("255 to hex")?.lowercased().contains("ff") ?? false)
        XCTAssertTrue(CalcEval.evaluate("0xff to decimal")?.contains("255") ?? false)
        XCTAssertEqual(CalcEval.evaluate("1/8"), "0.125")
        XCTAssertEqual(CalcEval.evaluate("10/4"), "2.5")
        XCTAssertEqual(CalcEval.evaluate("2^10"), "1024")
        XCTAssertEqual(CalcEval.evaluate("6 ft to cm"), "182.88 cm")
        XCTAssertEqual(CalcEval.evaluate("100°C to °F"), "212 °F")
        XCTAssertEqual(CalcEval.evaluate("8 bits to bytes"), "1 byte")
    }

    func testRejectsNonMath() {
        for text in ["hello", "notepad", "2++", "", "42", "$5 to eur", "5 usd in inr", "1/0", "5 kg", "9^9^9"] {
            XCTAssertNil(CalcEval.evaluate(text), text)
        }
        XCTAssertNil(CalcEval.evaluate(String(repeating: "1+", count: 500)))
    }

    func testRoundingFollowsFend() {
        XCTAssertEqual(CalcFormat.number(CalcReal(CalcRat(1, 3))).text, "0.3333333333")
        XCTAssertEqual(CalcFormat.number(CalcReal(CalcRat(2, 3))).text, "0.6666666667")
        XCTAssertEqual(CalcFormat.number(CalcReal(CalcRat(-1, 3))).text, "-0.3333333333")
        XCTAssertFalse(CalcFormat.number(CalcReal(CalcRat(1, 3))).complete)
        XCTAssertEqual(CalcFormat.number(CalcReal(255), base: 16).text, "ff")
    }

    func testBigIntegers() {
        let big = CalcBigInt(digits: "123456789012345678901234567890", radix: 10)
        XCTAssertEqual(big?.text(), "123456789012345678901234567890")
        XCTAssertEqual(CalcBigInt(2).power(100).text(), "1267650600228229401496703205376")
        let (quotient, remainder) = CalcBigInt(-7).quotientAndRemainder(dividingBy: CalcBigInt(2))
        XCTAssertEqual(quotient.intValue, -3)
        XCTAssertEqual(remainder.intValue, -1)
        XCTAssertEqual(CalcBigInt.gcd(CalcBigInt(48), CalcBigInt(-18)).intValue, 6)
    }

    /// The Mac zone every `zones.txt` row assumes, read from its `LOCAL` line; never the CI machine's.
    private func vectorsLocal(_ rows: [[String]]) throws -> TimeZone {
        try XCTUnwrap(rows.first { $0[0] == "LOCAL" }.flatMap { TimeZone(identifier: $0[1]) })
    }

    func testZonesVectors() throws {
        let rows = try Vectors.rows("zones.txt")
        let local = try vectorsLocal(rows)
        var counts: [String: Int] = [:]
        for row in rows where row[0] == "Z" {
            counts["\(row[1]) \(row[2])", default: 0] += 1
        }
        XCTAssertGreaterThan(counts.values.reduce(0, +), 100)
        for row in rows {
            switch row[0] {
            case "LOCAL":
                continue
            case "Z":
                let got = CalcZones.convert(row[2], nowMs: Int64(row[1]) ?? 0, local: local)
                let index = (Int(row[3]) ?? 0) - 1
                let text = got.flatMap { $0.rows.indices.contains(index) ? $0.rows[index] : nil }
                XCTAssertEqual(text, row[4], "\(row[2]) row \(row[3]) at \(row[1])")
                XCTAssertEqual(got?.rows.count, counts["\(row[1]) \(row[2])"], "\(row[2]) at \(row[1])")
                XCTAssertEqual(got?.note, row[5] == "-" ? "" : row[5], "\(row[2]) at \(row[1])")
            case "ZR":
                XCTAssertNil(CalcZones.convert(row[2], nowMs: Int64(row[1]) ?? 0, local: local), row[2])
            default:
                XCTFail("unknown row \(row)")
            }
        }
    }

    func testBundledZonesMatchTheirRecordedHash() throws {
        let rows = try Vectors.rows("data-hashes.txt").filter { $0[0] == "F" && $0[2] == "zones/zones.tsv" }
        XCTAssertEqual(rows.count, 1)
        let digest = SHA256.hash(data: try CalcZones.data()).map { String(format: "%02x", $0) }.joined()
        XCTAssertEqual(digest, rows.first?[3])
    }

    // The Rust unit tests of zones.rs that zones.txt does not cover.
    func testTimeZonesLocalAndRejects() throws {
        let berlin = try XCTUnwrap(TimeZone(identifier: "Europe/Berlin"))
        let utc = try XCTUnwrap(TimeZone(identifier: "UTC"))
        XCTAssertEqual(CalcZones.convert("6pm to ist", nowMs: midMonthMs(1), local: utc)?.rows, ["11:30 PM IST"])
        XCTAssertEqual(CalcZones.convert("6pm to ist", nowMs: midMonthMs(7), local: berlin)?.rows, ["9:30 PM IST"])
        XCTAssertEqual(CalcZones.convert("now in tokyo", nowMs: midMonthMs(1), local: berlin)?.note, "")
        let rejects = [
            "hello", "5pm xyz in pst", "25pm ist in pst", "12 in to cm", "1:30 india to atlantis",
            "1 2 3 4 5 6 7 8 9 10 11 12 13 in india", "5pm india to \(String(repeating: "a", count: 41))",
        ]
        for text in rejects {
            XCTAssertNil(CalcZones.convert(text, nowMs: midMonthMs(1), local: berlin), text)
        }
    }

    func testADstGapDropsOnlyItsOwnSourceRows() throws {
        // 8 March 2026: 2:30 does not exist where US clocks jump from 2:00 to 3:00; Arizona and Hawaii keep standard
        // time. 2:30 MST = 9:30 UTC = 15:00 IST; 2:30 HST = 12:30 UTC = 18:00 IST.
        let now = Int64(CivilDate(2026, 3, 8).days) * 86_400_000 + 43_200_000
        let berlin = try XCTUnwrap(TimeZone(identifier: "Europe/Berlin"))
        XCTAssertEqual(
            CalcZones.convert("2:30 usa to india", nowMs: now, local: berlin)?.rows,
            ["3:00 PM INDIA from Arizona (Phoenix)", "6:00 PM INDIA from Hawaii (Honolulu)"])
        // A single source zone in its gap still gives no answer.
        XCTAssertNil(CalcZones.convert("2:30 new york to india", nowMs: now, local: berlin))
    }

    func testZoneQueryItems() throws {
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: midMonthMs(1)))
        let items = feature.query(commandInput("now in usa"))
        XCTAssertEqual(items.count, 7)
        XCTAssertEqual(items.map(\.id).prefix(2), ["math:now in usa", "math:now in usa#1"])
        XCTAssertEqual(items.first?.title.hasSuffix("Eastern (New York)"), true)
        XCTAssertGreaterThan(items[0].score, items[1].score)
        let note = feature.query(commandInput("1:30 indian to sydney"))
        XCTAssertEqual(note.first?.subtitle, "1:30 indian to sydney · 1:30 read as 24-hour time")
    }

    func testZoneQuerySpeed() {
        CalcZones.warm()
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: midMonthMs(1)))
        let texts = [
            "5pm ist in pst", "1:30 indian to sydney", "9am new york to india", "now in usa", "6pm india to canada",
        ]
        let inputs = texts.map(commandInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: zones query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }

    func testQueryItem() throws {
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: midMonthMs(1)))
        try feature.start(makeCtx())
        let items = feature.query(commandInput("  2+2*3 "))
        XCTAssertEqual(items.count, 1)
        XCTAssertEqual(items.first?.id, "math:2+2*3")
        XCTAssertEqual(items.first?.title, "8")
        XCTAssertEqual(items.first?.subtitle, "2+2*3")
        XCTAssertEqual(items.first?.payload.string("value"), "8")
        XCTAssertEqual(items.first?.actions, [.copyResult])
        XCTAssertTrue(feature.query(commandInput("notepad")).isEmpty)
        feature.stop()
    }

    func testMathQuerySpeed() {
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: midMonthMs(1)))
        let texts = [
            "2+2*3", "5 km to miles", "1/7", "sqrt(2)", "100°C to °F", "5pm ist in pst", "notepad", "60 mph to km/h",
            "255 to hex", "1 gallon to liters",
        ]
        let inputs = texts.map(commandInput)
        var times: [Double] = []
        var perText = Array(repeating: [Double](), count: texts.count)
        for round in 0..<1000 {
            let time = milliseconds { _ = feature.query(inputs[round % inputs.count]) }
            times.append(time)
            perText[round % texts.count].append(time)
        }
        let slowest = zip(texts, perText.map(percentile95)).sorted { $0.1 > $1.1 }.prefix(3)
        print("bench: math slowest \(slowest.map { "\($0.0) \($0.1) ms" }.joined(separator: ", "))")
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: math query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
