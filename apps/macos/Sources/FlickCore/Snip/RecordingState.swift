import Foundation

/// Why a recording stopped (`Stop` of `apps/desktop/src-tauri/src/recording.rs`).
public enum StopCause: Equatable, Sendable {
    /// The user stopped it: the hotkey, Esc or the status menu's Stop recording item.
    case user
    /// Snip or Record was switched off, or the app is quitting.
    case off
    /// It ended by itself: a write error, a closed window or a lost screen share.
    case ended
}

/// What pressing the Record hotkey (or menu row) asks the shell to do (`Press` of recording.rs).
public enum RecordPress: Equatable, Sendable {
    /// Open the overlay to choose the area (or start the screen area at once).
    case choose
    /// Stop the running recording.
    case stop
    /// Do nothing: the overlay is already choosing an area to record.
    case ignore
}

/// Where the shell's recording flow is: one recording at a time.
public enum RecordPhase: Equatable, Sendable {
    /// No recording and no recording overlay.
    case idle
    /// The overlay is open to pick an area to record.
    case choosing
    /// A recording is writing to disk.
    case recording
}

/// A finished recording, carried by the internal recorded event for Recording to AI (MA24).
public struct RecordedFile: Equatable, Sendable {
    /// Full path of the saved file.
    public let path: String
    /// Length in milliseconds.
    public let durationMs: Int64
    /// File size in bytes.
    public let bytes: Int64

    /// File name without its directory.
    public var name: String { URL(fileURLWithPath: path).lastPathComponent }

    /// A finished recording with these values.
    public init(path: String, durationMs: Int64, bytes: Int64) {
        self.path = path
        self.durationMs = durationMs
        self.bytes = bytes
    }
}

/// Pure rules and state machine for recording in the shell (`recording.rs`): `idle -> choosing -> recording -> idle`.
/// A press while recording stops it; a press while choosing does nothing; double stop is a no-op. Only a Recording
/// to AI that the user stopped may later be sent to a model.
public struct RecordingState: Equatable, Sendable {
    /// Current phase.
    public private(set) var phase: RecordPhase
    /// Whether the active or choosing recording is for Recording to AI.
    public private(set) var ai: Bool

    /// Creates a recording state, idle by default.
    public init(phase: RecordPhase = .idle, ai: Bool = false) {
        self.phase = phase
        self.ai = ai
    }

    /// True while a recording is running.
    public var isRecording: Bool { phase == .recording }

    /// What a Record press does in this state (`press` of recording.rs).
    public func press() -> RecordPress {
        RecordingState.press(recording: phase == .recording, choosing: phase == .choosing)
    }

    /// Handles a Record press and returns the action to take: idle enters choosing, choosing is ignored, and
    /// recording stops and returns to idle.
    public mutating func handlePress(ai: Bool = false) -> RecordPress {
        let action = press()
        switch action {
        case .choose:
            phase = .choosing
            self.ai = ai
        case .stop:
            phase = .idle
            self.ai = false
        case .ignore:
            break
        }
        return action
    }

    /// Moves from idle or choosing to recording; returns `false` when already recording.
    @discardableResult
    public mutating func begin(ai: Bool = false) -> Bool {
        guard phase != .recording else { return false }
        phase = .recording
        self.ai = ai
        return true
    }

    /// Cancels area selection (`choosing -> idle`); ignored in other phases.
    public mutating func cancelChoosing() {
        guard phase == .choosing else { return }
        phase = .idle
        ai = false
    }

    /// Stops a running recording (`recording -> idle`). Calling it again returns `nil`.
    public mutating func stop(_ cause: StopCause) -> StopCause? {
        guard phase == .recording else { return nil }
        phase = .idle
        ai = false
        return cause
    }

    /// What a Record press does while `recording`, or while the overlay is `choosing` an area to record.
    public static func press(recording: Bool, choosing: Bool) -> RecordPress {
        if recording {
            return .stop
        }
        return choosing ? .ignore : .choose
    }

    /// Effective stop cause: a recorder error means the recording ended by itself, whatever asked it to stop.
    public static func effectiveStop(_ cause: StopCause, hasError: Bool) -> StopCause {
        hasError ? .ended : cause
    }

    /// Whether a stopped recording may later be sent to AI: only a Recording to AI (`ai`) that the user stopped
    /// (hotkey, Esc or status-menu Stop). Off, quit or recorder error stops save the file and never send it.
    public static func uploads(_ cause: StopCause, ai: Bool) -> Bool {
        ai && cause == .user
    }

    /// Output format: the Record setting (`.mp4` when unsupported), always `.mp4` for Recording to AI.
    public static func format(_ options: SnipOptions, ai: Bool) -> RecordFormat {
        ai ? .mp4 : RecordFormat.parse(options.recordFormat) ?? .mp4
    }

    /// Status item tooltip while recording: names the hotkey (when bound), Esc (when held) and the menu item.
    public static func tip(hotkey: String, esc: Bool) -> String {
        var keys: [String] = []
        let trimmed = hotkey.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty {
            keys.append(trimmed)
        }
        if esc {
            keys.append("Esc")
        }
        let prefix = keys.isEmpty ? "" : keys.joined(separator: ", ") + " or "
        return "Recording. \(prefix)Stop recording in this menu stops it."
    }

    /// Toast message for a saved recording; `cause` prefixes why it ended early, if it did.
    public static func saved(name: String, cause: String? = nil) -> String {
        if let cause, !cause.isEmpty {
            return "\(cause) Saved \(name)"
        }
        return "Saved \(name)"
    }

    /// `rec-YYYYMMDD-HHMMSS` for `date` in the local time zone.
    public static func stem(_ date: Date, calendar: Calendar = .current) -> String {
        "rec-" + SnipFiles.stamp(date, calendar: calendar)
    }

    /// Maps a `RecordError` to the `SnipError` code and plain message shown on the overlay card.
    public static func snipError(_ error: RecordError) -> SnipError {
        let code: String
        switch error {
        case .noAudioDevice: code = "no_audio_device"
        case .unsupported, .noCaptureSupport: code = "unsupported"
        case .io, .diskFull: code = "save"
        case .encoder, .stopped, .notStarted: code = "record"
        }
        return SnipError(code: code, message: error.message)
    }

    /// The error shown when a second recording is requested while one is already running.
    public static let alreadyRunning = SnipError(code: "recording", message: "A recording is already running.")
}

/// A running recorder handle wrapped by `RecordingController`.
public protocol ActiveRecording: AnyObject, Sendable {
    /// Output file path.
    var url: URL { get }
    /// Whether frames are still being written.
    var isRunning: Bool { get }
    /// The error that ended the recording early, returned once.
    func takeError() -> RecordError?
    /// Stops capturing and finalizes the file. Idempotent.
    func stop() async -> Result<SavedRecording, RecordError>
}

/// Result of a finished recording reported by `RecordingController`.
public struct RecordingOutcome: Equatable, Sendable {
    /// The saved file metadata, if a file was saved.
    public let file: RecordedFile?
    /// The effective stop cause; a recorder error always forces `.ended`.
    public let cause: StopCause
    /// Whether the recording may later be sent to AI (`RecordingState.uploads`).
    public let upload: Bool
    /// The message to show the user.
    public let message: String
    /// True when the message describes an error.
    public let isError: Bool
}

/// Coordinates one active recording, holding Esc only while it runs, updating the status item tooltip/menu,
/// finalizing on user stop, off/quit or error, and enforcing the upload consent rule.
public final class RecordingController: @unchecked Sendable {
    private final class Active {
        let recording: ActiveRecording
        let ai: Bool
        let releaseEsc: (@Sendable () -> Void)?

        init(recording: ActiveRecording, ai: Bool, releaseEsc: (@Sendable () -> Void)?) {
            self.recording = recording
            self.ai = ai
            self.releaseEsc = releaseEsc
        }
    }

    private let lock = NSLock()
    private let holdEsc: @Sendable (@escaping @Sendable () -> Void) -> (@Sendable () -> Void)?
    private let setTray: @Sendable (String?) -> Void
    private let notify: @Sendable (String, Bool) -> Void
    private let onRecorded: @Sendable (RecordedFile, Bool) -> Void
    private var state = RecordingState()
    private var active: Active?
    private var starting = false
    private var token = 0

    /// Creates a controller with shell hooks for Esc registration, tray state, toast notices and the recorded event.
    public init(
        holdEsc: @escaping @Sendable (@escaping @Sendable () -> Void) -> (@Sendable () -> Void)?,
        setTray: @escaping @Sendable (String?) -> Void,
        notify: @escaping @Sendable (String, Bool) -> Void,
        onRecorded: @escaping @Sendable (RecordedFile, Bool) -> Void = { _, _ in }
    ) {
        self.holdEsc = holdEsc
        self.setTray = setTray
        self.notify = notify
        self.onRecorded = onRecorded
    }

    /// True while a recording is running.
    public var isRecording: Bool { lock.withLock { state.isRecording } }

    /// True while the active recording is for Recording to AI.
    public var isAi: Bool { lock.withLock { state.ai } }

    /// True while a recording is being started before it is attached.
    public var isStarting: Bool { lock.withLock { starting } }

    /// The current recording phase.
    public var phase: RecordPhase { lock.withLock { state.phase } }

    /// What a Record press asks for right now (`.choose`, `.stop` or `.ignore`).
    public func press(choosing: Bool = false) -> RecordPress {
        lock.withLock {
            RecordingState.press(
                recording: state.isRecording, choosing: choosing || starting || state.phase == .choosing)
        }
    }

    /// Claims the starting slot before awaiting recorder setup; returns `false` if already starting or recording.
    public func beginStart() -> Bool {
        lock.withLock {
            guard active == nil, !starting else { return false }
            starting = true
            return true
        }
    }

    /// Releases the starting slot after a failed start.
    public func abortStart() {
        lock.withLock { starting = false }
    }

    /// Attaches a started `recording`: holds Esc, sets the tray tooltip and returns a generation id for `stopIfEnded`.
    /// Returns `nil` if another recording is already active (stopping `recording` is the caller's responsibility).
    public func attach(_ recording: ActiveRecording, ai: Bool, hotkey: String) -> Int? {
        let canAttach = lock.withLock { () -> Bool in
            guard active == nil else {
                starting = false
                return false
            }
            return true
        }
        guard canAttach else { return nil }
        // Esc stops with `.user`; hop off the hotkey callback before releasing Esc.
        let esc = holdEsc { [weak self] in
            guard let self else { return }
            Task { _ = await self.stop(.user) }
        }
        let attached = lock.withLock { () -> Int? in
            starting = false
            guard active == nil else { return nil }
            token += 1
            active = Active(recording: recording, ai: ai, releaseEsc: esc)
            state.begin(ai: ai)
            return token
        }
        guard let attached else {
            esc?()
            return nil
        }
        setTray(RecordingState.tip(hotkey: hotkey, esc: esc != nil))
        return attached
    }

    /// Stops generation `only` (if it is still active) when its recorder stopped running on its own.
    @discardableResult
    public func stopIfEnded(token only: Int) async -> RecordingOutcome? {
        let ended = lock.withLock { () -> Bool in
            guard token == only, let current = active else { return false }
            return !current.recording.isRunning
        }
        guard ended else { return nil }
        return await stop(.ended, only: only)
    }

    /// Stops the active recording, if any, releases Esc, restores the tray and reports the outcome once.
    @discardableResult
    public func stop(_ cause: StopCause) async -> RecordingOutcome? {
        await stop(cause, only: nil)
    }

    private func stop(_ cause: StopCause, only: Int?) async -> RecordingOutcome? {
        let ending = lock.withLock { () -> Active? in
            guard let current = active, only == nil || token == only else { return nil }
            active = nil
            _ = state.stop(cause)
            return current
        }
        guard let ending else { return nil }
        ending.releaseEsc?()
        setTray(nil)
        let savedResult = await ending.recording.stop()
        let takenError = ending.recording.takeError()
        let hasError: Bool
        if case .failure = savedResult {
            hasError = true
        } else {
            hasError = takenError != nil
        }
        let effective = RecordingState.effectiveStop(cause, hasError: hasError)
        switch savedResult {
        case .success(let saved):
            let name = saved.url.lastPathComponent
            let durationMs = max(0, Int64((saved.duration * 1000).rounded()))
            let recorded = RecordedFile(path: saved.url.path, durationMs: durationMs, bytes: saved.bytes)
            let upload = RecordingState.uploads(effective, ai: ending.ai)
            let message = RecordingState.saved(name: name, cause: takenError?.message)
            notify(message, takenError != nil)
            onRecorded(recorded, upload)
            return RecordingOutcome(
                file: recorded, cause: effective, upload: upload, message: message, isError: takenError != nil)
        case .failure(let error):
            let message = takenError?.message ?? error.message
            notify(message, true)
            return RecordingOutcome(file: nil, cause: effective, upload: false, message: message, isError: true)
        }
    }
}
