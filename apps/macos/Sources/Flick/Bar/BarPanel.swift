import AppKit
import FlickCore

/// The launcher window: built once and kept hidden, so the hotkey only has to show it.
final class BarPanel {
    private let panel: PopupPanel
    private let bar: BarView

    init(palette: Palette) {
        bar = BarView(palette: palette)
        panel = PopupPanel(size: BarView.size)
        panel.contentView = bar
        bar.wantsLayer = true
        bar.layer?.cornerRadius = Tokens.Radius.window
        bar.layer?.masksToBounds = true
        panel.keyHandler = { [weak self] event in self?.handle(event) ?? false }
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
        bar.reset()
        let screen = NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
        let area = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let top = area.maxY - area.height * Tokens.Size.barTopFraction
        panel.show(topLeft: NSPoint(x: area.midX - panel.frame.width / 2, y: top))
    }

    private func handle(_ event: NSEvent) -> Bool {
        switch event.keyCode {
        case 36, 76, 53:
            panel.orderOut(nil)
            return true
        default:
            return bar.handle(event)
        }
    }
}
