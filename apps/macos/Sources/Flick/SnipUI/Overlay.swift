import AppKit
import FlickCore

/// Starts snips from the Commands rows, on the main actor.
struct SnipStart: SnipStarter {
    let run: @Sendable (SnipFn) async -> Void

    func start(_ fn: SnipFn) async {
        await run(fn)
    }
}

/// A borderless, transparent panel over one whole display, above the menu bar and every window, on every Space. It
/// takes keys without activating the app and receives clicks on its transparent parts too.
final class SnipPanel: NSPanel {
    /// Called for every key press while the panel is key.
    var keyHandler: ((NSEvent) -> Void)?

    convenience init() {
        self.init(
            contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        animationBehavior = .none
        ignoresMouseEvents = false
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func keyDown(with event: NSEvent) {
        keyHandler?(event)
    }
}

/// The snip overlay (`SnipApp.tsx` and the Windows shell's snip commands): captures the display under the pointer,
/// tints it, lets the user choose an area or a pixel, runs the job the pure `SnipReducer` makes and shows its card.
/// The capture is held only while the overlay is up; closing drops it and stops a running job.
@MainActor
final class SnipOverlay {
    private let panel = SnipPanel()
    private let canvas: SnipCanvas
    private let toast: Toast
    private let jobs: SnipJobs
    private let recording: Recording
    private let opener = SystemOpener()
    private var state = SnipState()
    private var shot: SnipShot?
    private var recordDisplay: CGDirectDisplayID?
    private var recordScreen: NSScreen?
    private var recordScale = 1.0
    private var windowIDs: [UInt32] = []
    private var startingRecord = false
    private var running: Task<Void, Never>?
    private var capturing: Task<Void, Never>?
    private var toastTimer: Task<Void, Never>?
    private var copiedTimer: Task<Void, Never>?
    private var card = SnipCardUi()

    /// Shows a line in the bar: why no snip could start.
    var notice: ((String) -> Void)?
    /// Opens Settings at a section (`providers`, `models`).
    var openSettings: ((String) -> Void)?

    init(palette: Palette, jobs: SnipJobs, recording: Recording) {
        self.jobs = jobs
        self.recording = recording
        canvas = SnipCanvas(palette: palette)
        toast = Toast(palette: palette)
        panel.contentView = canvas
        panel.keyHandler = { [weak self] event in self?.key(event) }
        canvas.onMouse = { [weak self] event, point in self?.mouse(event, point) }
    }

    /// Repaints in `palette`.
    func apply(_ palette: Palette) {
        canvas.palette = palette
        toast.apply(palette)
    }

    /// Captures the display under the pointer and opens the overlay for `fn`; a Screenshot or Record of the screen
    /// area acts at once, without the overlay. Pressing Record while recording stops it; pressing it while choosing
    /// does nothing. Without Screen Recording, macOS is asked once and the bar says where to turn it on.
    func start(_ fn: SnipFn) {
        let records = fn == .record || fn == .aiVideo
        if records {
            let choosing =
                ((state.fn == .record || state.fn == .aiVideo) && state.picking) || startingRecord
                || recording.isStarting
            switch recording.press(choosing: choosing) {
            case .stop:
                recording.stopFromUser()
                return
            case .ignore:
                return
            case .choose:
                break
            }
        }
        close()
        guard let screen = ScreenCapture.screenUnderPointer(), let display = ScreenCapture.displayId(screen) else {
            return
        }
        guard ScreenCapture.allowed else {
            ScreenCapture.requestAccess()
            notice?(SnipError.permission.message)
            return
        }
        let frame = screen.frame
        let scale = Double(screen.backingScaleFactor)
        let size = SnipSize(w: Double(frame.width), h: Double(frame.height))
        let options = SnipOptions(jobs.config.current)
        let area = options.area(fn)
        let whole = area == .screen && fn != .aiShot
        // Frames are read before the overlay shows; bounds need no permission and titles are never read.
        let picked = fn == .colour || area == .screen ? [] : WindowFrames.entries(on: display)
        let start = SnipEvent.start(
            fn: fn, screen: size, area: area, windows: picked.map(\.rect), colourFormat: options.colourFormat)
        if records {
            let ai = fn == .aiVideo
            if whole {
                startingRecord = true
                Task { [weak self] in
                    defer { self?.startingRecord = false }
                    if let error = await self?.recording.start(
                        display: display, screen: screen, area: .screen, ai: ai)
                    {
                        self?.toast.show(error.message, on: screen, error: true)
                    }
                }
                return
            }
            recordDisplay = display
            recordScreen = screen
            recordScale = scale
            windowIDs = picked.map(\.id)
            open(frame, fn, start, failure: nil)
            return
        }
        capturing = Task { [weak self] in
            do {
                let shot = try await ScreenCapture.capture(display: display, screen: size, scale: scale)
                guard !Task.isCancelled else { return }
                if whole {
                    await self?.screenShot(shot, on: screen)
                    return
                }
                self?.shot = shot
                self?.open(frame, fn, start, failure: nil)
            } catch {
                guard !Task.isCancelled else { return }
                let failure = ScreenCapture.allowed ? SnipError.capture(error.localizedDescription) : .permission
                if whole {
                    self?.toast.show(failure.message, on: screen, error: true)
                    return
                }
                self?.open(frame, fn, start, failure: failure)
            }
        }
    }

    /// Screenshot of the whole display without the overlay (`screen_shot` of the Windows shell): copied, saved, and a
    /// toast names the file or says what went wrong.
    private func screenShot(_ shot: SnipShot, on screen: NSScreen) async {
        let whole = SnipRect(x: 0, y: 0, w: shot.screen.w, h: shot.screen.h)
        guard let image = shot.crop(whole), Imaging.copy(image) else {
            toast.show(SnipError.copyFailed.message, on: screen, error: true)
            return
        }
        switch await jobs.save(whole, shot: shot) {
        case .success(let file): toast.show(SnipCard.saved(file.lastPathComponent), on: screen)
        case .failure(let error): toast.show(error.message, on: screen, error: true)
        }
    }

    /// Shows the Recording to AI card and sends `file` only when the recording stopped with user consent (`upload`).
    /// Off switches, quit and recorder errors save the file and send nothing.
    func sendVideo(_ file: RecordedFile, upload: Bool) {
        guard upload else { return }
        guard
            SnipAIRequest.allowed(
                running: jobs.ai.snipRunning(), options: SnipOptions(jobs.config.current), fn: .aiVideo)
        else { return }
        guard let screen = recording.recordedScreen ?? ScreenCapture.screenUnderPointer() ?? NSScreen.main else {
            return
        }
        close()
        let frame = screen.frame
        let size = SnipSize(w: Double(frame.width), h: Double(frame.height))
        panel.setFrame(frame, display: false)
        panel.orderFrontRegardless()
        panel.makeKey()
        canvas.setAccessibilityLabel(SnipFn.aiVideo.label)
        dispatch(.video(file, screen: size))
        guard let jobId = state.job?.id else { return }
        let jobs = self.jobs
        let onSending: @Sendable (String?) -> Void = { [weak self] label in
            guard let self else { return }
            Task { @MainActor [weak self] in
                guard let self, self.state.phase == .working, self.state.job?.id == jobId else { return }
                self.dispatch(.videoStage(id: jobId, .sending))
                if let label {
                    self.dispatch(.aiModel(id: jobId, model: label))
                }
            }
        }
        running = Task { [weak self] in
            let outcome = await jobs.sendVideo(file, onSending: onSending)
            guard !Task.isCancelled, let self, self.state.job?.id == jobId else { return }
            if case .failure(let error) = outcome, error.code == SnipError.cancelled.code {
                self.close()
                return
            }
            self.end(jobId, outcome.map(SnipResult.ai))
        }
    }

    private func open(_ frame: NSRect, _ fn: SnipFn, _ start: SnipEvent, failure: SnipError?) {
        panel.setFrame(frame, display: false)
        panel.orderFrontRegardless()
        panel.makeKey()
        canvas.setAccessibilityLabel(SnipCard.accessibilityLabel(fn))
        dispatch(start)
        if let failure {
            dispatch(.fail(failure, id: nil))
        }
    }

    /// Hides the overlay, stops the capture and any job, and drops the pixels.
    private func close() {
        capturing?.cancel()
        running?.cancel()
        toastTimer?.cancel()
        copiedTimer?.cancel()
        (capturing, running, toastTimer, copiedTimer) = (nil, nil, nil, nil)
        panel.orderOut(nil)
        shot = nil
        recordDisplay = nil
        recordScreen = nil
        windowIDs = []
        startingRecord = false
        state = SnipState()
        card = SnipCardUi()
        canvas.render(state, card: card, actions: [], loupe: [])
    }

    private func dispatch(_ event: SnipEvent) {
        let before = state
        state = SnipReducer.reduce(state, event)
        if state.closing {
            close()
            return
        }
        if state == before {
            return
        }
        if state.job != before.job, state.phase == .working, let job = state.job {
            copiedTimer?.cancel()
            copiedTimer = nil
            card = SnipCardUi()
            if job.fn != .aiVideo || state.video == nil {
                run(job)
            }
        }
        if case .ai(let answer) = state.result, state.result != before.result {
            card.thumbnail = SnipAIRequest.decodeThumbnail(answer.thumbnail).flatMap(NSImage.init(data:))
        }
        if state.phase != before.phase && SnipCard.toast(state) != nil {
            scheduleToast()
        }
        if state.phase != before.phase, let line = SnipCard.announcement(state) {
            NSAccessibility.post(
                element: NSApp as Any, notification: .announcementRequested,
                userInfo: [.announcement: line, .priority: NSAccessibilityPriorityLevel.high.rawValue])
        }
        render()
    }

    /// The card's actions.
    private var actions: [SnipCardAction] {
        SnipCard.actions(state)
    }

    private func render() {
        var loupe: [String] = []
        if state.picking && state.fn == .colour, let point = state.point {
            loupe = shot?.loupe(at: point) ?? []
        }
        canvas.render(state, card: card, actions: actions, loupe: loupe)
    }

    // MARK: input

    private func key(_ event: NSEvent) {
        let flags = event.modifierFlags
        guard
            let key = KeyMap.input(
                keyCode: event.keyCode, characters: event.charactersIgnoringModifiers,
                command: flags.contains(.command), control: flags.contains(.control),
                option: flags.contains(.option), shift: flags.contains(.shift))
        else { return }
        if SnipReducer.reduce(state, .key(key)) != state {
            dispatch(.key(key))
            return
        }
        // Keys the reducer does not use work the card: Tab moves between its buttons, Enter presses one.
        let targets = canvas.buttons.map { $0.target }
        guard state.showsCard, !targets.isEmpty else { return }
        if key.key == "Tab" {
            let count = targets.count
            card.focus = ((card.focus ?? (key.shift ? 0 : -1)) + (key.shift ? count - 1 : 1)) % count
            render()
        } else if key.key == "Enter" || key.key == "Space" {
            if let focus = card.focus, focus < targets.count {
                press(targets[focus])
            } else if let first = actions.first {
                perform(first)
            }
        }
    }

    private func mouse(_ event: NSEvent.EventType, _ point: SnipPoint) {
        if state.showsCard {
            let at = NSPoint(x: point.x, y: point.y)
            if event == .leftMouseDown, let hit = canvas.buttons.first(where: { $0.rect.contains(at) }) {
                press(hit.target)
            }
            card.hovered = canvas.cardFrame.contains(at)
            return
        }
        switch event {
        case .leftMouseDown: dispatch(.down(point))
        case .leftMouseDragged, .mouseMoved: dispatch(.move(point))
        case .leftMouseUp: dispatch(.up)
        default: break
        }
    }

    // MARK: card actions

    private func press(_ target: SnipCardTarget) {
        switch target {
        case .close: dispatch(.close)
        case .action(let index):
            let all = actions
            if index < all.count {
                perform(all[index])
            }
        }
    }

    private func perform(_ action: SnipCardAction) {
        switch action {
        case .fix(.again): dispatch(.again)
        case .fix(.force): dispatch(.retry(force: true))
        case .fix(.retry): dispatch(.retry(force: false))
        case .fix(.provider), .fix(.providers):
            close()
            openSettings?("providers")
        case .fix(.models):
            close()
            openSettings?("models")
        case .copyResult:
            guard case .ai(let answer) = state.result else { return }
            opener.copy(answer.result)
            card.copied = true
            render()
            copiedTimer?.cancel()
            copiedTimer = Task { [weak self] in
                try? await Task.sleep(nanoseconds: UInt64(Tokens.Snip.copied * 1_000_000_000))
                guard !Task.isCancelled, let self else { return }
                self.card.copied = false
                self.render()
            }
        }
    }

    /// A toast closes itself unless the pointer is on it.
    private func scheduleToast() {
        toastTimer?.cancel()
        toastTimer = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(Tokens.Snip.toast * 1_000_000_000))
            guard !Task.isCancelled, let self else { return }
            if self.card.hovered {
                self.scheduleToast()
            } else {
                self.dispatch(.close)
            }
        }
    }

    // MARK: jobs

    private func run(_ job: SnipJob) {
        running?.cancel()
        if job.fn == .record || job.fn == .aiVideo {
            runRecord(job)
            return
        }
        guard let shot else {
            dispatch(.fail(.noCapture, id: job.id))
            return
        }
        switch job.fn {
        case .record, .aiVideo:
            break
        case .colour:
            guard let point = job.point, let colour = shot.colour(at: point) else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            let text = colour.text(job.colourFormat)
            opener.copy(text)
            dispatch(.done(id: job.id, result: .colour(colour, text: text)))
        case .shot:
            guard let rect = job.rect, let crop = shot.crop(rect), Imaging.copy(crop) else {
                dispatch(.fail(.copyFailed, id: job.id))
                return
            }
            let jobs = self.jobs
            running = Task { [weak self] in
                let saved = await jobs.save(rect, shot: shot)
                guard !Task.isCancelled else { return }
                self?.end(job.id, saved.map { .shot(path: $0.path) })
            }
        case .text:
            guard let rect = job.rect else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            let jobs = self.jobs
            running = Task { [weak self] in
                let read = await jobs.text(rect, shot: shot)
                guard !Task.isCancelled else { return }
                self?.textRead(job.id, read)
            }
        case .aiText:
            guard let rect = job.rect else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            let jobs = self.jobs
            if let model = jobs.modelLabel(for: .snipText) {
                state = SnipReducer.reduce(state, .aiModel(id: job.id, model: model))
            }
            running = Task { [weak self] in
                let answer = await jobs.aiText(rect, shot: shot)
                guard !Task.isCancelled else { return }
                self?.end(job.id, answer.map(SnipResult.ai))
            }
        case .aiShot:
            guard let rect = job.rect else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            let jobs = self.jobs
            if let model = jobs.modelLabel(for: .snipImage) {
                state = SnipReducer.reduce(state, .aiModel(id: job.id, model: model))
            }
            running = Task { [weak self] in
                let answer = await jobs.aiShot(rect, shot: shot, force: job.force)
                guard !Task.isCancelled else { return }
                self?.end(job.id, answer.map(SnipResult.ai))
            }
        }
    }

    /// Hides the overlay so it is not recorded, starts the recorder, then closes on success or reshows with the error.
    private func runRecord(_ job: SnipJob) {
        guard let display = recordDisplay, let target = recordScreen,
            let area = recordArea(for: job, scale: recordScale, screenSize: state.screen)
        else {
            dispatch(.fail(.noSelection, id: job.id))
            return
        }
        let ai = job.fn == .aiVideo
        startingRecord = true
        panel.orderOut(nil)
        running = Task { [weak self] in
            defer { self?.startingRecord = false }
            try? await Task.sleep(nanoseconds: 120_000_000)
            guard !Task.isCancelled, let self else { return }
            let error = await self.recording.start(display: display, screen: target, area: area, ai: ai)
            guard !Task.isCancelled, self.state.job?.id == job.id else { return }
            if let error {
                self.panel.orderFrontRegardless()
                self.panel.makeKey()
                self.dispatch(.fail(error, id: job.id))
            } else {
                self.dispatch(.done(id: job.id, result: .record))
            }
        }
    }

    private func recordArea(for job: SnipJob, scale: Double, screenSize: SnipSize) -> RecordArea? {
        if let index = job.window, index < windowIDs.count, windowIDs[index] != 0 {
            return .window(windowIDs[index])
        }
        if state.area == .screen {
            return .screen
        }
        guard let rect = job.rect else { return nil }
        let width = Int((screenSize.w * scale).rounded())
        let height = Int((screenSize.h * scale).rounded())
        return SnipGeometry.selectionToPixels(rect, scale: scale, width: width, height: height).map(RecordArea.rect)
    }

    /// Copy text ended: the text goes on the pasteboard, the toast says how many lines.
    private func textRead(_ id: Int, _ outcome: Result<String, SnipError>) {
        if case .success(let text) = outcome {
            opener.copy(text)
        }
        end(id, outcome.map { .text(lines: $0.split(separator: "\n").count) })
    }

    /// A background job ended: its result or its error.
    private func end(_ id: Int, _ outcome: Result<SnipResult, SnipError>) {
        switch outcome {
        case .success(let result): dispatch(.done(id: id, result: result))
        case .failure(let error): dispatch(.fail(error, id: id))
        }
    }
}
