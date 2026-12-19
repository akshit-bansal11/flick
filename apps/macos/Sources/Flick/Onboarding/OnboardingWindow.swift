import AppKit
import FlickCore

/// Where the onboarding window is: a first-run screen or a tour step.
enum OnboardingStage: Equatable {
    case screen(FirstRunScreen)
    case tour(Int)
}

/// What the onboarding buttons do; the gallery passes no-ops.
struct OnboardingActions {
    var takeTour: () -> Void = {}
    var notNow: () -> Void = {}
    var toAsk: () -> Void = {}
    var next: () -> Void = {}
    var back: () -> Void = {}
    var endTour: () -> Void = {}
    var choose: (String) -> Void = { _ in }
    var probe: () -> Void = {}
    var finish: () -> Void = {}
    var toFolder: () -> Void = {}
    var chooseFolder: () -> Void = {}
}

/// What one stage shows, besides the stage itself.
struct OnboardingShown {
    var steps: [TourStep]
    /// Local servers that answered; `nil` while the probe runs.
    var found: [DetectedServer]?
    /// The picked provider id; empty for the skip.
    var chosen = ""
    /// The capture folder, as the folder step shows it.
    var folder = ""
    /// A refusal from switching a provider or setting the folder.
    var error: String?
}

/// Draws one onboarding stage (`firstrun/Welcome.tsx`, `Detect.tsx`, `tour/Tour.tsx`) as a centred card.
@MainActor
enum OnboardingView {
    static func build(
        _ stage: OnboardingStage, _ shown: OnboardingShown, palette: Palette, actions: OnboardingActions
    ) -> NSView {
        let kit = SettingsKit(palette: palette)
        let content: [NSView]
        switch stage {
        case .screen(.welcome): content = welcome(kit, actions)
        case .screen(.note): content = note(kit, actions)
        case .screen(.ask): content = ask(kit, shown, actions)
        case .screen(.folder): content = folder(kit, shown, actions)
        case .tour(let index): content = tour(kit, shown.steps, index, actions)
        }
        let root = FillView(fill: palette.bg)
        let card = kit.vstack(content, spacing: Tokens.Space.sp6)
        card.translatesAutoresizingMaskIntoConstraints = false
        root.addSubview(card)
        NSLayoutConstraint.activate([
            root.widthAnchor.constraint(equalToConstant: Tokens.Onboarding.windowWidth),
            root.heightAnchor.constraint(equalToConstant: Tokens.Onboarding.windowHeight),
            card.leadingAnchor.constraint(equalTo: root.leadingAnchor, constant: Tokens.Space.sp12),
            card.trailingAnchor.constraint(lessThanOrEqualTo: root.trailingAnchor, constant: -Tokens.Space.sp12),
            card.centerYAnchor.constraint(equalTo: root.centerYAnchor),
        ])
        return root
    }

    private static func title(_ kit: SettingsKit, _ text: String) -> NSTextField {
        kit.text(text, size: Tokens.Typography.title, weight: .semibold, wraps: true)
    }

    private static func welcome(_ kit: SettingsKit, _ actions: OnboardingActions) -> [NSView] {
        let chips = [Mode.find, .commands, .calc, .query].map { kit.mono("\($0.defaultPrefix) \($0.label)") }
        let tour = kit.button("Take the tour", kind: .primary, actions.takeTour)
        tour.keyEquivalent = "\r"
        return [
            title(kit, FirstRun.headline), kit.text(FirstRun.tagline, color: kit.palette.muted, wraps: true),
            kit.hstack(chips, spacing: Tokens.Space.sp6), kit.text(FirstRun.tourQuestion),
            kit.hstack([kit.button("Not now", actions.notNow), tour]),
        ]
    }

    private static func note(_ kit: SettingsKit, _ actions: OnboardingActions) -> [NSView] {
        let next = kit.button("Continue", kind: .primary, actions.toAsk)
        next.keyEquivalent = "\r"
        return [title(kit, FirstRun.note), next]
    }

    private static func ask(_ kit: SettingsKit, _ shown: OnboardingShown, _ actions: OnboardingActions) -> [NSView] {
        var views: [NSView] = [title(kit, FirstRun.askTitle)]
        if let found = shown.found {
            if found.isEmpty {
                views.append(kit.text(FirstRun.noneFound, color: kit.palette.muted, wraps: true))
            } else {
                // Picking a server switches that provider on; Ask itself stays off until Settings.
                for option in FirstRun.options(found) {
                    let pick = kit.button(option.label) { actions.choose(option.id) }
                    pick.setButtonType(.radio)
                    pick.state = option.id == shown.chosen ? .on : .off
                    views.append(kit.vstack([pick, kit.note(option.hint)]))
                }
            }
        } else {
            views.append(kit.note("Looking for local servers\u{2026}"))
        }
        if let error = shown.error {
            views.append(kit.error(error))
        }
        let next = kit.button("Next", kind: .primary, actions.toFolder)
        next.keyEquivalent = "\r"
        views.append(kit.hstack([kit.button("Check again", actions.probe), next]))
        return views
    }

    /// The capture folder: the default (or the chosen one), Choose, Skip and Finish. Skip keeps the default.
    private static func folder(
        _ kit: SettingsKit, _ shown: OnboardingShown, _ actions: OnboardingActions
    ) -> [NSView] {
        var views: [NSView] = [
            title(kit, FirstRun.folderTitle), kit.mono(shown.folder),
            kit.text(FirstRun.folderNote, color: kit.palette.muted, wraps: true),
        ]
        if let error = shown.error {
            views.append(kit.error(error))
        }
        let finish = kit.button("Finish", kind: .primary, actions.finish)
        finish.keyEquivalent = "\r"
        let choose = kit.button("Choose\u{2026}", actions.chooseFolder)
        views.append(kit.hstack([kit.button("Skip", actions.finish), choose, finish]))
        return views
    }

    private static func tour(
        _ kit: SettingsKit, _ steps: [TourStep], _ index: Int, _ actions: OnboardingActions
    ) -> [NSView] {
        guard steps.indices.contains(index) else { return [] }
        let step = steps[index]
        let last = Tour.next(index, count: steps.count) == nil
        let next = kit.button(last ? "Finish" : "Next", kind: .primary, actions.next)
        next.keyEquivalent = "\r"
        let end = kit.button("End tour", actions.endTour)
        end.keyEquivalent = "\u{1b}"
        var buttons: [NSView] = [end]
        if index > 0 {
            buttons.append(kit.button("Back", actions.back))
        }
        buttons.append(next)
        let counter = kit.note("Step \(index + 1) of \(steps.count). Right or Page Down goes on, Left goes back.")
        var views: [NSView] = [counter, title(kit, step.title), kit.text(step.body, wraps: true)]
        if !step.keys.isEmpty {
            views.append(kit.hstack(step.keys.map { kit.mono($0) }, spacing: Tokens.Space.sp6))
        }
        views.append(kit.hstack(buttons))
        return views
    }
}

/// The onboarding window: arrows and Page Up or Down step the tour. Outside the tour Esc and Cmd+W close it, as
/// Windows' Settings window does; closing does not mark the first run done, so it shows again at the next launch.
/// In the tour Esc reaches the End tour button first.
final class OnboardingPanel: NSWindow {
    var step: ((Int) -> Void)?

    override func keyDown(with event: NSEvent) {
        let flags = event.modifierFlags.intersection([.command, .control, .option, .shift])
        if (event.keyCode == 53 && flags.isEmpty) || (flags == .command && event.charactersIgnoringModifiers == "w") {
            close()
            return
        }
        switch event.keyCode {
        case 124, 121: step?(1)
        case 123, 116: step?(-1)
        default: super.keyDown(with: event)
        }
    }
}

/// Runs the first run (welcome, the optional tour, the Ask step, the capture folder) and the tour on its own from
/// Settings. Finishing the first run marks it done and opens the bar; it never turns Ask on.
@MainActor
final class OnboardingController {
    private let model: SettingsModel
    private var palette: Palette
    private let openBar: () -> Void
    private var window: OnboardingPanel?
    private var stage = OnboardingStage.screen(.welcome)
    private var shown = OnboardingShown(steps: [])
    /// Opened from Settings: the window closes when the tour ends.
    private var tourOnly = false

    init(model: SettingsModel, palette: Palette, openBar: @escaping () -> Void) {
        self.model = model
        self.palette = palette
        self.openBar = openBar
    }

    /// The first run, from the welcome.
    func showFirstRun() {
        tourOnly = false
        open(.screen(.welcome))
    }

    /// The tour alone (Settings > General > Take the tour).
    func showTour() {
        tourOnly = true
        open(.tour(0))
    }

    /// Redraws in a new palette.
    func apply(_ palette: Palette) {
        self.palette = palette
        render()
    }

    private func open(_ stage: OnboardingStage) {
        let general = model.config.current.general
        shown = OnboardingShown(steps: Tour.steps(hotkey: general.hotkey, explainHotkey: general.explainHotkey))
        self.stage = stage
        let window = self.window ?? makeWindow()
        self.window = window
        render()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    private func makeWindow() -> OnboardingPanel {
        let size = NSRect(x: 0, y: 0, width: Tokens.Onboarding.windowWidth, height: Tokens.Onboarding.windowHeight)
        let window = OnboardingPanel(
            contentRect: size, styleMask: [.titled, .closable], backing: .buffered, defer: false)
        window.title = "Welcome to \(Brand.displayName)"
        window.isReleasedWhenClosed = false
        window.center()
        window.step = { [weak self] delta in
            guard let self, case .tour = self.stage else { return }
            if delta > 0 {
                self.next()
            } else {
                self.back()
            }
        }
        return window
    }

    private func go(_ stage: OnboardingStage) {
        self.stage = stage
        if stage == .screen(.ask) {
            probe()
        }
        if stage == .screen(.folder) {
            shown.error = nil
            shown.folder = CaptureFolder.current(model.config.current).path
        }
        render()
    }

    /// Choose on the folder step: the picked folder is stored at once; a refusal shows on the step.
    private func chooseFolder() {
        guard let path = CaptureFolder.choose(starting: CaptureFolder.current(model.config.current)) else { return }
        model.setCaptureFolder(path)
        shown.error = model.errors["snip.folder"]
        shown.folder = CaptureFolder.current(model.config.current).path
        render()
    }

    private func next() {
        guard case .tour(let index) = stage else { return }
        if let following = Tour.next(index, count: shown.steps.count) {
            go(.tour(following))
        } else {
            endTour()
        }
    }

    private func back() {
        guard case .tour(let index) = stage else { return }
        go(.tour(Tour.previous(index)))
    }

    private func endTour() {
        model.finishTour()
        if tourOnly {
            window?.close()
        } else {
            go(.screen(.ask))
        }
    }

    private func probe() {
        shown.found = nil
        guard let detect = model.detect else {
            shown.found = []
            return
        }
        Task { [weak self] in
            let found = await detect()
            self?.shown.found = found
            self?.render()
        }
    }

    private func choose(_ id: String) {
        let switches = FirstRun.switches(chosen: id, previous: shown.chosen)
        model.switchProviders(switches, key: "firstrun.ask")
        shown.error = model.errors["firstrun.ask"]
        if shown.error == nil {
            shown.chosen = id
        }
        render()
    }

    private func finish() {
        model.completeFirstRun()
        window?.close()
        openBar()
    }

    private func render() {
        guard let window else { return }
        var actions = OnboardingActions()
        actions.takeTour = { [weak self] in self?.go(.tour(0)) }
        actions.notNow = { [weak self] in self?.go(.screen(.note)) }
        actions.toAsk = { [weak self] in self?.go(.screen(.ask)) }
        actions.next = { [weak self] in self?.next() }
        actions.back = { [weak self] in self?.back() }
        actions.endTour = { [weak self] in self?.endTour() }
        actions.choose = { [weak self] id in self?.choose(id) }
        actions.probe = { [weak self] in
            self?.probe()
            self?.render()
        }
        actions.finish = { [weak self] in self?.finish() }
        actions.toFolder = { [weak self] in self?.go(.screen(FirstRun.after(.ask) ?? .folder)) }
        actions.chooseFolder = { [weak self] in self?.chooseFolder() }
        window.backgroundColor = palette.bg
        window.contentView = OnboardingView.build(stage, shown, palette: palette, actions: actions)
    }
}
