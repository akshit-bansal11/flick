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

/// The launcher panel's content: input row, mode tabs, results and foot, stacked at the panel width. It only
/// draws the reducer's state; keys go to the `BarController`.
final class BarView: ThemedView {
    /// Size of the panel: the full width and the panel's maximum height.
    static var size: NSSize {
        NSSize(width: Tokens.Size.panelWidth, height: Tokens.Size.panelMaxHeight)
    }

    private let input: InputBar
    private let tabs: ModeTabs
    private let results: ResultsView
    private let foot: FootBar
    private let outline: OutlineView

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

    /// Draws `state`: the mode and text, the tabs the live features offer, the rows and the status line.
    func render(_ state: LauncherState) {
        input.mode = state.mode
        input.text = state.input
        tabs.modes = Mode.available(state.enabledSources)
        tabs.selected = state.mode
        results.items = state.items
        results.query = state.input
        results.selected = state.selected
        foot.status = BarView.status(of: state)
    }

    /// The foot's line: the notice or copy result when there is one, else the row count.
    private static func status(of state: LauncherState) -> String {
        if let notice = state.notice {
            return notice
        }
        if state.copied {
            return "Copied"
        }
        return state.copyFailed ? "Could not copy" : "\(state.items.count) results"
    }
}
