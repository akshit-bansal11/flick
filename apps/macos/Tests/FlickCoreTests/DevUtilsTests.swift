import XCTest

@testable import FlickCore

final class DevUtilsTests: XCTestCase {
    private func calcInput(_ text: String) -> Input {
        Input(raw: text, text: text, mode: .calc, seq: 1)
    }

    private func bytes(_ hex: String) -> [UInt8] {
        let digits = Array(hex)
        return stride(from: 0, to: digits.count, by: 2).compactMap { UInt8(String(digits[$0..<($0 + 2)]), radix: 16) }
    }

    /// The parse result as one word, as the Rust writer prints it.
    private func parsed(_ text: String) -> String {
        guard let command = DevCommand.parse(text) else { return "-" }
        switch command {
        case .uuidV4: return "uuid4"
        case .uuidV7: return "uuid7"
        case .ulid: return "ulid"
        case .password(let length): return "password:\(length)"
        case .base64Encode(let text): return "b64enc:\(text)"
        case .base64Decode(let text): return "b64dec:\(text)"
        case .urlEncode(let text): return "urlenc:\(text)"
        case .urlDecode(let text): return "urldec:\(text)"
        case .sha256(let text): return "sha256:\(text)"
        case .sha512(let text): return "sha512:\(text)"
        case .timestamp(let argument): return argument.map { "ts:\($0)" } ?? "ts"
        case .json(let text): return "json:\(text)"
        }
    }

    func testDevUtilsVectors() throws {
        let rows = try Vectors.rows("devutils.txt")
        XCTAssertGreaterThan(rows.count, 80)
        let utc = TimeZone(identifier: "UTC") ?? .current
        let feature = DevUtilsFeature(clock: PinnedUnixClock(ms: midMonthMs(1)), zone: utc)
        for row in rows {
            switch row[0] {
            case "P":
                XCTAssertEqual(parsed(row.count > 1 ? row[1] : ""), row.last, row[1])
            case "Q":
                let items = feature.query(calcInput(row[1]))
                let index = Int(row[2]) ?? -1
                guard items.indices.contains(index) else {
                    XCTFail("\(row[1]): no row \(index)")
                    continue
                }
                XCTAssertEqual(items[index].title, row[3], row[1])
                XCTAssertEqual(items[index].subtitle, row[4], row[1])
                XCTAssertEqual(items[index].payload.string("value"), row[5], row[1])
            case "QN":
                XCTAssertTrue(feature.query(calcInput(row[1])).isEmpty, row[1])
            case "JE":
                let items = feature.query(calcInput(row[1]))
                XCTAssertEqual(items.map(\.subtitle), ["Invalid JSON"], row[1])
            case "U4":
                XCTAssertEqual(DevIds.uuidV4(bytes(row[1])), row[2])
            case "U7":
                XCTAssertEqual(DevIds.uuidV7(nowMs: UInt64(row[1]) ?? 0, bytes(row[2])), row[3])
            case "UL":
                XCTAssertEqual(DevIds.ulid(nowMs: UInt64(row[1]) ?? 0, bytes(row[2])), row[3])
            case "PW":
                var state = UInt64(row[2]) ?? 0
                let password = DevPassword.make(Int(row[1]) ?? 0) { bound in
                    state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
                    return Int((state >> 33) % UInt64(bound))
                }
                XCTAssertEqual(password, row[3], "length \(row[1]), seed \(row[2])")
            case "TU":
                XCTAssertEqual((try? DevTime.utc(Int64(row[1]) ?? 0)) ?? "-", row[2], row[1])
            case "TD":
                XCTAssertEqual((try? DevTime.unix(row[1])).map { "\($0)" } ?? "-", row[2], row[1])
            default:
                XCTFail("unknown row \(row)")
            }
        }
    }

    // The Rust unit tests' known answers, so the port is checked before the vector file exists.
    func testKnownAnswers() throws {
        XCTAssertEqual(
            DevEncode.sha256("abc"), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")
        XCTAssertEqual(DevEncode.base64Encode("hello"), "aGVsbG8=")
        XCTAssertEqual(try DevEncode.base64Decode("aGVsbG8="), "hello")
        XCTAssertThrowsError(try DevEncode.base64Decode("not base64!!"))
        XCTAssertThrowsError(try DevEncode.base64Decode("/w==")) { XCTAssertEqual($0 as? DevError, .notText) }
        XCTAssertEqual(DevEncode.urlEncode("a b&c"), "a%20b%26c")
        XCTAssertEqual(try DevEncode.urlDecode("q%3Drust+lang"), "q=rust+lang")
        let ulid = DevIds.ulid(nowMs: 1_469_918_176_385, [UInt8](repeating: 0, count: 10))
        XCTAssertEqual(ulid.prefix(10), "01ARYZ6S41")
        XCTAssertEqual(try DevTime.utc(1_700_000_000), "2023-11-14 22:13:20 UTC")
        XCTAssertEqual(try DevTime.unix("2023-11-14 22:13:20"), 1_700_000_000)
        let pretty = "{\n  \"a\": 1,\n  \"b\": [\n    true,\n    null\n  ]\n}"
        XCTAssertEqual(try DevJson.format(#"{"b":[true,null],"a":1}"#), pretty)
        XCTAssertThrowsError(try DevJson.format("{'a':1}"))
    }

    func testQueryRows() {
        let now: Int64 = 1_700_000_000_123
        let kolkata = TimeZone(identifier: "Asia/Kolkata") ?? .current
        let feature = DevUtilsFeature(clock: PinnedUnixClock(ms: now), zone: kolkata)
        let stamps = feature.query(calcInput("ts"))
        XCTAssertEqual(stamps.map(\.title), ["1700000000", "1700000000123", "2023-11-14T22:13:20Z"])
        XCTAssertEqual(stamps.map(\.id), ["devutils:0", "devutils:1", "devutils:2"])
        XCTAssertEqual(stamps.map(\.score), [1000, 999, 998])
        let local = feature.query(calcInput("ts 1700000000"))
        XCTAssertEqual(local.last?.title, "2023-11-15 03:43:20 +05:30")
        XCTAssertEqual(local.last?.subtitle, "Local time")
        let uuid = feature.query(calcInput("uuid v7")).first?.title ?? ""
        XCTAssertTrue(uuid.hasPrefix("018bcfe5-687b-7"), uuid)
        let password = feature.query(calcInput("pw 32")).first
        XCTAssertEqual(password?.title.count, 32)
        XCTAssertEqual(password?.subtitle, "Password, 32 characters")
        XCTAssertNotEqual(feature.query(calcInput("uuid")).first?.title, feature.query(calcInput("uuid")).first?.title)
        XCTAssertEqual(feature.query(calcInput("ulid")).first?.title.count, 26)
        XCTAssertTrue(feature.query(calcInput("hello")).isEmpty)
    }

    func testDevUtilsQuerySpeed() {
        let feature = DevUtilsFeature(clock: PinnedUnixClock(ms: midMonthMs(1)))
        let texts = [
            "b64 enc hello world", "sha256 hello", "sha512 hello", "url enc a b&c", "uuid", "ulid", "pw 20",
            "ts 1700000000", #"json {"a":[1,2,{"b":null}]}"#, "hello",
        ]
        let inputs = texts.map(calcInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        // The 0.5 ms budget is asserted by the release step in macos.yml; a debug build is several times slower.
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: devutils query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
