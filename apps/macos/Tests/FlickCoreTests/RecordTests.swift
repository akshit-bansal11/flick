import XCTest

@testable import FlickCore

/// `vectors/record.txt` and the unit tests of `crates/snip/src/record/{types,mixer,mp4}.rs`, ported.
final class RecordTests: XCTestCase {
    func testSoundParsesAndSplits() {
        XCTAssertEqual(RecordSound.parse("both"), .both)
        XCTAssertNil(RecordSound.parse("loud"))
        XCTAssertTrue(RecordSound.both.mic && RecordSound.both.system)
        XCTAssertFalse(RecordSound.none.mic || RecordSound.none.system)
        XCTAssertTrue(RecordSound.mic.mic && !RecordSound.mic.system)
    }

    func testFormatParsesWithoutWmv() {
        XCTAssertEqual(RecordFormat.parse("mp4-hevc"), .mp4Hevc)
        XCTAssertEqual(RecordFormat.parse("mp4"), .mp4)
        XCTAssertNil(RecordFormat.parse("wmv"))
        XCTAssertNil(RecordFormat.parse("webm"))
        XCTAssertEqual(RecordFormat.mp4Hevc.ext, "mp4")
    }

    func testSidesRoundDownToEven() {
        XCTAssertEqual(RecordConfig.even(101), 100)
        XCTAssertEqual(RecordConfig.even(100), 100)
        XCTAssertEqual(RecordConfig.even(1), 2)
    }

    func testNoMicrophoneUsesPlainWords() {
        XCTAssertEqual(
            RecordError.noAudioDevice("microphone").message,
            "No microphone found. Connect one or choose another sound option.")
    }

    func testNotStartedAndMediaRefusalReadAsPlainWords() {
        XCTAssertEqual(
            RecordError.notStarted("that window is gone. Pick it again.").message,
            "Could not start recording: that window is gone. Pick it again.")
        let refusal = ProviderError.mediaUnsupported(media: "video", provider: "a")
        XCTAssertTrue(refusal.isFallbackWorthy)
        XCTAssertEqual(refusal.description, "a cannot take video. Remove it or pick another provider.")
    }

    /// `T` rows: each push gets chunk frames holding 1, 2, 3 ... on both channels.
    func testTimelineVectors() throws {
        let rows = try Vectors.rows("record.txt").filter { $0[0] == "T" }
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            var timeline = AudioTimeline()
            var results: [String] = []
            for push in row[1].components(separatedBy: ";") {
                let parts = push.components(separatedBy: ":")
                let ts = try XCTUnwrap(Int64(parts[0]), row[1])
                let frames = try XCTUnwrap(Int(parts[1]), row[1])
                let samples = (0..<frames).flatMap { [Float($0 + 1), Float($0 + 1)] }
                let out = timeline.push(tsHns: ts, samples: samples)
                let silence = (out.firstIndex { $0 != 0 } ?? out.count) / AudioTimeline.channels
                let kept = out.count / AudioTimeline.channels - silence
                results.append(kept > 0 ? "\(silence)+\(kept)@\(Int(out[silence * 2]))" : "\(silence)+0")
            }
            XCTAssertEqual(results.joined(separator: ";"), row[2], row[1])
            XCTAssertEqual(timeline.positionHns, Int64(row[3]), row[1])
        }
    }

    /// `X` rows: mix within 1e-6.
    func testMixVectors() throws {
        let rows = try Vectors.rows("record.txt").filter { $0[0] == "X" }
        XCTAssertFalse(rows.isEmpty)
        func floats(_ field: String) -> [Float] {
            field == "-" ? [] : field.components(separatedBy: ";").compactMap(Float.init)
        }
        for row in rows {
            let mixed = Mixer.mix(floats(row[1]), floats(row[2]))
            let expected = floats(row[3])
            XCTAssertEqual(mixed.count, expected.count, row.joined(separator: "|"))
            for (got, want) in zip(mixed, expected) {
                XCTAssertEqual(got, want, accuracy: 1e-6, row.joined(separator: "|"))
            }
        }
    }

    /// `B` rows: boxes and whether the buffer is fragmented.
    func testBoxVectors() throws {
        let rows = try Vectors.rows("record.txt").filter { $0[0] == "B" }
        XCTAssertFalse(rows.isEmpty)
        for row in rows {
            let bytes = try XCTUnwrap(Self.hex(row[1]), row[1])
            let boxes = Mp4Boxes.scan(bytes).map { "\($0.type):\($0.size)" }
            XCTAssertEqual(boxes.isEmpty ? "-" : boxes.joined(separator: ";"), row[2], row[1])
            XCTAssertEqual(Mp4Boxes.isFragmented(bytes), row[3] == "true", row[1])
        }
    }

    func testMixdownMixesAndPadsASilentSource() throws {
        let ms: Int64 = 10_000
        var mixdown = Mixdown(sources: 2)
        mixdown.push(source: 0, tsHns: 0, samples: [Float](repeating: 0.25, count: 960))
        XCTAssertNil(mixdown.take(), "waits for the second source")
        mixdown.push(source: 1, tsHns: 0, samples: [Float](repeating: 0.5, count: 960))
        let first = try XCTUnwrap(mixdown.take())
        XCTAssertEqual(first.tsHns, 0)
        XCTAssertEqual(first.samples, [Float](repeating: 0.75, count: 960))
        // Source 1 goes silent; the video clock pads it.
        mixdown.push(source: 0, tsHns: 10 * ms, samples: [Float](repeating: 0.25, count: 960))
        mixdown.advance(tsHns: 30 * ms)
        let second = try XCTUnwrap(mixdown.take())
        XCTAssertEqual(second.tsHns, 10 * ms)
        XCTAssertTrue(second.samples.allSatisfy { $0 == 0.25 })
    }

    /// `-` is no bytes; otherwise pairs of hex digits.
    static func hex(_ text: String) -> [UInt8]? {
        guard text != "-" else { return [] }
        let digits = Array(text)
        guard digits.count % 2 == 0 else { return nil }
        var out: [UInt8] = []
        for at in stride(from: 0, to: digits.count, by: 2) {
            guard let byte = UInt8(String(digits[at..<at + 2]), radix: 16) else { return nil }
            out.append(byte)
        }
        return out
    }
}
