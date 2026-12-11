import Foundation

/// One row of a developer utility: what the list shows and what Copy copies.
struct DevRow: Equatable {
    var title: String
    var subtitle: String
    var value: String
}

/// After `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON
/// (`crates/features/src/devutils/mod.rs`). Rows carry `payload.value`; `copyResult` answers `.copied`.
public final class DevUtilsFeature: Feature, @unchecked Sendable {
    private let clock: UnixClock
    private let zone: TimeZone

    /// The feature reading time from `clock` and showing local times in `zone`.
    public init(clock: UnixClock = SystemUnixClock(), zone: TimeZone = .current) {
        self.clock = clock
        self.zone = zone
    }

    /// `devutils`.
    public let id = "devutils"
    /// Name on the Features page.
    public let title = "Developer utilities"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "After `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON."
    /// On by default.
    public let defaultEnabled = true
    /// Calc only.
    public let modes: [SearchMode] = [.calc]
    /// No options.
    public let settingsSchema = SettingsSchema(fields: [])

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    private static func row(_ value: String, _ subtitle: String) -> DevRow {
        DevRow(title: value, subtitle: subtitle, value: value)
    }

    private static func failure(_ what: String, _ error: DevError) -> [DevRow] {
        [DevRow(title: error.description, subtitle: what, value: error.description)]
    }

    /// Whitespace collapsed, cut to `max` Unicode scalars (Rust `char`s) with "...".
    static func preview(_ text: String, _ max: Int) -> String {
        let one = text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
        guard one.unicodeScalars.count > max else { return one }
        return String(String.UnicodeScalarView(one.unicodeScalars.prefix(max))) + "..."
    }

    func timestampRows(_ argument: String?, nowMs: Int64) -> [DevRow] {
        guard let argument else {
            let seconds = nowMs >= 0 ? nowMs / 1000 : -((-(nowMs + 1)) / 1000) - 1
            let iso = DevTime.civil(seconds, separator: "T").map { $0 + "Z" } ?? ""
            return [
                DevRow(title: "\(seconds)", subtitle: "Unix seconds, now", value: "\(seconds)"),
                DevRow(title: "\(nowMs)", subtitle: "Unix milliseconds, now", value: "\(nowMs)"),
                DevRow(title: iso, subtitle: "ISO 8601, UTC, now", value: iso),
            ]
        }
        if let number = Int64(argument) {
            guard let utc = try? DevTime.utc(number), let local = try? DevTime.local(number, zone: zone) else {
                return []
            }
            return [DevUtilsFeature.row(utc, "UTC"), DevUtilsFeature.row(local, "Local time")]
        }
        guard let seconds = try? DevTime.unix(argument) else { return [] }
        return [
            DevUtilsFeature.row("\(seconds)", "Unix seconds, read as UTC"),
            DevUtilsFeature.row("\(seconds * 1000)", "Unix milliseconds, read as UTC"),
        ]
    }

    func rows(_ command: DevCommand, nowMs: Int64) -> [DevRow] {
        let ms = UInt64(max(nowMs, 0))
        switch command {
        case .uuidV4: return [DevUtilsFeature.row(DevIds.uuidV4(DevIds.randomBytes(16)), "UUID v4")]
        case .uuidV7: return [DevUtilsFeature.row(DevIds.uuidV7(nowMs: ms, DevIds.randomBytes(16)), "UUID v7")]
        case .ulid: return [DevUtilsFeature.row(DevIds.ulid(nowMs: ms, DevIds.randomBytes(10)), "ULID")]
        case .password(let length):
            let password = DevPassword.make(length, below: DevPassword.randomBelow)
            return [DevUtilsFeature.row(password, "Password, \(password.count) characters")]
        case .base64Encode(let text): return [DevUtilsFeature.row(DevEncode.base64Encode(text), "Base64")]
        case .base64Decode(let text):
            do {
                return [DevUtilsFeature.row(try DevEncode.base64Decode(text), "Base64 decoded")]
            } catch let error as DevError {
                return DevUtilsFeature.failure("Base64 decode failed", error)
            } catch {
                return []
            }
        case .urlEncode(let text): return [DevUtilsFeature.row(DevEncode.urlEncode(text), "URL encoded")]
        case .urlDecode(let text):
            do {
                return [DevUtilsFeature.row(try DevEncode.urlDecode(text), "URL decoded")]
            } catch let error as DevError {
                return DevUtilsFeature.failure("URL decode failed", error)
            } catch {
                return []
            }
        case .sha256(let text): return [DevUtilsFeature.row(DevEncode.sha256(text), "SHA-256")]
        case .sha512(let text): return [DevUtilsFeature.row(DevEncode.sha512(text), "SHA-512")]
        case .timestamp(let argument): return timestampRows(argument, nowMs: nowMs)
        case .json(let text):
            do {
                let pretty = try DevJson.format(text)
                return [DevRow(title: "Formatted JSON", subtitle: DevUtilsFeature.preview(pretty, 80), value: pretty)]
            } catch let error as DevError {
                return DevUtilsFeature.failure("Invalid JSON", error)
            } catch {
                return []
            }
        }
    }

    public func query(_ input: Input) -> [Item] {
        guard let command = DevCommand.parse(input.text) else { return [] }
        return rows(command, nowMs: clock.unixMs()).enumerated().map { index, row in
            Item(
                id: "devutils:\(index)", kind: .result, title: row.title, subtitle: row.subtitle,
                score: 1000 - Float(index), source: "devutils", actions: [.copyResult],
                payload: .object(["value": .string(row.value)]))
        }
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .copyResult else { throw FeatureError.other("unsupported action") }
        return .copied
    }
}
