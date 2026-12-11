import Foundation

/// One dispatched server-sent event.
public struct SseEvent: Equatable, Sendable {
    /// The `event:` field, if any.
    public let event: String?
    /// The `data:` lines joined with a newline.
    public let data: String
}

/// Incremental server-sent events parser, a port of `crates/providers/src/sse.rs` pinned by `vectors/sse.txt`: bytes
/// arrive in any split; CR, LF and CRLF end a line; a leading BOM is dropped; comments and unknown fields are
/// ignored; a blank line dispatches the event when it has data. A line or event over 1 MiB is a decode error, and the
/// parser must not be reused after one.
public final class SseParser {
    /// Longest accepted line, in bytes.
    public static let maxLineBytes = 1 << 20
    /// Largest accepted event data, in bytes of UTF-8.
    public static let maxEventBytes = 1 << 20

    private static let bom: [UInt8] = [0xEF, 0xBB, 0xBF]

    private var line: [UInt8] = []
    private var skipLf = false
    private var started = false
    private var eventName: String?
    private var data: String?
    private var dataBytes = 0

    /// A parser at the start of a stream.
    public init() {}

    /// Feeds `chunk` and returns the events it completed.
    public func push<Bytes: Sequence>(_ chunk: Bytes) throws -> [SseEvent] where Bytes.Element == UInt8 {
        var output: [SseEvent] = []
        for byte in chunk {
            let skip = skipLf
            skipLf = false
            if skip && byte == 0x0A {
                continue
            }
            if byte == 0x0D || byte == 0x0A {
                skipLf = byte == 0x0D
                let raw = line
                line.removeAll(keepingCapacity: true)
                try endLine(raw, &output)
            } else {
                guard line.count < SseParser.maxLineBytes else { throw ProviderError.decode("sse line too long") }
                line.append(byte)
            }
        }
        return output
    }

    private func endLine(_ bytes: [UInt8], _ output: inout [SseEvent]) throws {
        var raw = bytes[...]
        if !started {
            started = true
            if raw.starts(with: SseParser.bom) {
                raw = raw.dropFirst(SseParser.bom.count)
            }
        }
        guard let first = raw.first else {
            if let data {
                output.append(SseEvent(event: eventName, data: data))
            }
            data = nil
            dataBytes = 0
            eventName = nil
            return
        }
        if first == UInt8(ascii: ":") {
            return
        }
        let text = String(decoding: raw, as: UTF8.self)
        let field: Substring
        var value: Substring
        if let colon = text.firstIndex(of: ":") {
            field = text[..<colon]
            value = text[text.index(after: colon)...]
        } else {
            field = text[...]
            value = ""
        }
        if value.first == " " {
            value = value.dropFirst()
        }
        switch field {
        case "event":
            eventName = String(value)
        case "data":
            let size = value.utf8.count
            if let current = data {
                guard dataBytes + 1 + size <= SseParser.maxEventBytes else {
                    throw ProviderError.decode("sse event too large")
                }
                data = current + "\n" + String(value)
                dataBytes += 1 + size
            } else {
                data = String(value)
                dataBytes = size
            }
        default:
            break
        }
    }
}
