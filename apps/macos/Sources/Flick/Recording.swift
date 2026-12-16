import AppKit
import FlickCore

/// Adapts `ScreenRecorder` to `RecordingController`'s `ActiveRecording` seam.
private final class RunningRecorder: ActiveRecording, @unchecked Sendable {
    private let recorder: ScreenRecorder
    let url: URL

    init(recorder: ScreenRecorder, url: URL) {
        self.recorder = recorder
        self.url = url
    }

    var isRunning: Bool { recorder.isRunning }

    func takeError() -> RecordError? {
        recorder.takeError()
    }

    func stop() async -> Result<SavedRecording, RecordError> {
        await recorder.stop()
    }
}

/// Owns the temporary Esc Carbon hotkey on the main thread while a recording runs.
private final class EscapeSlot: @unchecked Sendable {
    private var hotkey: CarbonHotkey?

    func install(_ onEsc: @escaping @Sendable () -> Void) -> Bool {
        if Thread.isMainThread {
            hotkey = CarbonHotkey.escape(action: onEsc)
            return hotkey != nil
        }
        return DispatchQueue.main.sync {
            hotkey = CarbonHotkey.escape(action: onEsc)
            return hotkey != nil
        }
    }

    func release() {
        if Thread.isMainThread {
            hotkey = nil
        } else {
            DispatchQueue.main.async { self.hotkey = nil }
        }
    }
}

/// Manages the single screen recording in the shell: reserves `rec-YYYYMMDD-HHMMSS[-N].mp4` in the capture folder,
/// starts `ScreenRecorder`, holds Esc as a Carbon hotkey only while recording, updates the status item tooltip and
/// menu, stops and finalizes on user stop, Snip off, quit or error, shows a toast and emits an internal `recorded`
/// event for Recording to AI (MA24).
@MainActor
final class Recording {
    /// How often a running recording is checked for an early end (error, closed window).
    private static let watchIntervalNs: UInt64 = 500_000_000

    private let config: ConfigBox
    private let toast: Toast
    private let setTray: (String?) -> Void
    private lazy var controller = RecordingController(
        holdEsc: { onEsc in Recording.holdEsc(onEsc) },
        setTray: { [weak self] tip in Task { @MainActor in self?.setTray(tip) } },
        notify: { [weak self] message, isError in Task { @MainActor in self?.showToast(message, error: isError) } },
        onRecorded: { [weak self] file, upload in Task { @MainActor in self?.onRecorded?(file, upload) } })
    private var watching: Task<Void, Never>?
    private var screen: NSScreen?

    /// Internal event emitted after a recording saves: `(file, shouldUpload)`.
    /// `shouldUpload` is true only when `RecordingState.uploads(effectiveCause, ai:)` allows it (MA24).
    var onRecorded: ((RecordedFile, Bool) -> Void)?

    /// True while a recording is running.
    var isRecording: Bool { controller.isRecording }

    /// True while a recording is being prepared before capture begins.
    var isStarting: Bool { controller.isStarting }

    /// The display where the current or most recent recording ran.
    var recordedScreen: NSScreen? { screen }

    /// Creates the shell recording coordinator.
    init(config: ConfigBox, palette: Palette, setTray: @escaping (String?) -> Void) {
        self.config = config
        toast = Toast(palette: palette)
        self.setTray = setTray
    }

    /// Repaints the stop toast in `palette`.
    func apply(_ palette: Palette) {
        toast.apply(palette)
    }

    /// What a Record press should do right now, given whether the overlay is choosing a record area.
    func press(choosing: Bool) -> RecordPress {
        controller.press(choosing: choosing)
    }

    /// Starts recording `area` on `display` (shown on `screen`). Returns `nil` when started, or the `SnipError`
    /// describing why it refused to start. Removes the reserved empty file if starting fails before anything writes.
    func start(display: CGDirectDisplayID, screen: NSScreen, area: RecordArea, ai: Bool = false) async -> SnipError? {
        guard controller.beginStart() else {
            return RecordingState.alreadyRunning
        }
        guard ScreenCapture.allowed else {
            controller.abortStart()
            ScreenCapture.requestAccess()
            return .permission
        }
        let current = config.current
        let options = SnipOptions(current)
        let format = RecordingState.format(options, ai: ai)
        if format == .mp4Hevc && !WriterSink.supportsHevc() {
            controller.abortStart()
            return SnipError(
                code: "hevc",
                message: "This Mac has no HEVC encoder. Choose mp4 in Settings > Snip > Record.")
        }
        let dir = CaptureFolder.current(current)
        let url: URL
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            url = try SnipFiles.write(
                Data(), in: dir, stem: RecordingState.stem(Date()), ext: format.ext, failure: SnipError.saveRecording)
        } catch let error as SnipError {
            controller.abortStart()
            return error
        } catch {
            controller.abortStart()
            return .saveRecording(error.localizedDescription)
        }
        let recordConfig = RecordConfig(
            displayID: display, area: area, sound: options.recordSound, format: format, url: url)
        let recorder: ScreenRecorder
        do {
            recorder = try await ScreenRecorder.start(recordConfig)
        } catch {
            controller.abortStart()
            Self.removeIfEmpty(url)
            let mapped = error as? RecordError ?? .encoder(error.localizedDescription)
            return RecordingState.snipError(mapped)
        }
        let hotkey = HotkeyRules.display(ai ? options.aiVideoHotkey : options.recordHotkey)
        let running = RunningRecorder(recorder: recorder, url: url)
        guard let token = controller.attach(running, ai: ai, hotkey: hotkey) else {
            _ = await recorder.stop()
            return RecordingState.alreadyRunning
        }
        self.screen = screen
        watching?.cancel()
        watching = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(nanoseconds: Self.watchIntervalNs)
                guard !Task.isCancelled, let self else { return }
                if await self.controller.stopIfEnded(token: token) != nil {
                    return
                }
            }
        }
        return nil
    }

    /// Stops and finalizes the active recording, if any, with `cause`.
    func stop(_ cause: StopCause) async {
        watching?.cancel()
        watching = nil
        await controller.stop(cause)
    }

    /// Stops and finalizes a running recording when Snip or its function is switched off.
    func syncConfig(_ config: Config) {
        let snipOn = config.features["snip"]?["enabled"]?.bool ?? true
        let options = SnipOptions(config)
        let fnOn = controller.isAi ? options.aiVideoEnabled : options.recordEnabled
        if isRecording && (!snipOn || !fnOn) {
            Task { await stop(.off) }
        }
    }

    /// Stops and finalizes a running recording from the status menu, hotkey or Esc.
    func stopFromUser() {
        Task { await stop(.user) }
    }

    private func showToast(_ message: String, error: Bool) {
        guard let target = screen ?? ScreenCapture.screenUnderPointer() else { return }
        toast.show(message, on: target, error: error)
    }

    /// Registers Esc globally while recording. Returns `nil` when macOS refuses it; the hotkey and menu still stop.
    nonisolated private static func holdEsc(_ onEsc: @escaping @Sendable () -> Void) -> (@Sendable () -> Void)? {
        let slot = EscapeSlot()
        guard slot.install(onEsc) else {
            Log.error("record: could not register Esc; the Record hotkey and status menu still stop")
            return nil
        }
        return { slot.release() }
    }

    private static func removeIfEmpty(_ url: URL) {
        let size = (try? FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.int64Value ?? 0
        if size == 0 {
            try? FileManager.default.removeItem(at: url)
        }
    }
}
