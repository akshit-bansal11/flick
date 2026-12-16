import Foundation

/// One choice on the first run's Ask step: a local server that answered, or the skip.
public struct FirstRunOption: Equatable, Sendable {
    /// Provider preset id; empty for the skip.
    public let id: String
    /// What the row says.
    public let label: String
    /// The muted line under it.
    public let hint: String
}

/// The screens of the first run (`apps/desktop/src/firstrun/FirstRun.tsx`): the welcome with the tour question, the
/// note shown after "Not now", the Ask step, then the capture folder (the Mac has no installer page to ask it).
public enum FirstRunScreen: Equatable, Sendable {
    /// Logo, the prefixes, "Take a 2-minute interactive tour?".
    case welcome
    /// "No problem. You can take the tour any time from Settings > General > Take the tour."
    case note
    /// "How should Ask answer?": the local servers that answered.
    case ask
    /// "Where should screenshots and recordings go?": the default, Choose and Skip.
    case folder
}

/// The first-run decisions, pure so they are tested. The flow only offers: choosing a server switches that
/// provider on, and finishing marks the first run done. Ask itself (`modes.query.enabled`) is never touched.
public enum FirstRun {
    /// The welcome line.
    public static let headline = "\(Brand.displayName) to anything."
    /// Under the headline.
    public static let tagline = "Apps, files, answers and the text on your screen, one keystroke away."
    /// The tour question.
    public static let tourQuestion = "Take a 2-minute interactive tour?"
    /// After "Not now".
    public static let note = "No problem. You can take the tour any time from Settings > General > Take the tour."
    /// The Ask step's title.
    public static let askTitle = "How should Ask answer?"
    /// When no local server answered.
    public static let noneFound =
        "No local server found. Commands, apps and files work without one. You can connect a model later in "
        + "Settings."

    /// The capture folder step's title.
    public static let folderTitle = "Where should screenshots and recordings go?"
    /// Under it.
    public static let folderNote = "You can change it any time in Settings > Snip."

    /// The screen after `screen` when its main button is pressed: the welcome's tour and the note's Continue lead
    /// to Ask, Ask's Next to the folder, and the folder's Finish or Skip ends the first run (`nil`).
    public static func after(_ screen: FirstRunScreen) -> FirstRunScreen? {
        switch screen {
        case .welcome, .note: return .ask
        case .ask: return .folder
        case .folder: return nil
        }
    }

    /// Whether the first run still has to be shown.
    public static func shouldShow(_ config: Config) -> Bool {
        !config.general.firstRunDone
    }

    /// The Ask step's rows: each server that answered, then "Skip, keep Ask off".
    public static func options(_ found: [DetectedServer]) -> [FirstRunOption] {
        let servers = found.map { server in
            let title = ProviderPresets.all.first { $0.id == server.presetId }?.title ?? server.presetId
            let hint = server.models.isEmpty ? "No models listed" : server.models.joined(separator: ", ")
            return FirstRunOption(id: server.presetId, label: title, hint: hint)
        }
        return servers + [FirstRunOption(id: "", label: "Skip, keep Ask off", hint: "Turn it on later in Settings")]
    }

    /// The provider switches that picking `chosen` after `previous` takes: the new one on first, then the old one
    /// off. Picking the skip only turns the old one off; picking the same one again does nothing.
    public static func switches(chosen: String, previous: String) -> [(id: String, enabled: Bool)] {
        guard chosen != previous else { return [] }
        var steps: [(id: String, enabled: Bool)] = []
        if !chosen.isEmpty {
            steps.append((id: chosen, enabled: true))
        }
        if !previous.isEmpty {
            steps.append((id: previous, enabled: false))
        }
        return steps
    }

    /// Finishing: the first run is done. Nothing else in `config` changes.
    public static func complete(_ config: inout Config) {
        config.general.firstRunDone = true
    }
}
