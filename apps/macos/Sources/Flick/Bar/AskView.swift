import AppKit
import FlickCore

/// The answer pane's text: read-only, never first responder (keys stay with the bar), and a click on a link (only
/// http and https links survive `AnswerMarkdown`) calls `openLink`. Nothing opens without a click.
final class AnswerTextView: NSTextView {
    /// Opens a clicked link.
    var openLink: ((URL) -> Void)?

    override var acceptsFirstResponder: Bool { false }

    override func mouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        let index = characterIndexForInsertion(at: point)
        guard let storage = textStorage, index < storage.length,
            let url = storage.attribute(.link, at: index, effectiveRange: nil) as? URL
        else { return }
        openLink?(url)
    }
}

/// The Ask body (`QueryView.tsx`, `Attachment.tsx`, `EmptyState.tsx`): the thinking modes and the effort on the
/// left, the attached text, the question, the AI disclosure line and the answer on the right. It only lays out an
/// `AskDisplay`; the answer is untrusted model output and is only ever drawn.
final class AskView: ThemedView {
    private let scroll = NSScrollView()
    private let answer = AnswerTextView()
    private var display: AskDisplay?

    /// Opens a clicked link in the answer.
    var openLink: ((URL) -> Void)? {
        get { answer.openLink }
        set { answer.openLink = newValue }
    }

    /// A new palette repaints the answer text too.
    override var palette: Palette {
        didSet {
            if let display {
                show(display)
            }
        }
    }

    override init(palette: Palette) {
        super.init(palette: palette)
        answer.isEditable = false
        answer.isSelectable = false
        answer.drawsBackground = false
        answer.textContainerInset = NSSize(width: Tokens.Space.sp10, height: Tokens.Space.sp9)
        answer.isVerticallyResizable = true
        answer.autoresizingMask = [.width]
        answer.textContainer?.widthTracksTextView = true
        scroll.documentView = answer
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
        let left = Tokens.Size.leftWidth
        scroll.frame = NSRect(x: left, y: 0, width: bounds.width - left, height: bounds.height)
        answer.frame.size.width = scroll.contentSize.width
    }

    /// Draws `display`, keeping the newest answer text in view while it streams.
    func show(_ display: AskDisplay) {
        self.display = display
        answer.textStorage?.setAttributedString(rightText(display))
        answer.scrollToEndOfDocument(nil)
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
        let left = Tokens.Size.leftWidth
        let hairline = Tokens.Size.hairline
        Draw.fill(palette.line, NSRect(x: left - hairline, y: 0, width: hairline, height: bounds.height))
        guard let display, !display.noProvider else { return }
        let caption = Fonts.ui(Tokens.Typography.caption)
        var y = Tokens.Space.sp3
        func group(_ title: String) {
            let text = Draw.attributed(title, caption, palette.muted)
            Draw.text(text, x: Tokens.Space.sp8, midY: y + Tokens.Size.group / 2)
            y += Tokens.Size.group
        }
        if !display.models.isEmpty {
            group("# models, fallback order")
            for (index, model) in display.models.enumerated() {
                let tag = display.localModels[index] ? "local" : ""
                let row = ResultRow(title: model, meta: tag, query: "", selected: index == display.selectedModel)
                row.draw(in: NSRect(x: 0, y: y, width: left - hairline, height: Tokens.Size.row), palette: palette)
                y += Tokens.Size.row
                if y > bounds.height - 2 * Tokens.Size.row { break }
            }
        }
        if let effort = display.effort {
            group("# effort")
            let rect = NSRect(x: 0, y: y, width: left - hairline, height: Tokens.Size.row)
            ResultRow(title: effort, meta: "shift+tab", query: "", selected: false).draw(in: rect, palette: palette)
        }
    }

    /// The right column as one attributed string.
    private func rightText(_ display: AskDisplay) -> NSAttributedString {
        let out = NSMutableAttributedString()
        let body = Fonts.prose(Tokens.Typography.body)
        let caption = Fonts.ui(Tokens.Typography.caption)
        func line(_ text: String, _ font: NSFont, _ color: NSColor) {
            out.append(Draw.attributed(text + "\n", font, color))
        }
        if display.noProvider {
            line(AskDisplay.emptyTitle, Fonts.prose(Tokens.Typography.title, .semibold), palette.text)
            line(AskDisplay.emptyBody, body, palette.muted)
            return out
        }
        if let head = display.attachmentHead {
            line(head, caption, palette.muted)
            let color = display.attachmentBlocked ? palette.accentText : palette.text
            line((display.attachmentBody ?? "") + "\n", caption, color)
        }
        if let question = display.question {
            line(question, Fonts.prose(Tokens.Typography.body, .semibold), palette.text)
        }
        if let marker = display.marker {
            line(marker, caption, palette.muted)
        }
        if display.thinking {
            line("thinking\u{2026}", caption, palette.muted)
        }
        for run in AnswerMarkdown.runs(display.answer) {
            out.append(styled(run))
        }
        if let error = display.error {
            line("\n" + error, caption, palette.accentText)
        }
        return out
    }

    /// One answer run in the prose face: bold, italic, code in the mono face, a link in the accent colour.
    private func styled(_ run: AnswerRun) -> NSAttributedString {
        let size = Tokens.Typography.body
        var font = run.code ? Fonts.ui(size) : Fonts.prose(size, run.strong ? .semibold : .regular)
        if run.emphasis {
            font = NSFontManager.shared.convert(font, toHaveTrait: .italicFontMask)
        }
        var attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: palette.text]
        if let link = run.link {
            attributes[.link] = link
            attributes[.foregroundColor] = palette.accentText
        }
        return NSAttributedString(string: run.text, attributes: attributes)
    }
}
