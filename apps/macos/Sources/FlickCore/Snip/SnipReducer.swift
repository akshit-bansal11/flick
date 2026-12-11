import Foundation

/// Where the overlay is: waiting for the capture, picking an area, working, then a result or an error.
public enum SnipPhase: Equatable, Sendable {
    case waiting, idle, selecting, working, result, error
}

/// What a finished job shows.
public enum SnipResult: Equatable, Sendable {
    /// The text was copied; it had this many lines.
    case copy(lines: Int)
    /// The image was copied.
    case image
    /// The snip went to Ask; the overlay closes.
    case asked
    /// A translation.
    case translate(SnipTranslated)
    /// A picked colour (its hex is on the pasteboard).
    case colour(SnipColourPick)
}

/// One piece of work for the shell: the reducer makes it, the overlay runs it.
public struct SnipJob: Equatable, Sendable {
    /// Counts jobs, so a late result of an old one is dropped.
    public let id: Int
    /// What to do.
    public let mode: SnipMode
    /// The selection, for every mode but colour.
    public let rect: SnipRect?
    /// The pixel, in colour mode.
    public let point: SnipPoint?
    /// Skip the protected-video and unchecked-text stops ("Send anyway").
    public let force: Bool
}

/// The overlay's pure state (`apps/desktop/src/snip/reducer.ts`).
public struct SnipState: Equatable, Sendable {
    /// Counts captures.
    public var epoch = 0
    /// Where the overlay is.
    public var phase = SnipPhase.waiting
    /// The chosen mode.
    public var mode = SnipMode.copy
    /// The overlay's size in points.
    public var screen = SnipSize(w: 0, h: 0)
    /// The selection; `nil` until a drag or a key makes one.
    public var rect: SnipRect?
    /// Where the current drag started.
    public var anchor: SnipPoint?
    /// Colour mode: the pixel under the pointer or the keyboard cursor.
    public var point: SnipPoint?
    /// The job running or last run.
    public var job: SnipJob?
    /// The finished job's result.
    public var result: SnipResult?
    /// Why the job failed.
    public var error: SnipError?
    /// Esc or Close was pressed: the overlay hides once.
    public var closing = false

    /// The state before any capture.
    public init() {}

    /// True while an area or a pixel is being chosen.
    public var picking: Bool { phase == .idle || phase == .selecting }

    /// Whether a card (skeleton, result, toast or error) is on screen; Ask closes the overlay instead.
    public var showsCard: Bool {
        if phase == .error {
            return true
        }
        if phase == .result {
            return result != .asked
        }
        return phase == .working && job?.mode == .translate
    }
}

/// What the overlay feeds the reducer.
public enum SnipEvent: Equatable, Sendable {
    /// A capture of `screen` points is ready.
    case start(mode: SnipMode, screen: SnipSize)
    /// Mouse pressed, moved and released.
    case down(SnipPoint)
    case move(SnipPoint)
    case up
    /// A key press.
    case key(KeyInput)
    /// Job `id` finished.
    case done(id: Int, result: SnipResult)
    /// A job failed, or (with no id) the capture did.
    case fail(SnipError, id: Int?)
    /// The error card's Try again or Send anyway.
    case retry(force: Bool)
    /// The card's Ask about this.
    case ask
    /// The card's Snip again.
    case again
    /// The card's Close.
    case close
}

/// The snip overlay's reducer: idle, selecting, working, then result or error. Arrows move the selection 8
/// points, 1 with Option (Ctrl on Windows); Shift resizes; Tab changes mode; Enter snips (a centred half-screen
/// rectangle with no selection); Esc closes from every phase.
public enum SnipReducer {
    private static let arrows: [String: (Double, Double)] = [
        "Left": (-1, 0), "Right": (1, 0), "Up": (0, -1), "Down": (0, 1),
    ]

    private static func middle(_ s: SnipSize) -> SnipPoint {
        SnipPoint(x: (s.w / 2).rounded(.down), y: (s.h / 2).rounded(.down))
    }

    /// Starts a job from the current selection or colour point.
    private static func work(_ s: SnipState, mode: SnipMode? = nil, force: Bool = false) -> SnipState {
        var next = s
        next.phase = .working
        next.anchor = nil
        next.result = nil
        next.error = nil
        next.job = SnipJob(id: (s.job?.id ?? 0) + 1, mode: mode ?? s.mode, rect: s.rect, point: s.point, force: force)
        return next
    }

    private static func close(_ s: SnipState) -> SnipState {
        var next = s
        next.closing = true
        return next
    }

    private static func key(_ s: SnipState, _ k: KeyInput) -> SnipState {
        if k.key == "Esc" {
            return close(s)
        }
        guard s.picking else { return s }
        var next = s
        if k.key == "Tab" {
            next.mode = s.mode.cycled(back: k.shift)
            if next.mode == .colour && next.point == nil {
                next.point = middle(s.screen)
            }
            return next
        }
        if k.key == "Enter" {
            if s.mode == .colour {
                next.point = s.point ?? middle(s.screen)
            } else {
                next.rect = s.rect ?? SnipGeometry.centred(s.screen)
            }
            return work(next)
        }
        guard let arrow = arrows[k.key] else { return s }
        let step = k.option ? SnipGeometry.stepFine : SnipGeometry.step
        let (dx, dy) = (arrow.0 * step, arrow.1 * step)
        if s.mode == .colour {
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

    /// The state after `e`.
    public static func reduce(_ s: SnipState, _ e: SnipEvent) -> SnipState {
        var next = s
        switch e {
        case .start(let mode, let screen):
            next = SnipState()
            next.epoch = s.epoch + 1
            next.phase = .idle
            next.mode = mode
            next.screen = screen
            next.point = mode == .colour ? middle(screen) : nil
            return next
        case .down(let point):
            guard s.picking else { return s }
            if s.mode == .colour {
                next.point = SnipGeometry.clampPoint(point, s.screen)
                return work(next)
            }
            next.phase = .selecting
            next.anchor = point
            next.rect = nil
            return next
        case .move(let point):
            if let anchor = s.anchor {
                next.rect = SnipGeometry.rectBetween(anchor, point, s.screen)
                return next
            }
            guard s.mode == .colour && s.picking else { return s }
            next.point = SnipGeometry.clampPoint(point, s.screen)
            return next
        case .up:
            guard s.anchor != nil else { return s }
            if let rect = s.rect, SnipGeometry.isUsable(rect) {
                return work(s)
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
            // Ask hands the snip to the bar, so the overlay closes.
            next.closing = result == .asked
            return next
        case .fail(let error, let id):
            if error.code == SnipError.cancelled.code || (id != nil && id != s.job?.id) {
                return s
            }
            next.phase = .error
            next.anchor = nil
            next.error = error
            return next
        case .retry(let force):
            guard s.phase == .error, let job = s.job else { return s }
            return work(s, mode: job.mode, force: force)
        case .ask:
            return s.phase == .result && s.rect != nil ? work(s, mode: .ask) : s
        case .again:
            next.phase = .idle
            next.anchor = nil
            next.rect = nil
            next.result = nil
            next.error = nil
            return next
        case .close:
            return close(s)
        }
    }
}

/// An action on a card; the first is Enter's.
public enum SnipCardAction: Equatable, Sendable {
    /// Copy this text.
    case copy(label: String, text: String)
    /// Copy the selected pixels.
    case copyImage
    /// Save the selected pixels as a PNG.
    case savePng
    /// Ask about the snip.
    case ask
    /// An error's fix.
    case fix(SnipFix)

    /// The button's name.
    public var label: String {
        switch self {
        case .copy(let label, _): return label
        case .copyImage: return "Copy image"
        case .savePng: return "Save PNG"
        case .ask: return "Ask about this"
        case .fix(let fix): return fix.label
        }
    }
}

/// What the result card shows (`ResultCard.tsx`): its title, the toast line, and its actions.
public enum SnipCard {
    /// The hint while choosing an area, and while choosing a pixel.
    public static let areaHint = """
        Drag to select \u{00B7} Arrows move \u{00B7} Shift+Arrows resize \u{00B7} Enter snips \u{00B7} Tab changes \
        mode \u{00B7} Esc cancels
        """
    public static let colourHint = """
        Move to a pixel \u{00B7} Click or Enter copies its colour \u{00B7} Arrows nudge \u{00B7} Tab changes mode \
        \u{00B7} Esc cancels
        """
    /// The status line while a translation runs.
    public static let translating = "Translating\u{2026}"
    /// Where the original goes when only the image was sent and the model gave no transcription.
    public static let readFromImage = "Read from the image."
    /// The notice when the model got text in place of the image (decision 8).
    public static let sentAsText = "Sent as text: this model does not read images."

    /// The card's actions; the first is Enter's.
    public static func actions(_ s: SnipState) -> [SnipCardAction] {
        if let error = s.error {
            return error.fix.map { [.fix($0)] } ?? []
        }
        switch s.result {
        case .colour(let colour):
            return [
                .copy(label: "Copy hex", text: colour.hex), .copy(label: "Copy rgb", text: colour.rgbText),
                .copy(label: "Copy oklch", text: colour.oklchText),
            ]
        case .translate(let t) where s.rect != nil:
            return [
                .copy(label: "Copy natural", text: t.conversational), .copy(label: "Copy literal", text: t.strict),
                .copyImage, .savePng, .ask,
            ]
        default:
            return []
        }
    }

    /// The card's heading.
    public static func title(_ s: SnipState) -> String {
        if s.error != nil {
            return "Snip did not finish"
        }
        if s.phase == .working {
            return "Translate"
        }
        if case .colour(let colour) = s.result {
            return "Picked \(colour.hex)"
        }
        return "Translation"
    }

    /// The toast line for Copy text and Copy image, which show no dialog; `nil` for every other card.
    public static func toast(_ s: SnipState) -> String? {
        guard s.phase == .result else { return nil }
        switch s.result {
        case .copy(let lines): return "Copied \(lines) \(lines == 1 ? "line" : "lines")."
        case .image: return "Image copied."
        default: return nil
        }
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
