import AppKit
import FlickCore

/// The tray menu card (ADR-013): a status row and four items (five while recording) on a flat panel.
final class TrayMenuView: ThemedView {
    /// The rows; setting them resizes and redraws the card.
    var items: [TrayItem] {
        didSet {
            selected = min(selected, max(0, items.count - 1))
            frame.size.height = TrayMenuView.height(for: items.count)
            needsDisplay = true
        }
    }
    private let version: String
    private var selected = 0

    /// Height for `count` rows: status header, outer padding, rows and the separator before Quit.
    static func height(for count: Int) -> CGFloat {
        let separator = Tokens.Space.sp2 * 2 + Tokens.Size.hairline
        return Tokens.Size.menuHead + Tokens.Space.sp3 * 2 + CGFloat(count) * Tokens.Size.menuItem + separator
    }

    /// Called with the action of the row that was clicked or chosen with Enter.
    var onAction: (TrayAction) -> Void = { _ in }

    init(palette: Palette, items: [TrayItem], version: String) {
        self.items = items
        self.version = version
        super.init(palette: palette)
        frame = NSRect(x: 0, y: 0, width: Tokens.Size.menuWidth, height: TrayMenuView.height(for: items.count))
        addTrackingArea(
            NSTrackingArea(rect: .zero, options: [.mouseMoved, .activeAlways, .inVisibleRect], owner: self))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    // The card is drawn by hand, so VoiceOver gets the menu and one press-able item per row from here.
    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityRole() -> NSAccessibility.Role? { .menu }
    override func accessibilityLabel() -> String? { Brand.displayName }
    override func accessibilityChildren() -> [Any]? {
        items.enumerated().map { index, item in
            let row = TrayRowElement { [weak self] in self?.onAction(item.action) }
            row.setAccessibilityRole(.menuItem)
            row.setAccessibilityLabel(item.label)
            row.setAccessibilityParent(self)
            row.setAccessibilityFrameInParentSpace(rect(of: index))
            return row
        }
    }

    /// Row rectangles: 38 pt status, 6 pt list padding, 32 pt items, a 9 pt separator before the last item.
    private func rect(of index: Int) -> NSRect {
        let separator = Tokens.Space.sp2 * 2 + Tokens.Size.hairline
        let gap = index == items.count - 1 ? separator : 0
        let y = Tokens.Size.menuHead + Tokens.Space.sp3 + CGFloat(index) * Tokens.Size.menuItem + gap
        return NSRect(x: 0, y: y, width: bounds.width, height: Tokens.Size.menuItem)
    }

    override func draw(_ dirtyRect: NSRect) {
        Draw.fill(palette.panel, bounds)
        let font = Fonts.ui(Tokens.Typography.caption)
        let headMid = Tokens.Size.menuHead / 2
        var x = Tokens.Space.sp6
        let dot = Draw.attributed("●", font, palette.accent)
        Draw.text(dot, x: x, midY: headMid)
        x += Draw.width(dot) + Tokens.Space.sp4
        let name = Draw.attributed(Brand.displayName, Fonts.ui(Tokens.Typography.caption, .semibold), palette.text)
        Draw.text(name, x: x, midY: headMid)
        x += Draw.width(name) + Tokens.Space.sp4
        Draw.text(Draw.attributed("v" + version, font, palette.muted), x: x, midY: headMid)
        let hairline = Tokens.Size.hairline
        Draw.fill(palette.line, NSRect(x: 0, y: Tokens.Size.menuHead - hairline, width: bounds.width, height: hairline))

        for (index, item) in items.enumerated() {
            let row = rect(of: index)
            if index == items.count - 1 {
                let y = row.minY - Tokens.Space.sp2 - Tokens.Size.hairline
                Draw.fill(palette.line, NSRect(x: 0, y: y, width: bounds.width, height: Tokens.Size.hairline))
            }
            if index == selected { Draw.fill(palette.sel, row) }
            Draw.text(Draw.attributed(item.label, font, palette.text), x: Tokens.Space.sp6, midY: row.midY)
            if !item.keys.isEmpty {
                let keys = Draw.attributed(item.keys, font, palette.muted)
                Draw.text(keys, right: row.maxX - Tokens.Space.sp6, midY: row.midY)
            }
        }
        let outline = NSBezierPath(rect: bounds.insetBy(dx: Tokens.Size.hairline / 2, dy: Tokens.Size.hairline / 2))
        outline.lineWidth = Tokens.Size.hairline
        palette.line.setStroke()
        outline.stroke()
    }

    private func index(at point: NSPoint) -> Int? {
        items.indices.first { rect(of: $0).contains(point) }
    }

    override func mouseMoved(with event: NSEvent) {
        guard let hit = index(at: convert(event.locationInWindow, from: nil)), hit != selected else { return }
        selected = hit
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        guard let hit = index(at: convert(event.locationInWindow, from: nil)) else { return }
        onAction(items[hit].action)
    }

    /// Handles Up, Down, Enter and Space. Returns false for other keys.
    func handle(_ event: NSEvent) -> Bool {
        switch event.keyCode {
        case 125, 126:
            selected = Selection.step(selected, count: items.count, by: event.keyCode == 125 ? 1 : -1)
            needsDisplay = true
        case 36, 76, 49:
            onAction(items[selected].action)
        default:
            return false
        }
        return true
    }
}

/// One tray row as VoiceOver sees it; a press runs the row's action.
private final class TrayRowElement: NSAccessibilityElement {
    private let press: () -> Void

    init(press: @escaping () -> Void) {
        self.press = press
        super.init()
    }

    override func accessibilityPerformPress() -> Bool {
        press()
        return true
    }
}

/// The tray menu window, shown under the menu bar item.
final class TrayPanel {
    private let panel: PopupPanel
    private let menu: TrayMenuView
    private var hotkey: String
    private var updateVersion: String?
    private var recording = false

    init(palette: Palette, hotkey: String, version: String, onAction: @escaping (TrayAction) -> Void) {
        self.hotkey = hotkey
        menu = TrayMenuView(palette: palette, items: TrayMenuModel.items(hotkey: hotkey, update: nil), version: version)
        panel = PopupPanel(size: menu.frame.size)
        panel.contentView = menu
        menu.onAction = { [weak panel] action in
            panel?.orderOut(nil)
            onAction(action)
        }
        panel.keyHandler = { [weak self] event in
            guard event.keyCode != 53 else {
                self?.panel.orderOut(nil)
                return true
            }
            return self?.menu.handle(event) ?? false
        }
    }

    /// Names the update that was found in the update row, which then opens its release page.
    func showUpdate(_ version: String) {
        updateVersion = version
        refresh()
    }

    /// Shows or hides the Stop recording row at the top of the menu.
    func setRecording(_ active: Bool) {
        guard recording != active else { return }
        recording = active
        refresh()
    }

    private func refresh() {
        menu.items = TrayMenuModel.items(hotkey: hotkey, update: updateVersion, recording: recording)
        panel.setContentSize(menu.frame.size)
    }

    /// Shows the launcher hotkey that is bound now.
    func setHotkey(_ accelerator: String) {
        hotkey = accelerator
        refresh()
    }

    /// Repaints the menu in `palette`.
    func apply(_ palette: Palette) {
        menu.palette = palette
    }

    /// Shows the menu with its top edge at the bottom of `anchor` (the menu bar item, in screen coordinates),
    /// or hides it when it is showing.
    func toggle(below anchor: NSRect) {
        guard !panel.isVisible else {
            panel.orderOut(nil)
            return
        }
        let width = panel.frame.width
        let screen = NSScreen.screens.first { $0.frame.intersects(anchor) } ?? NSScreen.main
        let maxX = (screen?.visibleFrame.maxX ?? anchor.maxX) - width
        panel.show(topLeft: NSPoint(x: min(anchor.midX - width / 2, maxX), y: anchor.minY))
    }
}
