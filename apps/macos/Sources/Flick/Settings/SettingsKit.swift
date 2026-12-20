import AppKit
import FlickCore

/// A flipped view filled with one palette colour and an optional hairline border. It draws in `draw(_:)`, not with
/// layer properties, so the gallery's offscreen render shows it.
final class FillView: NSView {
    private let fill: NSColor
    private let border: NSColor?
    private let radius: CGFloat

    init(fill: NSColor, border: NSColor? = nil, radius: CGFloat = 0) {
        self.fill = fill
        self.border = border
        self.radius = radius
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override var isFlipped: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        let inset = border == nil ? 0 : Tokens.Size.hairline / 2
        let path = NSBezierPath(
            roundedRect: bounds.insetBy(dx: inset, dy: inset), xRadius: radius, yRadius: radius)
        fill.setFill()
        path.fill()
        if let border {
            border.setStroke()
            path.lineWidth = Tokens.Size.hairline
            path.stroke()
        }
    }
}

/// A vertical stack laid out from the top, for a scroll view's document.
final class TopStack: NSStackView {
    override var isFlipped: Bool { true }
}

/// A push button that runs a closure.
final class ActionButton: NSButton {
    /// How the button reads: neutral, the page's main action, or a destructive one.
    enum Kind {
        case plain, primary, danger
    }

    private let handler: () -> Void

    init(
        _ title: String, kind: Kind = .plain, palette: Palette, label: String? = nil, _ handler: @escaping () -> Void
    ) {
        self.handler = handler
        super.init(frame: .zero)
        bezelStyle = .rounded
        let colour: NSColor
        switch kind {
        case .plain: colour = palette.text
        case .primary:
            bezelColor = palette.accent
            colour = palette.onAccent
        case .danger: colour = palette.err
        }
        attributedTitle = Draw.attributed(title, Fonts.prose(Tokens.Typography.body, .medium), colour)
        target = self
        action = #selector(fire)
        if let label {
            setAccessibilityLabel(label)
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    @objc private func fire() {
        handler()
    }
}

/// A text box that reports every edit.
final class EditField: NSTextField, NSTextFieldDelegate {
    var onChange: ((String) -> Void)?
    /// Called with the text when editing ends: Enter, or the field losing focus.
    var onCommit: ((String) -> Void)?

    init(
        _ value: String, placeholder: String = "", mono: Bool, label: String,
        width: CGFloat = Tokens.Settings.fieldWidth
    ) {
        super.init(frame: .zero)
        stringValue = value
        placeholderString = placeholder
        font = mono ? Fonts.ui(Tokens.Typography.body) : Fonts.prose(Tokens.Typography.body)
        setAccessibilityLabel(label)
        delegate = self
        translatesAutoresizingMaskIntoConstraints = false
        widthAnchor.constraint(equalToConstant: width).isActive = true
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    func controlTextDidEndEditing(_ obj: Notification) {
        onCommit?(stringValue)
    }

    func controlTextDidChange(_ obj: Notification) {
        onChange?(stringValue)
    }

    /// Settings hold keys, hosts, paths and model ids: macOS must not correct or replace
    /// what is typed (smart quotes break a URL; a corrected model id stops matching).
    func controlTextDidBeginEditing(_ obj: Notification) {
        guard let editor = obj.userInfo?["NSFieldEditor"] as? NSTextView else { return }
        editor.isAutomaticSpellingCorrectionEnabled = false
        editor.isAutomaticTextReplacementEnabled = false
        editor.isAutomaticQuoteSubstitutionEnabled = false
        editor.isAutomaticDashSubstitutionEnabled = false
    }
}

/// A multi-line text box that disables macOS substitutions and reports every edit.
final class TextAreaField: NSScrollView, NSTextViewDelegate {
    private let textView = PlaceholderTextView(frame: .zero)
    var onChange: ((String) -> Void)?

    init(_ value: String, placeholder: String, label: String, palette: Palette, width: CGFloat? = nil) {
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        borderType = .bezelBorder
        hasVerticalScroller = true
        autohidesScrollers = true
        drawsBackground = true
        backgroundColor = palette.surface
        textView.placeholder = placeholder
        textView.placeholderColor = palette.muted
        textView.string = value
        textView.font = Fonts.prose(Tokens.Typography.body)
        textView.textColor = palette.text
        textView.insertionPointColor = palette.text
        textView.backgroundColor = palette.surface
        textView.isEditable = true
        textView.isSelectable = true
        textView.isRichText = false
        textView.isAutomaticSpellingCorrectionEnabled = false
        textView.isAutomaticTextReplacementEnabled = false
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.minSize = NSSize(width: 0, height: Tokens.Settings.controlHeight * 3)
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.autoresizingMask = [.width]
        textView.textContainer?.widthTracksTextView = true
        textView.textContainerInset = NSSize(width: Tokens.Space.sp3, height: Tokens.Space.sp3)
        textView.setAccessibilityLabel(label)
        textView.setAccessibilityPlaceholderValue(placeholder)
        textView.delegate = self
        documentView = textView
        heightAnchor.constraint(equalToConstant: Tokens.Settings.controlHeight * 3).isActive = true
        if let width {
            widthAnchor.constraint(equalToConstant: width).isActive = true
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    func textDidChange(_ notification: Notification) {
        onChange?(textView.string)
    }
}

/// An `NSTextView` that paints a muted placeholder while empty.
private final class PlaceholderTextView: NSTextView {
    var placeholder = ""
    var placeholderColor: NSColor = .secondaryLabelColor

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        guard string.isEmpty, !placeholder.isEmpty else { return }
        let font = self.font ?? Fonts.prose(Tokens.Typography.body)
        let inset = textContainerInset
        let pad = textContainer?.lineFragmentPadding ?? 0
        let origin = NSPoint(x: inset.width + pad, y: inset.height)
        let size = NSSize(width: max(0, bounds.width - 2 * origin.x), height: max(0, bounds.height - 2 * inset.height))
        Draw.attributed(placeholder, font, placeholderColor).draw(
            with: NSRect(origin: origin, size: size), options: [.usesLineFragmentOrigin, .usesFontLeading])
    }
}

/// A pop-up menu of fixed choices that runs a closure with the chosen value.
final class ChoiceButton: NSPopUpButton {
    private let values: [String]
    private let changed: (String) -> Void

    init(
        _ choices: [(value: String, label: String)], selected: String, label: String,
        _ changed: @escaping (String) -> Void
    ) {
        values = choices.map { $0.value }
        self.changed = changed
        super.init(frame: .zero, pullsDown: false)
        addItems(withTitles: choices.map { $0.label })
        if let at = values.firstIndex(of: selected) {
            selectItem(at: at)
        }
        font = Fonts.prose(Tokens.Typography.body)
        setAccessibilityLabel(label)
        target = self
        action = #selector(picked)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    @objc private func picked() {
        guard values.indices.contains(indexOfSelectedItem) else { return }
        changed(values[indexOfSelectedItem])
    }
}

/// The settings switch (PLAN-settings decision 9): a pill track in the accent colour when on, a knob, keyboard
/// Space, and a checkbox to assistive technology with the row's label as its name.
final class PillSwitch: NSControl {
    private let palette: Palette
    private let changed: (Bool) -> Void
    private(set) var isOn: Bool

    init(isOn: Bool, label: String, palette: Palette, enabled: Bool, _ changed: @escaping (Bool) -> Void) {
        self.isOn = isOn
        self.palette = palette
        self.changed = changed
        super.init(frame: .zero)
        isEnabled = enabled
        focusRingType = .exterior
        setAccessibilityLabel(label)
        translatesAutoresizingMaskIntoConstraints = false
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override var intrinsicContentSize: NSSize {
        NSSize(width: Tokens.Settings.switchWidth, height: Tokens.Settings.switchHeight)
    }

    override var acceptsFirstResponder: Bool { isEnabled }

    override func mouseDown(with event: NSEvent) {
        toggle()
    }

    override func keyDown(with event: NSEvent) {
        if event.charactersIgnoringModifiers == " " {
            toggle()
        } else {
            super.keyDown(with: event)
        }
    }

    override func draw(_ dirtyRect: NSRect) {
        let height = Tokens.Settings.switchHeight
        let track = NSRect(x: 0, y: 0, width: Tokens.Settings.switchWidth, height: height)
            .insetBy(dx: Tokens.Size.hairline / 2, dy: Tokens.Size.hairline / 2)
        let path = NSBezierPath(roundedRect: track, xRadius: track.height / 2, yRadius: track.height / 2)
        let alpha: CGFloat = isEnabled ? 1 : 0.5
        (isOn ? palette.accent : palette.surface).withAlphaComponent(alpha).setFill()
        path.fill()
        (isOn ? palette.accent : palette.line).withAlphaComponent(alpha).setStroke()
        path.lineWidth = Tokens.Size.hairline
        path.stroke()
        let knob = Tokens.Settings.switchKnob
        let gap = (height - knob) / 2
        let x = isOn ? Tokens.Settings.switchWidth - gap - knob : gap
        (isOn ? palette.onAccent : palette.muted).withAlphaComponent(alpha).setFill()
        NSBezierPath(ovalIn: NSRect(x: x, y: gap, width: knob, height: knob)).fill()
    }

    override func drawFocusRingMask() {
        let height = Tokens.Settings.switchHeight
        NSBezierPath(roundedRect: bounds, xRadius: height / 2, yRadius: height / 2).fill()
    }

    override var focusRingMaskBounds: NSRect { bounds }

    override func isAccessibilityElement() -> Bool { true }

    override func accessibilityRole() -> NSAccessibility.Role? { .checkBox }

    override func accessibilityValue() -> Any? { NSNumber(value: isOn) }

    override func accessibilityPerformPress() -> Bool {
        toggle()
        return isEnabled
    }

    private func toggle() {
        guard isEnabled else { return }
        isOn.toggle()
        needsDisplay = true
        changed(isOn)
    }
}

/// Builds the Settings window's parts in the palette (PLAN-settings decisions 6 to 12): page header, titled
/// sections holding one card of rows, rows with the label and description on the left and the controls on the right.
@MainActor
struct SettingsKit {
    let palette: Palette

    /// One line of text, or a wrapping one capped at the description width.
    func text(
        _ string: String, size: CGFloat = Tokens.Typography.body, weight: NSFont.Weight = .regular,
        color: NSColor? = nil, mono: Bool = false, wraps: Bool = false
    ) -> NSTextField {
        let field = wraps ? NSTextField(wrappingLabelWithString: string) : NSTextField(labelWithString: string)
        field.font = mono ? Fonts.ui(size, weight) : Fonts.prose(size, weight)
        field.textColor = color ?? palette.text
        if wraps {
            // Capped by a constraint, not `preferredMaxLayoutWidth`, so it wraps at whatever width the column gets.
            field.widthAnchor.constraint(lessThanOrEqualToConstant: Tokens.Settings.textWidth).isActive = true
            // Grow toward the cap when the column has room; a wrapping label alone shrinks to its longest word.
            let preferred = field.widthAnchor.constraint(equalToConstant: Tokens.Settings.textWidth)
            preferred.priority = .defaultLow + 1
            preferred.isActive = true
            field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            field.setContentHuggingPriority(.defaultLow, for: .horizontal)
        } else {
            field.lineBreakMode = .byTruncatingMiddle
        }
        return field
    }

    /// A literal value (hotkey, path, URL, model id) in the monospace face.
    func mono(_ string: String) -> NSTextField {
        text(string, color: palette.muted, mono: true)
    }

    /// Muted text, such as "Not set" or "None".
    func muted(_ string: String) -> NSTextField {
        text(string, color: palette.muted)
    }

    /// A specific failure line in the error colour, read out as an alert.
    func error(_ string: String) -> NSTextField {
        let line = text(string, size: Tokens.Typography.caption, color: palette.err, wraps: true)
        line.setAccessibilityLabel("Error: \(string)")
        return line
    }

    /// A status line (a result, "History cleared.").
    func note(_ string: String) -> NSTextField {
        text(string, size: Tokens.Typography.caption, color: palette.muted, wraps: true)
    }

    func button(
        _ title: String, kind: ActionButton.Kind = .plain, label: String? = nil, _ action: @escaping () -> Void
    ) -> ActionButton {
        ActionButton(title, kind: kind, palette: palette, label: label, action)
    }

    /// A switch with its muted On or Off caption before it.
    func toggle(_ on: Bool, label: String, enabled: Bool = true, _ changed: @escaping (Bool) -> Void) -> NSView {
        let caption = text(on ? "On" : "Off", size: Tokens.Typography.caption, color: palette.muted)
        let control = PillSwitch(isOn: on, label: label, palette: palette, enabled: enabled, changed)
        return hstack([caption, control])
    }

    func hstack(_ views: [NSView], spacing: CGFloat = Tokens.Space.sp4) -> NSStackView {
        let stack = NSStackView(views: views)
        stack.orientation = .horizontal
        stack.alignment = .centerY
        stack.spacing = spacing
        return stack
    }

    func vstack(_ views: [NSView], spacing: CGFloat = Tokens.Space.sp2) -> NSStackView {
        let stack = NSStackView(views: views)
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = spacing
        return stack
    }

    /// An SF Symbol tinted for the sidebar or the header tile; nothing when the system lacks the symbol.
    func icon(_ page: SettingsPage, size: CGFloat, color: NSColor) -> NSImageView? {
        let configuration = NSImage.SymbolConfiguration(pointSize: size, weight: .regular)
        guard
            let image = NSImage(systemSymbolName: SettingsKit.symbol(page), accessibilityDescription: nil)?
                .withSymbolConfiguration(configuration)
        else { return nil }
        let view = NSImageView(image: image)
        view.contentTintColor = color
        view.setAccessibilityElement(false)
        return view
    }

    /// The symbol drawn for each page (PLAN-settings decision 5's shapes).
    static func symbol(_ page: SettingsPage) -> String {
        switch page {
        case .general: return "slider.horizontal.3"
        case .appearance: return "circle.lefthalf.filled"
        case .prefixes: return "slash.circle"
        case .snip: return "crop"
        case .providers: return "sparkle"
        case .models: return "list.bullet.rectangle"
        case .engine: return "point.3.connected.trianglepath.dotted"
        case .integrations: return "powerplug"
        case .about: return "info.circle"
        }
    }

    /// The page header: the icon tile, the title and one line under it.
    func header(_ page: SettingsPage, title: String, summary: String?) -> NSView {
        let tile = FillView(fill: palette.sel, radius: Tokens.Radius.card)
        NSLayoutConstraint.activate([
            tile.widthAnchor.constraint(equalToConstant: Tokens.Settings.iconTile),
            tile.heightAnchor.constraint(equalToConstant: Tokens.Settings.iconTile),
        ])
        if let glyph = icon(page, size: Tokens.Settings.tileIcon, color: palette.accentText) {
            glyph.translatesAutoresizingMaskIntoConstraints = false
            tile.addSubview(glyph)
            NSLayoutConstraint.activate([
                glyph.centerXAnchor.constraint(equalTo: tile.centerXAnchor),
                glyph.centerYAnchor.constraint(equalTo: tile.centerYAnchor),
            ])
        }
        var lines: [NSView] = [text(title, size: Tokens.Typography.title, weight: .semibold)]
        if let summary {
            lines.append(text(summary, color: palette.muted, wraps: true))
        }
        let stack = hstack([tile, vstack(lines)], spacing: Tokens.Space.sp6)
        stack.alignment = .top
        return stack
    }

    /// A titled section: the heading, an optional caption, then one card holding `rows` split by hairlines.
    func section(_ title: String, summary: String? = nil, rows: [NSView]) -> NSView {
        var parts: [NSView] = [text(title, weight: .semibold)]
        if let summary {
            parts.append(text(summary, size: Tokens.Typography.caption, color: palette.muted, wraps: true))
        }
        let card = FillView(fill: palette.panel, border: palette.line, radius: Tokens.Radius.card)
        let inner = vstack([], spacing: 0)
        for (index, row) in rows.enumerated() {
            if index > 0 {
                let rule = FillView(fill: palette.line)
                rule.heightAnchor.constraint(equalToConstant: Tokens.Size.hairline).isActive = true
                inner.addArrangedSubview(rule)
            }
            inner.addArrangedSubview(row)
        }
        stretch(inner)
        inner.translatesAutoresizingMaskIntoConstraints = false
        card.addSubview(inner)
        NSLayoutConstraint.activate([
            inner.topAnchor.constraint(equalTo: card.topAnchor),
            inner.bottomAnchor.constraint(equalTo: card.bottomAnchor),
            inner.leadingAnchor.constraint(equalTo: card.leadingAnchor),
            inner.trailingAnchor.constraint(equalTo: card.trailingAnchor),
        ])
        parts.append(card)
        let stack = vstack(parts, spacing: Tokens.Space.sp4)
        stretch(stack)
        return stack
    }

    /// Stretches every arranged view of a vertical stack across it, inside its insets. Text only stays inside it: a
    /// wrapping caption is capped at the description width, and pinning it would cap the whole stack.
    func stretch(_ stack: NSStackView) {
        let inset = stack.edgeInsets.left + stack.edgeInsets.right
        for view in stack.arrangedSubviews {
            if view is NSTextField {
                view.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor, constant: -inset).isActive = true
            } else {
                view.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -inset).isActive = true
            }
        }
    }

    /// One row: the label over its description on the left, `value` then `controls` on the right, and `body`
    /// full width underneath.
    func row(
        _ label: String, summary: String? = nil, value: NSView? = nil, controls: [NSView] = [], body: [NSView] = []
    ) -> NSView {
        var left: [NSView] = [text(label, weight: .medium)]
        if let summary, !summary.isEmpty {
            left.append(text(summary, size: Tokens.Typography.caption, color: palette.muted, wraps: true))
        }
        let leftStack = vstack(left)
        // Below the stack's own hugging, so the left column takes the spare width and the controls end flush.
        leftStack.setContentHuggingPriority(.defaultLow - 1, for: .horizontal)
        leftStack.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        let right = hstack((value.map { [$0] } ?? []) + controls)
        right.setContentHuggingPriority(.required, for: .horizontal)
        right.setContentCompressionResistancePriority(.required, for: .horizontal)
        // No size of its own and the lowest hugging: the stack stretches it, so the controls end flush.
        let gap = NSView()
        gap.setContentHuggingPriority(NSLayoutConstraint.Priority(1), for: .horizontal)
        gap.setContentCompressionResistancePriority(NSLayoutConstraint.Priority(1), for: .horizontal)
        let top = hstack([leftStack, gap, right], spacing: Tokens.Space.sp8)
        top.distribution = .fill
        let stack = vstack([top] + body, spacing: Tokens.Space.sp4)
        stack.edgeInsets = NSEdgeInsets(
            top: Tokens.Space.sp7, left: Tokens.Space.sp9, bottom: Tokens.Space.sp7, right: Tokens.Space.sp9)
        stretch(stack)
        return stack
    }
}
