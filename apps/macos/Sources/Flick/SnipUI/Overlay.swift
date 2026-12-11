import AppKit
import FlickCore

/// Starts snips from the Commands rows, on the main actor.
struct SnipStart: SnipStarter {
    let run: @Sendable (SnipMode) async -> Void

    func start(_ mode: SnipMode) async {
        await run(mode)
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
/// The capture is held only while the overlay is up; closing drops it and stops a running translation.
@MainActor
final class SnipOverlay {
    private let panel = SnipPanel()
    private let canvas: SnipCanvas
    private let jobs: SnipJobs
    private let opener = SystemOpener()
    private var state = SnipState()
    private var shot: SnipShot?
    private var running: Task<Void, Never>?
    private var capturing: Task<Void, Never>?
    private var toastTimer: Task<Void, Never>?
    private var copiedTimer: Task<Void, Never>?
    private var card = SnipCardUi()

    /// Hands a snip to Ask (the bar opens with it attached).
    var attach: ((SnipAttachment) -> Void)?
    /// Shows a line in the bar: why no snip could start.
    var notice: ((String) -> Void)?
    /// Opens Settings at AI providers (the card's Set up a provider).
    var openProviders: (() -> Void)?

    init(palette: Palette, jobs: SnipJobs) {
        self.jobs = jobs
        canvas = SnipCanvas(palette: palette)
        panel.contentView = canvas
        panel.keyHandler = { [weak self] event in self?.key(event) }
        canvas.onMouse = { [weak self] event, point in self?.mouse(event, point) }
    }

    /// Repaints in `palette`.
    func apply(_ palette: Palette) {
        canvas.palette = palette
    }

    /// Captures the display under the pointer and opens the overlay in `mode`. A snip already open is replaced.
    /// Without Screen Recording, macOS is asked once and the bar says where to turn it on; nothing is captured.
    func start(_ mode: SnipMode) {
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
        capturing = Task { [weak self] in
            do {
                let shot = try await ScreenCapture.capture(display: display, screen: size, scale: scale)
                guard !Task.isCancelled else { return }
                self?.shot = shot
                self?.open(frame, mode: mode, size: size, failure: nil)
            } catch {
                guard !Task.isCancelled else { return }
                let failure = ScreenCapture.allowed ? SnipError.capture(String(describing: error)) : .permission
                self?.open(frame, mode: mode, size: size, failure: failure)
            }
        }
    }

    private func open(_ frame: NSRect, mode: SnipMode, size: SnipSize, failure: SnipError?) {
        panel.setFrame(frame, display: false)
        panel.orderFrontRegardless()
        panel.makeKey()
        dispatch(.start(mode: mode, screen: size))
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
            card = SnipCardUi()
            run(job)
        }
        if state.phase != before.phase && SnipCard.toast(state) != nil {
            scheduleToast()
        }
        render()
    }

    /// The card's actions.
    private var actions: [SnipCardAction] {
        SnipCard.actions(state)
    }

    private func render() {
        var loupe: [String] = []
        if state.picking && state.mode == .colour, let point = state.point {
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
        case .copy(let label, let text):
            opener.copy(text)
            copied(label, note: "Copied.")
        case .copyImage:
            guard let rect = state.rect, let crop = shot?.crop(rect) else { return }
            if Imaging.copy(crop) {
                copied(action.label, note: "Image copied.")
            }
        case .savePng:
            guard let rect = state.rect, let crop = shot?.crop(rect) else { return }
            do {
                let path = try Imaging.save(crop, home: FileManager.default.homeDirectoryForCurrentUser)
                card.note = "Saved to \(path)"
            } catch {
                card.note = SnipError.save(String(describing: error)).message
            }
            render()
        case .ask: dispatch(.ask)
        case .fix(.again): dispatch(.again)
        case .fix(.force): dispatch(.retry(force: true))
        case .fix(.retry): dispatch(.retry(force: false))
        case .fix(.provider):
            close()
            openProviders?()
        }
    }

    /// Shows "Copied" on the button for a moment, and the outcome in the card's note.
    private func copied(_ label: String, note: String) {
        card.copied = label
        card.note = note
        render()
        copiedTimer?.cancel()
        copiedTimer = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(Tokens.Snip.copied * 1_000_000_000))
            guard !Task.isCancelled else { return }
            self?.card.copied = nil
            self?.render()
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
        guard let shot else {
            dispatch(.fail(.noCapture, id: job.id))
            return
        }
        switch job.mode {
        case .colour:
            guard let point = job.point, let colour = shot.colour(at: point) else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            opener.copy(colour.hex)
            dispatch(.done(id: job.id, result: .colour(colour)))
        case .image:
            guard let rect = job.rect, let crop = shot.crop(rect), Imaging.copy(crop) else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            dispatch(.done(id: job.id, result: .image))
        case .copy, .translate, .ask:
            guard let rect = job.rect else {
                dispatch(.fail(.noSelection, id: job.id))
                return
            }
            let jobs = self.jobs
            running = Task { [weak self] in
                switch job.mode {
                case .copy:
                    let read = await jobs.text(rect, shot: shot)
                    guard !Task.isCancelled else { return }
                    self?.textRead(job.id, read)
                case .translate:
                    let translated = await jobs.translate(rect, shot: shot, force: job.force)
                    guard !Task.isCancelled else { return }
                    self?.end(job.id, translated.map { SnipResult.translate($0) })
                default:
                    let attached = await jobs.attachment(rect, shot: shot, force: job.force)
                    guard !Task.isCancelled else { return }
                    self?.attached(job.id, attached)
                }
            }
        }
    }

    /// Copy text ended: the text goes on the pasteboard, the toast says how many lines.
    private func textRead(_ id: Int, _ outcome: Result<String, SnipError>) {
        if case .success(let text) = outcome {
            opener.copy(text)
        }
        end(id, outcome.map { .copy(lines: $0.split(separator: "\n").count) })
    }

    /// A background job ended: its result or its error.
    private func end(_ id: Int, _ outcome: Result<SnipResult, SnipError>) {
        switch outcome {
        case .success(let result): dispatch(.done(id: id, result: result))
        case .failure(let error): dispatch(.fail(error, id: id))
        }
    }

    /// Ask: the overlay closes, then the bar opens with the snip attached.
    private func attached(_ id: Int, _ outcome: Result<SnipAttachment, SnipError>) {
        end(id, outcome.map { _ in .asked })
        if case .success(let attachment) = outcome {
            attach?(attachment)
        }
    }
}
