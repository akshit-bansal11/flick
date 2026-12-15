import AppKit
import FlickCore

/// What a page builder gets: the kit in the current palette, the model, and the window dialogs open on.
@MainActor
struct PageContext {
    let kit: SettingsKit
    let model: SettingsModel
    /// The Settings window; `nil` offscreen, where no dialog can open.
    let window: NSWindow?

    var data: SettingsData { model.data }

    /// The failure line under row `key`, if there is one.
    func failure(_ key: String) -> [NSView] {
        model.errors[key].map { [kit.error($0)] } ?? []
    }

    /// A text box whose text survives a redraw: edits go to `model.drafts[key]`, starting from `value`.
    func draft(
        _ key: String, _ value: String, placeholder: String = "", mono: Bool = true, label: String
    ) -> EditField {
        let field = EditField(model.drafts[key] ?? value, placeholder: placeholder, mono: mono, label: label)
        let model = self.model
        field.onChange = { model.drafts[key] = $0 }
        return field
    }

    /// The text of draft `key`, else `value`.
    func text(_ key: String, _ value: String) -> String {
        model.drafts[key] ?? value
    }
}

/// The Settings window: Esc and Cmd+W close it, Ctrl+Tab and Ctrl+Shift+Tab step through the pages. A hotkey field
/// that is recording gets every key instead.
final class SettingsPanelWindow: NSWindow {
    var step: ((Int) -> Void)?

    override func sendEvent(_ event: NSEvent) {
        if event.type == .keyDown, (firstResponder as? HotkeyField)?.isRecording != true, handle(event) {
            return
        }
        super.sendEvent(event)
    }

    private func handle(_ event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection([.command, .control, .option, .shift])
        if event.keyCode == 53 && flags.isEmpty && attachedSheet == nil {
            close()
            return true
        }
        if flags == .command && event.charactersIgnoringModifiers == "w" {
            close()
            return true
        }
        if event.keyCode == 48 && flags.contains(.control) {
            step?(flags.contains(.shift) ? -1 : 1)
            return true
        }
        return false
    }
}

/// A sidebar item: icon and label, the current page on the selection colour with the accent pill at its left
/// edge, and a muted count or version after the label.
final class NavItem: NSButton {
    private let palette: Palette
    private let current: Bool
    private let handler: () -> Void

    init(_ page: SettingsPage, meta: String?, current: Bool, kit: SettingsKit, _ handler: @escaping () -> Void) {
        palette = kit.palette
        self.current = current
        self.handler = handler
        super.init(frame: .zero)
        isBordered = false
        alignment = .left
        imagePosition = .imageLeading
        let configuration = NSImage.SymbolConfiguration(pointSize: Tokens.Settings.navIcon, weight: .regular)
        image = NSImage(systemSymbolName: SettingsKit.symbol(page), accessibilityDescription: nil)?
            .withSymbolConfiguration(configuration)
        contentTintColor = current ? palette.text : palette.muted
        let title = NSMutableAttributedString(
            attributedString: Draw.attributed("  " + page.label, Fonts.prose(Tokens.Typography.body), palette.text))
        if let meta {
            title.append(Draw.attributed("  " + meta, Fonts.prose(Tokens.Typography.micro), palette.muted))
        }
        attributedTitle = title
        setAccessibilityLabel(page.label)
        setAccessibilitySelected(current)
        target = self
        action = #selector(fire)
        translatesAutoresizingMaskIntoConstraints = false
        heightAnchor.constraint(equalToConstant: Tokens.Size.row).isActive = true
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not used")
    }

    override func draw(_ dirtyRect: NSRect) {
        if current {
            Draw.fill(palette.sel, bounds, radius: Tokens.Radius.control)
            let pill = NSRect(
                x: 0, y: (bounds.height - Tokens.Settings.pillHeight) / 2, width: Tokens.Settings.pillWidth,
                height: Tokens.Settings.pillHeight)
            Draw.fill(palette.accent, pill, radius: Tokens.Settings.pillWidth / 2)
        }
        super.draw(dirtyRect)
    }

    @objc private func fire() {
        handler()
    }
}

/// Lays out the whole window for one page: the sidebar and the scrolling page.
@MainActor
enum SettingsRoot {
    /// The root view and its scroll view, for `page` drawn from `model` in `palette`.
    static func build(
        page: SettingsPage, model: SettingsModel, palette: Palette, window: NSWindow?,
        select: @escaping (SettingsPage) -> Void
    ) -> (root: NSView, scroll: NSScrollView) {
        let kit = SettingsKit(palette: palette)
        let context = PageContext(kit: kit, model: model, window: window)
        let root = FillView(fill: palette.bg)
        let nav = sidebar(page, context, select)
        let scroll = NSScrollView()
        scroll.translatesAutoresizingMaskIntoConstraints = false
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        let document = TopStack(views: [])
        document.orientation = .vertical
        document.alignment = .leading
        document.edgeInsets = NSEdgeInsets(
            top: Tokens.Space.sp11, left: Tokens.Space.sp11, bottom: Tokens.Space.sp11, right: Tokens.Space.sp11)
        document.spacing = Tokens.Space.sp11
        document.translatesAutoresizingMaskIntoConstraints = false
        // The width comes from the window only: content never pulls the document, the scroll view or the root.
        let slack = NSLayoutConstraint.Priority(1)
        document.setContentHuggingPriority(slack, for: .horizontal)
        scroll.setContentHuggingPriority(slack, for: .horizontal)
        // Fills the content column, up to the panel width (`.s-page`, max-width --l-panel-w).
        let width = document.widthAnchor.constraint(equalTo: scroll.contentView.widthAnchor)
        width.priority = .defaultHigh
        let inset = -2 * Tokens.Space.sp11
        for view in content(page, context) {
            document.addArrangedSubview(view)
            view.widthAnchor.constraint(equalTo: document.widthAnchor, constant: inset).isActive = true
        }
        scroll.documentView = document
        root.addSubview(nav)
        root.addSubview(scroll)
        NSLayoutConstraint.activate([
            nav.topAnchor.constraint(equalTo: root.topAnchor),
            nav.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            nav.leadingAnchor.constraint(equalTo: root.leadingAnchor),
            nav.widthAnchor.constraint(equalToConstant: Tokens.Settings.navWidth),
            scroll.topAnchor.constraint(equalTo: root.topAnchor),
            scroll.bottomAnchor.constraint(equalTo: root.bottomAnchor),
            scroll.leadingAnchor.constraint(equalTo: nav.trailingAnchor),
            scroll.trailingAnchor.constraint(equalTo: root.trailingAnchor),
            document.topAnchor.constraint(equalTo: scroll.contentView.topAnchor),
            document.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor),
            document.widthAnchor.constraint(lessThanOrEqualToConstant: Tokens.Size.panelWidth),
            width,
        ])
        return (root, scroll)
    }

    private static func content(_ page: SettingsPage, _ context: PageContext) -> [NSView] {
        switch page {
        case .general: return GeneralPage.build(context)
        case .appearance: return AppearancePage.build(context)
        case .prefixes: return PrefixesPage.build(context)
        case .snip: return SnipPage.build(context)
        case .providers: return ProvidersPage.build(context)
        case .models: return ModelsPage.build(context)
        case .engine: return DecisionPage.build(context)
        case .integrations: return IntegrationsPage.build(context)
        case .about: return AboutPage.build(context)
        }
    }

    /// The sidebar: the head, the items under their group captions, About pinned to the bottom.
    private static func sidebar(
        _ current: SettingsPage, _ context: PageContext, _ select: @escaping (SettingsPage) -> Void
    ) -> NSView {
        let kit = context.kit
        let panel = FillView(fill: kit.palette.panel)
        let rule = FillView(fill: kit.palette.line)
        let mark = FillView(fill: kit.palette.accent, radius: Tokens.Radius.key / 2)
        NSLayoutConstraint.activate([
            mark.widthAnchor.constraint(equalToConstant: Tokens.Settings.brandMark),
            mark.heightAnchor.constraint(equalToConstant: Tokens.Settings.brandMark),
        ])
        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = Tokens.Space.sp1
        stack.edgeInsets = NSEdgeInsets(
            top: Tokens.Space.sp9, left: Tokens.Space.sp6, bottom: Tokens.Space.sp9, right: Tokens.Space.sp6)
        stack.translatesAutoresizingMaskIntoConstraints = false
        let head = kit.hstack([mark, kit.text("Settings", weight: .semibold)])
        stack.addView(head, in: .top)
        stack.setCustomSpacing(Tokens.Space.sp4, after: head)
        var group: String?
        var last: NSView = head
        for page in SettingsPage.allCases {
            if let caption = page.group, caption != group {
                let label = kit.text(
                    caption, size: Tokens.Typography.caption, weight: .semibold, color: kit.palette.muted)
                stack.addView(label, in: .top)
                stack.setCustomSpacing(Tokens.Space.sp4, after: last)
                stack.setCustomSpacing(Tokens.Space.sp4, after: label)
            }
            group = page.group
            let item = NavItem(page, meta: meta(page, context), current: page == current, kit: kit) { select(page) }
            stack.addView(item, in: page == .about ? .bottom : .top)
            last = item
            item.widthAnchor.constraint(
                equalTo: stack.widthAnchor, constant: -2 * Tokens.Space.sp6
            ).isActive = true
        }
        panel.addSubview(stack)
        panel.addSubview(rule)
        NSLayoutConstraint.activate([
            stack.topAnchor.constraint(equalTo: panel.topAnchor),
            stack.bottomAnchor.constraint(equalTo: panel.bottomAnchor),
            stack.leadingAnchor.constraint(equalTo: panel.leadingAnchor),
            stack.trailingAnchor.constraint(equalTo: panel.trailingAnchor),
            rule.topAnchor.constraint(equalTo: panel.topAnchor),
            rule.bottomAnchor.constraint(equalTo: panel.bottomAnchor),
            rule.trailingAnchor.constraint(equalTo: panel.trailingAnchor),
            rule.widthAnchor.constraint(equalToConstant: Tokens.Size.hairline),
        ])
        return panel
    }

    /// "n/m on" after Prefixes, the version after About.
    private static func meta(_ page: SettingsPage, _ context: PageContext) -> String? {
        switch page {
        case .prefixes:
            let shown = PrefixGroups.layout(context.data.features).flatMap { $0.features }
            return shown.isEmpty ? nil : "\(shown.filter(\.enabled).count)/\(shown.count) on"
        case .about: return "v\(context.model.version)"
        default: return nil
        }
    }
}

/// Owns the Settings window: shows it at a section, redraws the page when the model changes, keeps the scroll
/// position across redraws of the same page.
@MainActor
final class SettingsWindowController {
    private let model: SettingsModel
    private var palette: Palette
    private var page = SettingsPage.general
    private var window: SettingsPanelWindow?
    private var scroll: NSScrollView?
    private var drawn: SettingsPage?

    init(model: SettingsModel, palette: Palette) {
        self.model = model
        self.palette = palette
        model.changed = { [weak self] in self?.render() }
    }

    /// Opens the window (creating it on first use) at `section`, or at the current page when it names none.
    func show(section: String?) {
        page = SettingsPage.resolve(section, current: page)
        let window = self.window ?? makeWindow()
        self.window = window
        render()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        model.reload()
    }

    /// Redraws in a new palette.
    func apply(_ palette: Palette) {
        self.palette = palette
        render()
    }

    private func makeWindow() -> SettingsPanelWindow {
        let window = SettingsPanelWindow(
            contentRect: NSRect(x: 0, y: 0, width: Tokens.Settings.windowWidth, height: Tokens.Settings.windowHeight),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "\(Brand.displayName) Settings"
        window.minSize = NSSize(width: Tokens.Settings.minWidth, height: Tokens.Settings.minHeight)
        window.isReleasedWhenClosed = false
        window.center()
        window.step = { [weak self] delta in
            guard let self else { return }
            self.select(self.page.step(delta))
        }
        return window
    }

    private func select(_ next: SettingsPage) {
        page = next
        render()
    }

    private func render() {
        guard let window else { return }
        let kept = drawn == page ? scroll?.contentView.bounds.origin : nil
        let built = SettingsRoot.build(page: page, model: model, palette: palette, window: window) { [weak self] in
            self?.select($0)
        }
        window.backgroundColor = palette.bg
        window.contentView = built.root
        scroll = built.scroll
        drawn = page
        if let kept {
            built.root.layoutSubtreeIfNeeded()
            built.scroll.contentView.scroll(to: kept)
            built.scroll.reflectScrolledClipView(built.scroll.contentView)
        }
    }
}
