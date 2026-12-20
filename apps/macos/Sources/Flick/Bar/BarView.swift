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
    /// The result list; read by the `--e2e` run.
    let results: ResultsView
    private let ask: AskView
    private let translate: TranslateView
    private let foot: FootBar
    private let outline: OutlineView

    /// The input row, the panel's first responder and its text input client.
    var textInput: InputBar { input }

    private var views: [ThemedView] {
        [input, tabs, results, ask, translate, foot, outline]
    }

    override init(palette: Palette) {
        input = InputBar(palette: palette)
        tabs = ModeTabs(palette: palette)
        results = ResultsView(palette: palette)
        ask = AskView(palette: palette)
        translate = TranslateView(palette: palette)
        foot = FootBar(palette: palette)
        outline = OutlineView(palette: palette)
        super.init(palette: palette)
        foot.hints = BarView.listHints
        ask.isHidden = true
        translate.isHidden = true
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
        ask.frame = results.frame
        translate.frame = results.frame
        foot.frame = NSRect(x: 0, y: bounds.height - Tokens.Size.foot, width: w, height: Tokens.Size.foot)
        outline.frame = bounds
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
    }

    /// Key hints of the list modes.
    private static let listHints: [(keys: String, label: String)] = [
        ("enter", "open"), ("cmd+enter", "reveal"), ("cmd+p", "pin"), ("esc", "close"),
    ]

    /// Opens a clicked link in an answer.
    var openLink: ((URL) -> Void)? {
        get { ask.openLink }
        set { ask.openLink = newValue }
    }

    /// Draws `state`: the mode and text, the tabs the live features offer, the rows or the Ask view, and the status
    /// line.
    func render(_ state: LauncherState) {
        input.mode = state.mode
        input.text = state.input
        tabs.modes = Mode.available(state.enabledSources)
        input.offered = tabs.modes
        tabs.selected = state.mode
        let asking = state.mode == .query
        let translating = state.mode == .translate
        results.isHidden = asking || translating
        ask.isHidden = !asking
        translate.isHidden = !translating
        if asking {
            ask.show(AskDisplay(state))
            foot.hints = BarView.askHints(state)
        } else if translating {
            translate.show(state.translate, copied: state.copied)
            foot.hints = BarView.translateHints
        } else {
            results.items = state.items
            results.query = state.input
            results.selected = state.selected
            foot.hints = BarView.listHints
        }
        foot.status = BarView.status(of: state)
    }

    /// Ask's footer: its shortcuts with a foot label, those that need an answer or attached text only when there is
    /// one (`Shortcuts`, scope `query`).
    private static func askHints(_ state: LauncherState) -> [(keys: String, label: String)] {
        Shortcuts.inScope("query").compactMap { shortcut -> (keys: String, label: String)? in
            guard let label = shortcut.foot else { return nil }
            if shortcut.when == .answer && state.query.text.isEmpty { return nil }
            if shortcut.when == .attachment && state.attachment == nil { return nil }
            return (shortcut.keys.lowercased(), label)
        }
    }

    /// Translate's footer: its shortcuts with a foot label (`Shortcuts`, scope `translate`).
    private static var translateHints: [(keys: String, label: String)] {
        Shortcuts.inScope("translate").compactMap { shortcut -> (keys: String, label: String)? in
            shortcut.foot.map { (shortcut.keys.lowercased(), $0) }
        }
    }

    /// The foot's line: the notice or copy result when there is one, else the one-time prefix hint, else the row count.
    private static func status(of state: LauncherState) -> String {
        if let notice = state.notice {
            return notice
        }
        if state.copied {
            return "Copied"
        }
        if state.copyFailed {
            return "Could not copy"
        }
        if let hint = state.firstHint {
            return hint.hintLine
        }
        return "\(state.items.count) results"
    }
}
