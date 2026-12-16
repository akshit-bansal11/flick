import Foundation

/// One card of the tour.
public struct TourStep: Equatable, Sendable {
    /// Stable id.
    public let id: String
    /// Card title.
    public let title: String
    /// What to try.
    public let body: String
    /// Key caps shown on the card.
    public let keys: [String]
}

/// The tour (`apps/desktop/src/tour/steps.ts`, `docs/features/tutorial.md`) in Mac words. On the Mac it is a
/// keyboard-driven card deck beside the real bar: Right or Page Down goes on, Left or Page Up goes back, Esc ends
/// it. Finishing or ending it marks it done, as Windows does.
public enum Tour {
    /// The keys of shortcut `id`, as the shortcut sheet lists them.
    static func keys(_ id: String) -> String {
        Shortcuts.table.first { $0.id == id }?.keys ?? ""
    }

    /// A config hotkey in Mac key names: `Alt+Space` reads `Option+Space`, Super reads Cmd.
    public static func macKeys(_ accelerator: String) -> String {
        guard let canonical = Hotkeys.normalize(accelerator) else { return accelerator }
        let names = ["Alt": "Option", "Super": "Cmd"]
        return canonical.split(separator: "+").map { part in
            let text = String(part)
            return names[text] ?? (text.count > 1 ? text.capitalized : text)
        }.joined(separator: "+")
    }

    /// The steps, in order, with the user's own hotkeys.
    public static func steps(hotkey: String, explainHotkey: String) -> [TourStep] {
        let launcher = macKeys(hotkey)
        let explain = macKeys(explainHotkey)
        let (open, location) = (keys("open"), keys("location"))
        let snipKeys = [SnipFn.text, .shot, .colour, .record].map { macKeys($0.defaultHotkey) }
        let (textKey, shotKey, colourKey, recordKey) = (snipKeys[0], snipKeys[1], snipKeys[2], snipKeys[3])
        return [
            TourStep(
                id: "open", title: "Open the bar",
                body: "Press \(launcher) from anywhere on your Mac and the bar appears. Press it again to hide it.",
                keys: [launcher]),
            TourStep(
                id: "plain", title: "Type anything",
                body: "Type without a prefix to search apps and commands. An empty bar lists your recent picks. "
                    + "The last rows search files, the web or ask.",
                keys: []),
            TourStep(
                id: "find", title: "/ Open apps and files",
                body: "Find apps, files and folders. \(open) opens one, \(location) shows it in Finder.",
                keys: ["/", open, location]),
            TourStep(
                id: "commands", title: "> Commands",
                body: "Lock the Mac, end a process, free a port. Type lock, then press \(open) to run it.",
                keys: [">", open]),
            TourStep(
                id: "calc", title: "= Calc",
                body: "Math, units, currency and time zones. Type 5 km to mi, then press \(open) to copy the answer.",
                keys: ["=", open]),
            TourStep(
                id: "ask", title: "? Ask",
                body: "Ask your own AI. \(keys("model")) switches the model, \(keys("effort")) the effort, "
                    + "\(keys("ask")) asks. Ask stays off until you pick a provider in Settings.",
                keys: ["?", keys("model"), keys("effort"), keys("ask")]),
            TourStep(
                id: "explain", title: "Explain this",
                body: "Select text in any app, then press \(explain). You see the captured text before anything is "
                    + "sent. It needs Accessibility, which macOS asks for the first time.",
                keys: [explain]),
            TourStep(
                id: "snip", title: "Snip the screen",
                body: "Copy text (\(textKey)) reads text on screen, offline. Screenshot (\(shotKey)) copies and "
                    + "saves an image. Copy colour (\(colourKey)) copies a pixel's colour. Record (\(recordKey)) "
                    + "records the screen. The AI functions are optional and off. Change the keys in Settings > Snip.",
                keys: snipKeys),
            TourStep(
                id: "around", title: "Getting around",
                body: "\(keys("leave")) on an empty bar leaves a mode. \(keys("tabNext")) and \(keys("tabPrev")) "
                    + "switch mode tabs, \(keys("go:find")) jumps to Open. \(keys("sheet")) lists every shortcut and "
                    + "\(keys("back")) steps back: close, clear, hide.",
                keys: [keys("leave"), keys("go:find"), keys("sheet")]),
            TourStep(
                id: "themes", title: "Themes",
                body: "In the bar, > theme opens a quick pick and the bar restyles on the spot. "
                    + "Settings > Appearance has more.",
                keys: [">"]),
            TourStep(
                id: "done", title: "You are set",
                body: "Press \(launcher) any time and pick a prefix. Find this tour again in Settings > General.",
                keys: ["/", ">", "=", "?"]),
        ]
    }

    /// The step after `step`, or `nil` when `step` was the last (finish).
    public static func next(_ step: Int, count: Int) -> Int? {
        step + 1 < count ? step + 1 : nil
    }

    /// The step before `step`, never below the first.
    public static func previous(_ step: Int) -> Int {
        max(0, step - 1)
    }

    /// Finishing or ending the tour: it is done. Nothing else in `config` changes.
    public static func finish(_ config: inout Config) {
        config.general.tutorialDone = true
    }
}
