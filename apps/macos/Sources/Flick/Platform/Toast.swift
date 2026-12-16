import AppKit
import FlickCore

/// One line drawn in a rounded card.
private final class ToastView: ThemedView {
    var line = ""

    override func draw(_ dirtyRect: NSRect) {
        let path = NSBezierPath(roundedRect: bounds, xRadius: Tokens.Radius.card, yRadius: Tokens.Radius.card)
        palette.panel.setFill()
        path.fill()
        palette.line.setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        let text = Draw.attributed(line, Fonts.prose(Tokens.Typography.body), palette.text)
        Draw.text(text, x: Tokens.Space.sp8, midY: bounds.midY, maxWidth: bounds.width - 2 * Tokens.Space.sp8)
    }
}

/// A small borderless card in the bottom-right corner of a display, for snips that run without the overlay (the
/// screen area): it says what happened, then hides itself. No notification permission, nothing new linked.
@MainActor
final class Toast {
    private let panel: NSPanel
    private let view: ToastView
    private var hiding: Task<Void, Never>?

    init(palette: Palette) {
        view = ToastView(palette: palette)
        panel = NSPanel(
            contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.level = .statusBar
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.contentView = view
    }

    /// Repaints in `palette`.
    func apply(_ palette: Palette) {
        view.palette = palette
    }

    /// Shows `line` on `screen` for `Tokens.Snip.toast` seconds (twice that for an error, which needs reading).
    func show(_ line: String, on screen: NSScreen, error: Bool = false) {
        let text = Draw.attributed(line, Fonts.prose(Tokens.Typography.body), view.palette.text)
        let width = min(Draw.width(text) + 2 * Tokens.Space.sp8, Tokens.Snip.cardWidth)
        let height = Tokens.Typography.bodyLine + 2 * Tokens.Space.sp5
        let area = screen.visibleFrame
        let margin = Tokens.Space.sp8
        let frame = NSRect(x: area.maxX - width - margin, y: area.minY + margin, width: width, height: height)
        view.line = line
        view.needsDisplay = true
        panel.setFrame(frame, display: true)
        panel.orderFrontRegardless()
        // The toast has no accessibility element, so VoiceOver is told directly.
        NSAccessibility.post(
            element: NSApp as Any, notification: .announcementRequested,
            userInfo: [.announcement: line, .priority: NSAccessibilityPriorityLevel.high.rawValue])
        hiding?.cancel()
        let seconds = Tokens.Snip.toast * (error ? 2 : 1)
        hiding = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled else { return }
            self?.panel.orderOut(nil)
        }
    }
}
