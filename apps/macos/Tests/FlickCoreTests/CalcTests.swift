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

    /// The row math/mod.rs shows without currency rates.
    private func answer(_ text: String, _ nowMs: Int64) -> String? {
        CalcZones.convert(text, nowMs: nowMs) ?? CalcEval.evaluate(text)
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
            case "Z":
                XCTAssertEqual(answer(row[2], Int64(row[1]) ?? 0), row[3], row[2])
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
            case "ZR":
                XCTAssertNil(answer(row[2], Int64(row[1]) ?? 0), row[2])
            default:
                XCTFail("unknown row \(row)")
            }
        }
    }

    // The Rust unit tests of calc.rs and zones.rs, so the engine is checked before the vector files exist.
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

    func testTimeZones() {
        XCTAssertEqual(CalcZones.convert("5pm ist in pst", nowMs: midMonthMs(1)), "3:30 AM PST")
        XCTAssertEqual(CalcZones.convert("5pm ist in pst", nowMs: midMonthMs(7)), "4:30 AM PST")
        XCTAssertEqual(CalcZones.convert("17:30 utc to jst", nowMs: midMonthMs(1)), "2:30 AM (next day) JST")
        XCTAssertEqual(CalcZones.convert("now in tokyo", nowMs: midMonthMs(1)), "9:00 PM TOKYO")
        for text in ["hello", "5pm xyz in pst", "25pm ist in pst", "5pm ist in", "2 kg to lb"] {
            XCTAssertNil(CalcZones.convert(text, nowMs: midMonthMs(1)), text)
        }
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
