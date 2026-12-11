import AppKit
import FlickCore

/// The Translate body (`TranslateView.tsx`): the hint before the first Enter, the request in flight, the error as a
/// sentence, or the result with its target language, Natural (Enter copies) and Literal (Cmd+Shift+C copies)
/// sections and the AI disclosure line. Model output is untrusted and is only ever drawn.
final class TranslateView: ThemedView {
    private let scroll = NSScrollView()
    private let body = AnswerTextView()
    private var shown: (state: TranslateState, copied: Bool)?

    /// A new palette repaints the text too.
    override var palette: Palette {
        didSet {
            if let shown {
                show(shown.state, copied: shown.copied)
            }
        }
    }

    override init(palette: Palette) {
        super.init(palette: palette)
        body.isEditable = false
        body.isSelectable = false
        body.drawsBackground = false
        body.textContainerInset = NSSize(width: Tokens.Space.sp10, height: Tokens.Space.sp9)
        body.isVerticallyResizable = true
        body.autoresizingMask = [.width]
        body.textContainer?.widthTracksTextView = true
        scroll.documentView = body
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        addSubview(scroll)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override func layout() {
        super.layout()
        scroll.frame = bounds
        body.frame.size.width = scroll.contentSize.width
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
    }

    /// Draws `state`; `copied` is true while the "Copied" confirmation shows.
    func show(_ state: TranslateState, copied: Bool) {
        shown = (state, copied)
        body.textStorage?.setAttributedString(text(state, copied: copied))
        needsDisplay = true
    }

    private func text(_ state: TranslateState, copied: Bool) -> NSAttributedString {
        let out = NSMutableAttributedString()
        let prose = Fonts.prose(Tokens.Typography.body)
        let caption = Fonts.ui(Tokens.Typography.caption)
        func line(_ text: String, _ font: NSFont, _ color: NSColor) {
            out.append(Draw.attributed(text + "\n", font, color))
        }
        switch state.status {
        case .idle: line(TranslateText.hint, caption, palette.muted)
        case .busy: line(SnipCard.translating, caption, palette.muted)
        case .error: line(state.error ?? "", prose, palette.text)
        case .done: break
        }
        guard let result = state.result else { return out }
        line("Into \(result.target)\n", caption, palette.muted)
        line(SnipCard.originalTitle(result), caption, palette.muted)
        line(result.source + "\n", caption, palette.text)
        let sections: [(TranslatePart, String, String, String)] = [
            (.natural, "Natural", "enter", result.conversational),
            (.literal, "Literal", "cmd+shift+c", result.strict),
        ]
        for (part, title, keys, value) in sections {
            let done = copied && state.copiedPart == part
            line("\(title)  \(done ? "\u{2713} Copied" : keys)", caption, palette.muted)
            line(value + "\n", prose, palette.text)
        }
        line(SnipCard.disclosure(result), caption, palette.muted)
        return out
    }
}
