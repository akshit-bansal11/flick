import Foundation

/// Where a Recording to AI card is while the saved file is prepared and sent.
public enum VideoStage: Equatable, Sendable {
    /// Reading and base64-encoding the saved file off the main thread.
    case reading
    /// Sending the encoded recording to the video model.
    case sending
}

/// Where the overlay is: waiting for the capture, picking an area, working, then a result or an error.
public enum SnipPhase: Equatable, Sendable {
    case waiting, idle, selecting, working, result, error
}

/// What a finished job shows.
public enum SnipResult: Equatable, Sendable {
    /// The text was copied; it had this many lines.
    case text(lines: Int)
    /// The image was copied and saved to this file.
    case shot(path: String)
    /// A picked colour; `text` (in the chosen format) is on the pasteboard.
    case colour(SnipColourPick, text: String)
    /// A recording has started; the overlay closes with no card.
    case record
    /// An AI function's answer, shown next to its original on the card.
    case ai(SnipAiResult)
}

/// One piece of work for the shell: the reducer makes it, the overlay runs it.
public struct SnipJob: Equatable, Sendable {
    /// Counts jobs, so a late result of an old one is dropped.
    public let id: Int
    /// What to do.
    public let fn: SnipFn
    /// The area in points: a selection, a window's frame or the whole display; `nil` for Copy colour.
    public let rect: SnipRect?
    /// The pixel, for Copy colour.
    public let point: SnipPoint?
    /// How Copy colour writes the colour: `hex`, `rgb` or `oklch`.
    public let colourFormat: String
    /// Skip the protected-video and unchecked-text stops ("Send anyway").
    public let force: Bool
    /// The picked window index in `windows` when choosing a window area.
    public let window: Int?

    /// A job with these values.
    public init(
        id: Int, fn: SnipFn, rect: SnipRect?, point: SnipPoint?, colourFormat: String, force: Bool,
        window: Int? = nil
    ) {
        self.id = id
        self.fn = fn
        self.rect = rect
        self.point = point
        self.colourFormat = colourFormat
        self.force = force
        self.window = window
    }
}

/// The overlay's pure state (`apps/desktop/src/snip/reducer.ts`).
public struct SnipState: Equatable, Sendable {
    /// Counts captures.
    public var epoch = 0
    /// Where the overlay is.
    public var phase = SnipPhase.waiting
    /// The function this snip runs.
    public var fn = SnipFn.text
    /// How the area is chosen: a dragged rectangle, a window, or the whole display.
    public var area = SnipArea.rectangle
    /// How Copy colour writes the colour.
    public var colourFormat = SnipOptions.colourFormats[0]
    /// The overlay's size in points.
    public var screen = SnipSize(w: 0, h: 0)
    /// The windows that can be picked, front first, in overlay points.
    public var windows: [SnipRect] = []
    /// Window area: the window under the pointer.
    public var hover: Int?
    /// The selection; `nil` until a drag or a key makes one.
    public var rect: SnipRect?
    /// Where the current drag started.
    public var anchor: SnipPoint?
    /// Copy colour: the pixel under the pointer or the keyboard cursor.
    public var point: SnipPoint?
    /// The job running or last run.
    public var job: SnipJob?
    /// The finished job's result.
    public var result: SnipResult?
    /// Why the job failed.
    public var error: SnipError?
    /// Model name shown in the working AI card while waiting for a reply.
    public var aiModel: String?
    /// Finished recording shown in the card-only Recording to AI phase.
    public var video: RecordedFile?
    /// Current stage while sending a finished recording.
    public var videoStage: VideoStage?
    /// Esc or Close was pressed: the overlay hides once.
    public var closing = false

    /// The state before any capture.
    public init() {}

    /// True while an area or a pixel is being chosen.
    public var picking: Bool { phase == .idle || phase == .selecting }

    /// Whether a card (result, toast, error or working AI card) is on screen.
    public var showsCard: Bool {
        phase == .error || phase == .result || (phase == .working && (fn.isAi || video != nil))
    }
}

/// What the overlay feeds the reducer.
public enum SnipEvent: Equatable, Sendable {
    /// A capture of `screen` points is ready: the function, the area to start with, the windows on the display and
    /// the colour format.
    case start(
        fn: SnipFn, screen: SnipSize, area: SnipArea = .rectangle, windows: [SnipRect] = [],
        colourFormat: String = "hex")
    /// Opens the card-only Recording to AI phase for a saved file, starting at `.reading`.
    case video(RecordedFile, screen: SnipSize)
    /// Updates the stage of an active Recording to AI card for job `id`.
    case videoStage(id: Int, VideoStage)
    /// Mouse pressed, moved and released.
    case down(SnipPoint)
    case move(SnipPoint)
    case up
    /// A key press.
    case key(KeyInput)
    /// Job `id` finished.
    case done(id: Int, result: SnipResult)
    /// Sets the model name shown in the working AI card for job `id`.
    case aiModel(id: Int, model: String)
    /// A job failed, or (with no id) the capture did.
    case fail(SnipError, id: Int?)
    /// The error card's Try again or Send anyway.
    case retry(force: Bool)
    /// The card's Snip again.
    case again
    /// The card's Close.
    case close
}

/// The snip overlay's reducer: idle, selecting, working, then result or error. Tab switches between the rectangle and
/// window areas (Copy colour has none). In the rectangle area arrows move the selection 8 points, 1 with Option (Ctrl
/// on Windows), Shift resizes, and Enter snips (a centred half-screen rectangle with no selection); in the window
/// area Enter or a click picks the window under the pointer; in the screen area they take the whole display. Esc
/// closes from every phase.
public enum SnipReducer {
    private static let arrows: [String: (Double, Double)] = [
        "Left": (-1, 0), "Right": (1, 0), "Up": (0, -1), "Down": (0, 1),
    ]

    private static func middle(_ s: SnipSize) -> SnipPoint {
        SnipPoint(x: (s.w / 2).rounded(.down), y: (s.h / 2).rounded(.down))
    }

    /// Starts a job on `rect` (the area shown; `nil` for a colour) and the colour point.
    private static func work(
        _ s: SnipState, _ rect: SnipRect?, force: Bool = false, window: Int? = nil
    ) -> SnipState {
        var next = s
        next.phase = .working
        next.anchor = nil
        next.rect = rect
        next.result = nil
        next.error = nil
        next.aiModel = nil
        next.job = SnipJob(
            id: (s.job?.id ?? 0) + 1, fn: s.fn, rect: rect, point: s.point, colourFormat: s.colourFormat,
            force: force, window: window)
        return next
    }

    private static func onScreen(_ s: SnipState) -> SnipState {
        work(s, SnipRect(x: 0, y: 0, w: s.screen.w, h: s.screen.h))
    }

    private static func onWindow(_ s: SnipState, _ index: Int) -> SnipState {
        index < s.windows.count ? work(s, s.windows[index], window: index) : s
    }

    private static func onPoint(_ s: SnipState, _ point: SnipPoint) -> SnipState {
        var next = s
        next.point = point
        return work(next, nil)
    }

    private static func close(_ s: SnipState) -> SnipState {
        var next = s
        next.closing = true
        return next
    }

    /// Tab: the rectangle and window areas take turns; Copy colour has no areas.
    private static func nextArea(_ s: SnipState) -> SnipState {
        guard s.fn != .colour else { return s }
        var next = s
        next.phase = .idle
        next.area = s.area == .window ? .rectangle : .window
        next.rect = nil
        next.anchor = nil
        next.hover = nil
        return next
    }

    private static func key(_ s: SnipState, _ k: KeyInput) -> SnipState {
        if k.key == "Esc" {
            return close(s)
        }
        guard s.picking else { return s }
        if k.key == "Tab" {
            return nextArea(s)
        }
        if k.key == "Enter" {
            if s.fn == .colour {
                return onPoint(s, s.point ?? middle(s.screen))
            }
            switch s.area {
            case .screen: return onScreen(s)
            case .window: return s.hover.map { onWindow(s, $0) } ?? s
            case .rectangle: return work(s, s.rect ?? SnipGeometry.centred(s.screen))
            }
        }
        guard let arrow = arrows[k.key], s.area == .rectangle else { return s }
        let step = k.option ? SnipGeometry.stepFine : SnipGeometry.step
        let (dx, dy) = (arrow.0 * step, arrow.1 * step)
        var next = s
        if s.fn == .colour {
            let p = s.point ?? middle(s.screen)
            next.point = SnipGeometry.clampPoint(SnipPoint(x: p.x + dx, y: p.y + dy), s.screen)
            return next
        }
        let base = s.rect ?? SnipGeometry.centred(s.screen)
        next.rect =
            k.shift ? SnipGeometry.resized(base, dx, dy, s.screen) : SnipGeometry.moved(base, dx, dy, s.screen)
        next.phase = .selecting
        next.anchor = nil
        return next
    }

    private static func down(_ s: SnipState, _ point: SnipPoint) -> SnipState {
        guard s.picking else { return s }
        if s.fn == .colour {
            return onPoint(s, SnipGeometry.clampPoint(point, s.screen))
        }
        switch s.area {
        case .screen: return onScreen(s)
        case .window: return WindowPick.at(s.windows, point).map { onWindow(s, $0) } ?? s
        case .rectangle:
            var next = s
            next.phase = .selecting
            next.anchor = point
            next.rect = nil
            return next
        }
    }

    private static func move(_ s: SnipState, _ point: SnipPoint) -> SnipState {
        var next = s
        if let anchor = s.anchor {
            next.rect = SnipGeometry.rectBetween(anchor, point, s.screen)
            return next
        }
        guard s.picking else { return s }
        if s.fn == .colour {
            next.point = SnipGeometry.clampPoint(point, s.screen)
            return next
        }
        guard s.area == .window else { return s }
        next.hover = WindowPick.at(s.windows, point)
        return next
    }

    /// The state after `e`.
    public static func reduce(_ s: SnipState, _ e: SnipEvent) -> SnipState {
        var next = s
        switch e {
        case .start(let fn, let screen, let area, let windows, let colourFormat):
            next = SnipState()
            next.epoch = s.epoch + 1
            next.phase = .idle
            next.fn = fn
            next.area = fn == .colour ? .rectangle : area
            next.colourFormat = colourFormat
            next.screen = screen
            next.windows = windows
            next.point = fn == .colour ? middle(screen) : nil
            // Screenshot to AI of the whole screen sends at once; the overlay shows its answer.
            return fn == .aiShot && next.area == .screen ? onScreen(next) : next
        case .video(let file, let screen):
            next = SnipState()
            next.epoch = s.epoch + 1
            next.phase = .working
            next.fn = .aiVideo
            next.screen = screen
            next.video = file
            next.videoStage = .reading
            next.job = SnipJob(
                id: (s.job?.id ?? 0) + 1, fn: .aiVideo, rect: nil, point: nil, colourFormat: s.colourFormat,
                force: false)
            return next
        case .videoStage(let id, let stage):
            guard s.job?.id == id, s.phase == .working, s.video != nil else { return s }
            next.videoStage = stage
            return next
        case .down(let point):
            return down(s, point)
        case .move(let point):
            return move(s, point)
        case .up:
            guard s.anchor != nil else { return s }
            if let rect = s.rect, SnipGeometry.isUsable(rect) {
                return work(s, rect)
            }
            next.phase = .idle
            next.anchor = nil
            next.rect = nil
            return next
        case .key(let k):
            return key(s, k)
        case .done(let id, let result):
            guard s.job?.id == id, s.phase == .working else { return s }
            next.phase = .result
            next.result = result
            next.aiModel = nil
            next.videoStage = nil
            // A recording has started: no card, the overlay closes at once.
            return result == .record ? close(next) : next
        case .aiModel(let id, let model):
            guard s.job?.id == id, s.phase == .working else { return s }
            next.aiModel = model
            return next
        case .fail(let error, let id):
            if error.code == SnipError.cancelled.code || (id != nil && id != s.job?.id) {
                return s
            }
            next.phase = .error
            next.anchor = nil
            next.error = error
            next.aiModel = nil
            next.videoStage = nil
            return next
        case .retry(let force):
            guard s.phase == .error, s.video == nil, let job = s.job else { return s }
            return work(s, job.rect, force: force || job.force, window: job.window)
        case .again:
            next.phase = .idle
            next.anchor = nil
            next.rect = nil
            next.hover = nil
            next.result = nil
            next.error = nil
            next.aiModel = nil
            return next
        case .close:
            return close(s)
        }
    }
}

/// An action on a card; the first is Enter's.
public enum SnipCardAction: Equatable, Sendable {
    /// An error's fix.
    case fix(SnipFix)
    /// Copies an AI answer to the pasteboard.
    case copyResult

    /// The button's name.
    public var label: String {
        switch self {
        case .fix(let fix): return fix.label
        case .copyResult: return "Copy result"
        }
    }
}

/// What the result card shows (`ResultCard.tsx` and `copy.ts`): the hint while picking, a toast for a finished snip,
/// else the error dialog with its title and fix.
public enum SnipCard {
    /// The status line while a translation runs.
    public static let translating = "Translating\u{2026}"

    /// The hint line while picking (`hintFor`): what the pointer and keys do for this function and area.
    public static func hint(_ fn: SnipFn, _ area: SnipArea) -> String {
        let dot = " \u{00B7} "
        if fn == .colour {
            return ["Move to a pixel", "Click or Enter copies its colour", "Arrows nudge", "Esc cancels"]
                .joined(separator: dot)
        }
        if fn == .record || fn == .aiVideo {
            let how: [String]
            switch area {
            case .window: how = ["Point at a window", "Click or Enter records it", "Tab: rectangle"]
            case .screen: how = ["Enter records the whole screen"]
            case .rectangle: how = ["Drag to select", "Enter records", "Tab: window"]
            }
            return (["Recording starts when you choose the area"] + how + ["Esc cancels"]).joined(separator: dot)
        }
        switch area {
        case .window:
            return ["Point at a window", "Click or Enter snips it", "Tab: rectangle", "Esc cancels"]
                .joined(separator: dot)
        case .screen:
            return ["Enter snips the whole screen", "Esc cancels"].joined(separator: dot)
        case .rectangle:
            return [
                "Drag to select", "Arrows move", "Shift+Arrows resize", "Enter snips", "Tab: window", "Esc cancels",
            ]
            .joined(separator: dot)
        }
    }

    /// The overlay's VoiceOver label: the function and what to choose.
    public static func accessibilityLabel(_ fn: SnipFn) -> String {
        switch fn {
        case .text: return "Copy text: choose an area or a window"
        case .shot: return "Screenshot: choose an area or a window"
        case .colour: return "Copy colour: choose a pixel"
        case .record: return "Record: choose an area or a window"
        case .aiText: return "Text to AI: choose an area or a window"
        case .aiShot: return "Screenshot to AI: choose an area or a window"
        case .aiVideo: return "Recording to AI: choose an area or a window"
        }
    }

    /// True when the card is an AI card (original next to result), including while the model works.
    public static func isAi(_ s: SnipState) -> Bool {
        guard s.error == nil else { return false }
        if case .ai = s.result {
            return true
        }
        return s.phase == .working && (s.fn.isAi || s.video != nil)
    }

    /// What the Original column says while an AI job runs.
    public static func doing(_ fn: SnipFn) -> String {
        switch fn {
        case .aiShot: return "Sending the image\u{2026}"
        case .aiVideo: return "Reading the recording\u{2026}"
        default: return "Reading the text\u{2026}"
        }
    }

    /// What the Result column says while waiting for the model's answer.
    public static func waiting(model: String?, stage: VideoStage? = nil) -> String {
        if stage == .reading {
            return "Reading the recording\u{2026}"
        }
        if stage == .sending {
            guard let model, !model.isEmpty else { return "Sending the recording to your model\u{2026}" }
            return "Sending the recording to \(model)\u{2026}"
        }
        guard let model, !model.isEmpty else { return "Waiting for the answer\u{2026}" }
        return "Waiting for \(model)\u{2026}"
    }

    /// The card's actions; the first is Enter's. A recording card keeps only its Settings buttons on error.
    public static func actions(_ s: SnipState) -> [SnipCardAction] {
        if let fix = s.error?.fix {
            if s.video != nil && fix != .provider && fix != .providers && fix != .models {
                return []
            }
            return [.fix(fix)]
        }
        if case .ai = s.result {
            return [.copyResult]
        }
        return []
    }

    /// The card's heading: the error's, the AI function's label, or "Snip".
    public static func title(_ s: SnipState) -> String {
        if s.error != nil {
            return "Snip did not finish"
        }
        return isAi(s) ? s.fn.label : "Snip"
    }

    /// The toast line of a finished snip (`toastText`); `nil` while there is none.
    public static func toast(_ s: SnipState) -> String? {
        guard s.phase == .result else { return nil }
        switch s.result {
        case .text(let lines): return "Copied \(lines) \(lines == 1 ? "line" : "lines")."
        case .shot(let path): return saved(URL(fileURLWithPath: path).lastPathComponent)
        case .colour(_, let text): return "Copied \(text)"
        case .record, .ai, nil: return nil
        }
    }

    /// What VoiceOver is told when a snip ends (the drawn card has no accessibility children); `nil` when there is
    /// nothing to say.
    public static func announcement(_ s: SnipState) -> String? {
        switch s.phase {
        case .error: return s.error?.message
        case .result:
            if case .ai(let answer) = s.result { return "\(answer.result). \(answer.disclosure)" }
            return toast(s)
        default: return nil
        }
    }

    /// The Screenshot toast: copied, and the name of the file it was saved as.
    public static func saved(_ file: String) -> String {
        "Screenshot copied and saved: \(file)"
    }

    /// The disclosure under a translation (UX-09): AI generated, the provider and the model.
    public static func disclosure(_ t: SnipTranslated) -> String {
        (["AI generated", t.provider] + (t.model.isEmpty ? [] : [t.model])).joined(separator: " \u{00B7} ")
    }

    /// The Original section's heading.
    public static func originalTitle(_ t: SnipTranslated) -> String {
        t.sourceLanguage.isEmpty ? "Original" : "Original \u{00B7} \(t.sourceLanguage)"
    }
}
