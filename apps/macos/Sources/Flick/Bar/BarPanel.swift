import AppKit
import FlickCore

/// The launcher window: built once and kept hidden, so the hotkey only has to show it.
@MainActor
final class BarPanel {
    private let panel: PopupPanel
    private let bar: BarView
    private let controller: BarController

    init(palette: Palette, controller: BarController) {
        self.controller = controller
        bar = BarView(palette: palette)
        panel = PopupPanel(size: BarView.size)
        panel.contentView = bar
        bar.wantsLayer = true
        bar.layer?.cornerRadius = Tokens.Radius.window
        bar.layer?.masksToBounds = true
        panel.keyHandler = { [weak controller] event in controller?.handle(event) ?? false }
        panel.onHide = { [weak controller] in controller?.hidden() }
        controller.render = { [weak bar] state in bar?.render(state) }
        controller.hide = { [weak panel] in panel?.orderOut(nil) }
    }

    /// Repaints the bar in `palette`.
    func apply(_ palette: Palette) {
        bar.apply(palette)
    }

    /// Hides the bar when it is showing, otherwise shows it as an empty bar, centred near the top of the
    /// screen the pointer is on.
    func toggle() {
        guard !panel.isVisible else {
            panel.orderOut(nil)
            return
        }
        controller.shown()
        let screen = NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
        let area = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let top = area.maxY - area.height * Tokens.Size.barTopFraction
        panel.show(topLeft: NSPoint(x: area.midX - panel.frame.width / 2, y: top))
    }
}
