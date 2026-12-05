import AppKit
import FlickCore
import QuartzCore

/// A borderless panel that takes key input without activating the app, floats over every Space and hides
/// when it loses focus. The launcher bar and the tray menu are both built on it.
final class PopupPanel: NSPanel {
    /// Called for every key press while the panel is key; returns true when it used the key.
    var keyHandler: ((NSEvent) -> Bool)?

    convenience init(size: NSSize) {
        self.init(
            contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered, defer: false)
        isFloatingPanel = true
        level = .floating
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        animationBehavior = .none
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    /// Called after the panel left the screen, whatever hid it (Escape, losing focus, the hotkey).
    var onHide: (() -> Void)?

    override func orderOut(_ sender: Any?) {
        let wasVisible = isVisible
        super.orderOut(sender)
        if wasVisible {
            onHide?()
        }
    }

    override func resignKey() {
        super.resignKey()
        orderOut(nil)
    }

    override func keyDown(with event: NSEvent) {
        _ = keyHandler?(event)
    }

    override func cancelOperation(_ sender: Any?) {
        orderOut(nil)
    }

    /// Shows the panel with its top-left corner at `topLeft` (screen coordinates), sliding down from
    /// `showOffset` above and fading in over the press duration. Reduced motion shows it at once.
    func show(topLeft: NSPoint) {
        let rest = NSRect(x: topLeft.x, y: topLeft.y - frame.height, width: frame.width, height: frame.height)
        let duration = Tokens.Motion.duration(
            Tokens.Motion.press, reduceMotion: NSWorkspace.shared.accessibilityDisplayShouldReduceMotion)
        if duration > 0 {
            alphaValue = Tokens.Motion.showAlpha
            setFrame(rest.offsetBy(dx: 0, dy: Tokens.Motion.showOffset), display: false)
        } else {
            alphaValue = 1
            setFrame(rest, display: false)
        }
        orderFrontRegardless()
        makeKey()
        guard duration > 0 else { return }
        NSAnimationContext.runAnimationGroup { context in
            context.duration = duration
            context.timingFunction = CAMediaTimingFunction(controlPoints: 0.16, 1, 0.3, 1)
            animator().alphaValue = 1
            animator().setFrame(rest, display: true)
        }
    }
}
