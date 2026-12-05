import AppKit
import FlickCore

/// A 1 pt rounded outline drawn over everything, in the line colour (`outline: 1px solid var(--l-line)`).
final class OutlineView: ThemedView {
    override func draw(_ dirtyRect: NSRect) {
        let inset = Tokens.Size.hairline / 2
        let radius = Tokens.Radius.window
        let path = NSBezierPath(
            roundedRect: bounds.insetBy(dx: inset, dy: inset), xRadius: radius, yRadius: radius)
        path.lineWidth = Tokens.Size.hairline
        palette.line.setStroke()
        path.stroke()
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

/// The launcher panel's content: input row, mode tabs, results and foot, stacked at the panel width.
/// Typing here is a stand-in until the reducer (2.4) takes over: the first character may enter a mode.
final class BarView: ThemedView {
    /// Size of the panel for the placeholder rows, capped at the panel's maximum height.
    static var size: NSSize {
        let height = Tokens.Size.input + ModeTabs.height + ResultsView.contentHeight + Tokens.Size.foot
        return NSSize(width: Tokens.Size.panelWidth, height: min(height, Tokens.Size.panelMaxHeight))
    }

    private let input: InputBar
    private let tabs: ModeTabs
    private let results: ResultsView
    private let foot: FootBar
    private let outline: OutlineView
    private var mode: Mode?
    private var text = ""
    private var selected = 0

    private var views: [ThemedView] {
        [input, tabs, results, foot, outline]
    }

    override init(palette: Palette) {
        input = InputBar(palette: palette)
        tabs = ModeTabs(palette: palette)
        results = ResultsView(palette: palette)
        foot = FootBar(palette: palette)
        outline = OutlineView(palette: palette)
        super.init(palette: palette)
        foot.count = SampleData.rows.count
        foot.hints = [("enter", "open"), ("cmd+enter", "reveal"), ("cmd+p", "pin"), ("esc", "close")]
        for view in views {
            addSubview(view)
        }
        frame = NSRect(origin: .zero, size: BarView.size)
    }

    /// Repaints the whole bar in `palette`.
    func apply(_ palette: Palette) {
        self.palette = palette
        for view in views {
            view.palette = palette
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override func layout() {
        super.layout()
        let w = bounds.width
        let tabsHeight = ModeTabs.height
        let bodyY = Tokens.Size.input + tabsHeight
        input.frame = NSRect(x: 0, y: 0, width: w, height: Tokens.Size.input)
        tabs.frame = NSRect(x: 0, y: Tokens.Size.input, width: w, height: tabsHeight)
        results.frame = NSRect(x: 0, y: bodyY, width: w, height: bounds.height - bodyY - Tokens.Size.foot)
        foot.frame = NSRect(x: 0, y: bounds.height - Tokens.Size.foot, width: w, height: Tokens.Size.foot)
        outline.frame = bounds
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
    }

    /// Resets to the plain, empty bar. Called each time the panel is shown.
    func reset() {
        mode = nil
        text = ""
        selected = 0
        refresh()
    }

    /// Handles one key press. Returns false for keys the bar does not use.
    func handle(_ event: NSEvent) -> Bool {
        switch event.keyCode {
        case 125, 126:
            selected = Selection.step(selected, count: SampleData.rows.count, by: event.keyCode == 125 ? 1 : -1)
        case 51:
            if !text.isEmpty {
                text.removeLast()
            } else {
                mode = nil
            }
        default:
            let held = event.modifierFlags.intersection([.command, .control])
            guard held.isEmpty, let typed = Typing.insertable(event.characters) else { return false }
            enter(typed)
        }
        refresh()
        return true
    }

    private func enter(_ typed: String) {
        if text.isEmpty {
            if mode == .query && typed == "=" {
                mode = .translate
                return
            }
            if mode == nil, let entered = Mode.of(typed) {
                mode = entered
                return
            }
        }
        text += typed
    }

    private func refresh() {
        input.mode = mode
        input.text = text
        tabs.selected = mode
        results.query = text
        results.selected = selected
    }
}
