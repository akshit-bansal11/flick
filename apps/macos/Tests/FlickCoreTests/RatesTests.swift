import XCTest

@testable import FlickCore

final class RatesTests: XCTestCase {
    private let day: Int64 = 86_400_000

    /// The ECB fixture the Rust tests read, from the repo root.
    private func fixture() throws -> String {
        let root = try Vectors.url("README.md").deletingLastPathComponent().deletingLastPathComponent()
        let path = root.appendingPathComponent("crates/features/tests/fixtures/eurofxref-daily.xml")
        return try String(contentsOf: path, encoding: .utf8)
    }

    func testParsesFixture() throws {
        let rates = try MathRates.parse(try fixture(), fetchedAt: 0)
        XCTAssertEqual(rates.date, "2026-10-16")
        XCTAssertEqual(rates.perEur["EUR"], 1)
        XCTAssertEqual(rates.perEur["USD"], 1.1253)
        XCTAssertGreaterThan(rates.perEur.count, 25)
        let gbp = try XCTUnwrap(rates.convert(100, from: "EUR", to: "GBP"))
        XCTAssertEqual(gbp, 84.385, accuracy: 1e-9)
        XCTAssertNil(rates.convert(1, from: "USD", to: "XXX"))
    }

    func testMalformedXml() {
        XCTAssertThrowsError(try MathRates.parse("<a><b></a>", fetchedAt: 0))
        XCTAssertThrowsError(try MathRates.parse("", fetchedAt: 0)) { XCTAssertEqual($0 as? MathRatesError, .empty) }
    }

    func testCommasOnlyGroupThousands() throws {
        let rates = try MathRates.parse(try fixture(), fetchedAt: 0)
        XCTAssertEqual(rates.ask("1,234,567 usd in inr")?.amount, 1_234_567)
        XCTAssertEqual(rates.ask("$ 1,000.5 to Rupees")?.amount, 1000.5)
        XCTAssertEqual(rates.ask("1500 usd in inr")?.amount, 1500)
        // A decimal comma is not read as a thousands group (it would mean 15).
        for text in ["1,5 eur in usd", "1,50 eur in usd", "12,3456 eur in usd", "1,,000 usd in inr"] {
            XCTAssertNil(rates.ask(text), text)
        }
    }

    func testRatesVectors() throws {
        let rows = try Vectors.rows("rates.txt")
        let root = try Vectors.url("rates.txt").deletingLastPathComponent().deletingLastPathComponent()
        var rates: MathRates?
        var codes = 0
        for row in rows {
            switch row[0] {
            case "FIXTURE":
                let xml = try String(contentsOf: root.appendingPathComponent(row[1]), encoding: .utf8)
                rates = try MathRates.parse(xml, fetchedAt: Int64(row[2]) ?? -1)
            case "DATE":
                XCTAssertEqual(rates?.date, row[1])
            case "RATE":
                codes += 1
                XCTAssertEqual(rates?.perEur[row[1]], Double(row[2]), row[1])
            case "ASK":
                let ask = rates?.ask(row[1])
                guard row[2] != "-" else {
                    XCTAssertNil(ask, row[1])
                    continue
                }
                XCTAssertEqual(ask?.amount, Double(row[2]), row[1])
                XCTAssertEqual(ask?.from, row[3], row[1])
                XCTAssertEqual(ask?.to, row[4], row[1])
                let shown = ask.flatMap { rates?.convert($0.amount, from: $0.from, to: $0.to) }
                XCTAssertEqual(shown.map { MathRates.format($0, row[4]) } ?? "-", row[5], row[1])
            case "SUB":
                XCTAssertEqual(rates?.subtitle(row[1], nowMs: Int64(row[2]) ?? 0), row[3], row[2])
            case "FMT":
                XCTAssertEqual(MathRates.format(Double(row[1]) ?? .nan, row[2]), row[3], row[1])
            case "XERR":
                var kind = "parsed"
                do {
                    _ = try MathRates.parse(row[1], fetchedAt: 0)
                } catch MathRatesError.empty {
                    kind = "Empty"
                } catch {
                    kind = "Xml"
                }
                XCTAssertEqual(kind, row[2], row[1])
            default:
                XCTFail("unknown row \(row)")
            }
        }
        XCTAssertEqual(codes, rates?.perEur.count)
    }

    private func rows(_ rates: MathRates) -> [RateRow] {
        rates.perEur.map { code, perEur in
            RateRow(currency: code, perEur: perEur, rateDate: rates.date, fetchedAt: rates.fetchedAt)
        }
    }

    func testFetchesOnceThenServesCurrency() async throws {
        let xml = try fixture()
        let transport = FakeTransport { _ in CaptureReply(status: 200, body: Data(xml.utf8)) }
        let now = midMonthMs(1)
        let store = try Store.openInMemory()
        let feature = MathFeature(transport: transport, clock: PinnedUnixClock(ms: now)) { _ in
            throw CancellationError()
        }
        await feature.refresh(store: store, network: true)
        XCTAssertEqual(transport.requests.map(\.url.absoluteString), [MathRates.url])
        XCTAssertEqual(transport.requests.first?.method, "GET")
        store.flush()
        XCTAssertGreaterThan(try store.ratesLoad().count, 25)
        let item = try XCTUnwrap(feature.query(commandInput("100 usd in inr")).first)
        let rates = try MathRates.parse(xml, fetchedAt: now)
        let amount = try XCTUnwrap(rates.convert(100, from: "USD", to: "INR"))
        XCTAssertEqual(item.title, MathRates.format(amount, "INR"))
        XCTAssertEqual(item.subtitle, "100 usd in inr \u{b7} ECB rates 2026-10-16")
        XCTAssertEqual(item.payload.string("value"), item.title)
    }

    func testFreshCacheSkipsTheNetwork() async throws {
        let now = midMonthMs(1)
        let store = try Store.openInMemory()
        store.ratesUpsert(rows(try MathRates.parse(try fixture(), fetchedAt: now - 3_600_000)))
        store.flush()
        let transport = FakeTransport { _ in nil }
        let waits = Locked<[Int64]>([])
        let feature = MathFeature(transport: transport, clock: PinnedUnixClock(ms: now)) { wait in
            waits.withLock { $0.append(wait) }
            throw CancellationError()
        }
        await feature.refresh(store: store, network: true)
        XCTAssertTrue(transport.requests.isEmpty)
        XCTAssertEqual(waits.withLock { $0 }, [MathFeature.maxAgeMs - 3_600_000])
        XCTAssertFalse(feature.query(commandInput("$20 in inr")).isEmpty)
    }

    func testOfflineShowsTheAge() async throws {
        let now = midMonthMs(1)
        let store = try Store.openInMemory()
        store.ratesUpsert(rows(try MathRates.parse(try fixture(), fetchedAt: now - 5 * day)))
        store.flush()
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: now))
        await feature.refresh(store: store, network: true)
        let item = try XCTUnwrap(feature.query(commandInput("100 eur to gbp")).first)
        XCTAssertEqual(item.subtitle, "100 eur to gbp \u{b7} rates from 5 days ago")
        feature.stop()
        XCTAssertNotEqual(feature.query(commandInput("100 eur to gbp")).first?.subtitle, item.subtitle)
    }

    func testFailedFetchRetriesAfterAMinute() async {
        let transport = FakeTransport { _ in nil }
        let waits = Locked<[Int64]>([])
        let feature = MathFeature(transport: transport, clock: PinnedUnixClock(ms: midMonthMs(1))) { wait in
            waits.withLock { $0.append(wait) }
            if waits.withLock({ $0.count }) == 3 {
                throw CancellationError()
            }
        }
        await feature.refresh(store: nil, network: true)
        XCTAssertEqual(transport.requests.count, 3)
        XCTAssertEqual(waits.withLock { $0 }, MathFeature.retryMs)
    }

    func testCurrencyQuerySpeed() async throws {
        let rates = try MathRates.parse(try fixture(), fetchedAt: midMonthMs(1))
        let store = try Store.openInMemory()
        store.ratesUpsert(rows(rates))
        store.flush()
        let feature = MathFeature(transport: nil, clock: PinnedUnixClock(ms: midMonthMs(1)))
        await feature.refresh(store: store, network: false)
        let inputs = ["100 usd in inr", "$20 in inr", "5 km to miles", "250 eur to gbp"].map(commandInput)
        var times: [Double] = []
        for round in 0..<1000 {
            times.append(milliseconds { _ = feature.query(inputs[round % inputs.count]) })
        }
        let debug = _isDebugAssertConfiguration()
        let budget = debug ? 10.0 : 0.5
        let p95 = percentile95(times)
        print("bench: currency query() p95 \(p95) ms (budget \(budget) ms, \(debug ? "debug" : "release"))")
        XCTAssertLessThan(p95, budget)
    }
}
