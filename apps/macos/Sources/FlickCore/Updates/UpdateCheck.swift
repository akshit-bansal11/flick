import Foundation

/// A newer release: its version and its page on GitHub.
public struct UpdateFound: Equatable, Sendable {
    /// `MAJOR.MINOR.PATCH`, without the `v`.
    public let version: String
    /// The release page, always on this repository's releases.
    public let url: String
}

/// How one check ended.
public enum UpdateCheckResult: Equatable, Sendable {
    /// Nothing was sent: checking is off, a check ran within the day, or one is running.
    case skipped
    /// GitHub has nothing newer.
    case upToDate
    /// A newer release exists.
    case found(UpdateFound)
    /// GitHub could not be asked or gave no usable answer.
    case failed
}

/// The release comparisons of `apps/desktop/src-tauri/src/update.rs`, pure for tests.
public enum ReleaseVersion {
    /// `MAJOR.MINOR.PATCH` of a plain release tag (`v` prefix and `+build` allowed); `nil` for garbage or a
    /// pre-release.
    public static func parse(_ tag: String) -> [UInt64]? {
        var text = Substring(tag.trimmingCharacters(in: .whitespaces))
        while text.first == "v" {
            text = text.dropFirst()
        }
        guard !text.contains("-") else { return nil }
        let core = text.split(separator: "+", omittingEmptySubsequences: false).first ?? ""
        let parts = core.split(separator: ".", omittingEmptySubsequences: false)
        let numbers = parts.compactMap { part in part.allSatisfy(\.isASCII) ? UInt64(part) : nil }
        guard parts.count == 3, numbers.count == 3 else { return nil }
        return numbers
    }

    /// Whether `tag` is a later release than `current`. A version either side cannot read is never newer.
    public static func isNewer(_ tag: String, than current: String) -> Bool {
        guard let offered = parse(tag), let running = parse(current) else { return false }
        return running.lexicographicallyPrecedes(offered)
    }

    /// The releases folder of this repository.
    public static var releasesPrefix: String { "https://github.com/\(Brand.repo)/releases/" }

    /// `htmlUrl` when it is a page of this repository's releases, else the latest-release page.
    public static func safeUrl(_ htmlUrl: String) -> String {
        htmlUrl.hasPrefix(releasesPrefix) ? htmlUrl : releasesPrefix + "latest"
    }
}

/// What Settings > General shows about updates.
public enum UpdatePageState: Equatable, Sendable {
    case neverChecked
    case checking
    /// Up to date as of this Unix second.
    case upToDate(Int64)
    case available(UpdateFound)
    case failed

    /// The status line; `now` and `calendar` decide between "today" and a date.
    public func text(now: Date = Date(), calendar: Calendar = .current) -> String {
        switch self {
        case .neverChecked: return "Not checked yet"
        case .checking: return "Checking\u{2026}"
        case .upToDate(let at):
            let date = Date(timeIntervalSince1970: TimeInterval(at))
            let format = DateFormatter()
            format.locale = Locale(identifier: "en_GB")
            format.calendar = calendar
            format.timeZone = calendar.timeZone
            format.dateFormat = "HH:mm"
            let time = format.string(from: date)
            format.dateFormat = "d MMM"
            let day = calendar.isDate(date, inSameDayAs: now) ? "today" : format.string(from: date)
            return "Up to date. Last checked \(day), \(time)"
        case .available(let found): return "\(Brand.displayName) \(found.version) is available"
        case .failed: return "Could not check for updates. Check your connection and try again."
        }
    }

    /// The button beside the status; `checking` shows it disabled.
    public var buttonTitle: String {
        switch self {
        case .available: return "Open release page"
        case .failed: return "Try again"
        case .neverChecked, .checking, .upToDate: return "Check now"
        }
    }
}

private struct UpdateRelease: Decodable {
    enum CodingKeys: String, CodingKey {
        case tagName = "tag_name"
        case htmlUrl = "html_url"
    }

    let tagName: String
    let htmlUrl: String
}

private struct UpdateStamp: Codable {
    enum CodingKeys: String, CodingKey {
        case lastCheckUnix = "last_check_unix"
        case lastSuccessUnix = "last_success_unix"
        case foundVersion = "found_version"
        case foundUrl = "found_url"
    }

    var lastCheckUnix: Int64 = 0
    var lastSuccessUnix: Int64?
    var foundVersion: String?
    var foundUrl: String?
}

/// The update-available notice (`update.rs`): one GitHub release lookup at most once a day, notify only, no
/// self-install. With `general.check_updates` off nothing is sent unless the user asks from the tray menu. The last
/// check time is kept in `file` (`update.json` beside the config).
public final class UpdateChecker: @unchecked Sendable {
    /// A check older than this is stale.
    public static let staleSeconds: Int64 = 24 * 60 * 60
    /// The GitHub API answer for the newest release (no redirect, so the no-redirect transport can read it).
    static let latestApi = "https://api.github.com/repos/\(Brand.repo)/releases/latest"

    private let transport: CaptureTransport
    private let config: ConfigBox
    private let running: String
    private let file: URL?
    private let clock: UnixClock
    private let stamp: Locked<UpdateStamp>
    private let busy = Locked(false)
    private let known = Locked<UpdateFound?>(nil)
    private let manualFailed = Locked(false)

    /// A checker asking through `transport` for a version newer than `running`, reading the switch from `config`
    /// and keeping the last check in `file` (`nil`: memory only).
    public init(
        transport: CaptureTransport, config: ConfigBox, running: String, file: URL?,
        clock: UnixClock = SystemUnixClock()
    ) {
        self.transport = transport
        self.config = config
        self.running = running
        self.file = file
        self.clock = clock
        let data = file.flatMap { try? Data(contentsOf: $0) }
        let saved = data.flatMap { try? JSONDecoder().decode(UpdateStamp.self, from: $0) }
        stamp = Locked(saved ?? UpdateStamp())
        if let version = saved?.foundVersion, ReleaseVersion.isNewer(version, than: running) {
            let url = ReleaseVersion.safeUrl(saved?.foundUrl ?? "")
            known.withLock { $0 = UpdateFound(version: version, url: url) }
        }
    }

    /// The update found so far, for the tray menu and About.
    public var available: UpdateFound? { known.withLock { $0 } }

    /// Where the checker stands, for Settings.
    public var pageState: UpdatePageState {
        if busy.withLock({ $0 }) { return .checking }
        if let found = available { return .available(found) }
        if manualFailed.withLock({ $0 }) { return .failed }
        if let at = stamp.withLock({ $0.lastSuccessUnix }) { return .upToDate(at) }
        return .neverChecked
    }

    /// True when the last check is a day old or more (or the clock went backwards).
    static func isStale(now: Int64, last: Int64) -> Bool {
        last > now || now - last >= staleSeconds
    }

    /// One check. `manual` (the tray menu) ignores the switch and the daily gate. The only request is the GitHub
    /// release lookup; the stamp file is a few bytes.
    public func check(manual: Bool) async -> UpdateCheckResult {
        guard manual || config.current.general.checkUpdates else { return .skipped }
        let started = busy.withLock { flag -> Bool in
            defer { flag = true }
            return !flag
        }
        guard started else { return .skipped }
        defer { busy.withLock { $0 = false } }
        let now = clock.unixMs() / 1000
        guard manual || UpdateChecker.isStale(now: now, last: stamp.withLock { $0.lastCheckUnix }) else {
            return .skipped
        }
        let result = await fetch()
        switch result {
        case .found(let found): known.withLock { $0 = found }
        case .upToDate: known.withLock { $0 = nil }
        case .failed, .skipped: break
        }
        // A failed check never drops a found update; only one the user asked for is shown as failed.
        let found = available
        manualFailed.withLock { $0 = result == .failed && (manual || $0) }
        let saved = stamp.withLock { current -> UpdateStamp in
            current.lastCheckUnix = now
            if result != .failed {
                current.lastSuccessUnix = now
                current.foundVersion = found?.version
                current.foundUrl = found?.url
            }
            return current
        }
        if let file, let data = try? JSONEncoder().encode(saved) {
            try? data.write(to: file, options: .atomic)
        }
        return result
    }

    private func fetch() async -> UpdateCheckResult {
        guard let url = URL(string: UpdateChecker.latestApi) else { return .failed }
        let headers = ["Accept": "application/vnd.github+json", "User-Agent": "\(Brand.appName)/\(running)"]
        guard let reply = try? await transport.send(CaptureRequest(method: "GET", url: url, headers: headers)) else {
            return .failed
        }
        if reply.status == 404 {
            return .upToDate
        }
        guard (200..<300).contains(reply.status),
            let release = try? JSONDecoder().decode(UpdateRelease.self, from: reply.body)
        else { return .failed }
        guard ReleaseVersion.isNewer(release.tagName, than: running) else { return .upToDate }
        let version = release.tagName.trimmingCharacters(in: .whitespaces).drop(while: { $0 == "v" })
        return .found(UpdateFound(version: String(version), url: ReleaseVersion.safeUrl(release.htmlUrl)))
    }
}
