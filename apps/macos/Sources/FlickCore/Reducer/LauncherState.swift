import Foundation

/// How long the "Copied" confirmation stays up, in milliseconds.
public let copiedMs = 1200

/// Everything the launcher bar shows and remembers: a plain value, changed only by `reduce`. Ported from `State`
/// in `apps/desktop/src/launcher/reducer.ts`. Ask streaming, the translate result, snips, the theme quick pick and
/// the migration notice belong to the milestones that build those features and are added to this type then.
public struct LauncherState: Equatable, Sendable {
    /// Active mode; `nil` is the all tab (plain text, no prefix).
    public var mode: Mode?
    /// Live source ids reported when the bar is shown; `nil` until reported, then every prefix is offered.
    public var enabledSources: [String]?
    /// Title of the first web shortcut; `nil` when the web feature is off.
    public var webTitle: String?
    /// True from a search effect until its results arrive; the empty state waits for it.
    public var pending = false
    /// The text field.
    public var input = ""
    /// Sequence number of the latest search; results with another number are stale.
    public var seq = 0
    /// Token of the latest ask or translate request.
    public var requestToken = 0
    /// The rows shown.
    public var items: [Item] = []
    /// Recent picks for the blank all tab; kept across show and hide.
    public var home: [Item] = []
    /// Whether `home` has loaded once.
    public var homeReady = false
    /// Ids of pinned items; kept across show and hide.
    public var pins: [String] = []
    /// Index of the selected row.
    public var selected = 0
    /// The row waiting for a second Enter (restart, kill) and its token.
    public var pendingConfirm: PendingConfirm?
    /// True once an arrow key moved the selection; only then does forward Delete end a process or clip row.
    public var armed = false
    /// True while the shortcut sheet covers the body.
    public var sheet = false
    /// True for about 1.2 s after a copy.
    public var copied = false
    /// True for the same window after a copy that failed.
    public var copyFailed = false
    /// True while the bar is shown.
    public var visible = false
    /// One muted line under the bar, for example an action failure.
    public var notice: String?

    /// A confirm waiting for its second Enter.
    public struct PendingConfirm: Equatable, Sendable {
        /// Id of the row.
        public var commandId: String
        /// Token from the `needsConfirm` outcome.
        public var token: String
    }

    /// The state of a hidden bar.
    public init(enabledSources: [String]? = nil, webTitle: String? = nil) {
        self.enabledSources = enabledSources
        self.webTitle = webTitle
    }
}

/// What the shell tells the reducer.
public enum LauncherEvent: Equatable, Sendable {
    /// A key press.
    case key(KeyInput)
    /// A click on a row; `command` reveals it.
    case activate(index: Int, command: Bool)
    /// The text field changed.
    case text(String)
    /// Search results for sequence `seq`.
    case results(seq: Int, items: [Item])
    /// A search failed.
    case searchFailed(seq: Int)
    /// The result of `execute`.
    case outcome(commandId: String, Outcome)
    /// `execute` threw; `message` is shown.
    case actionFailed(message: String)
    /// A tab was clicked; `nil` is the all tab.
    case tab(Mode?)
    /// The blank tab's rows and the pinned ids.
    case homeLoaded(items: [Item], pins: [String])
    /// The live sources changed.
    case enabledSources(sources: [String], webTitle: String?)
    /// The clipboard write finished.
    case copyDone(ok: Bool)
    /// The "Copied" window ended.
    case copiedDone
    /// The bar was shown.
    case shown
    /// The bar was hidden.
    case hidden
}

/// What the shell must do after a reduce.
public enum LauncherEffect: Equatable, Sendable {
    /// Search for `text`.
    case search(seq: Int, mode: SearchMode, text: String, sources: [String], limit: Int?)
    /// Run the primary action of a row.
    case launch(itemId: String)
    /// A feature-defined action on a row: "close" a window, "delete" a clip.
    case act(itemId: String, action: String)
    /// Send the second Enter of a confirm.
    case confirm(commandId: String, token: String, kill: Bool)
    /// End a process row.
    case kill(itemId: String)
    /// Show a row in Finder.
    case reveal(itemId: String)
    /// Copy a row's path.
    case copyPath(itemId: String)
    /// Copy text.
    case copyText(String)
    /// Clear the "Copied" flag after a delay.
    case clearCopied(afterMs: Int)
    /// Send an Ask message.
    case ask(token: Int, text: String)
    /// Translate text.
    case translate(token: Int, text: String)
    /// Reload the blank tab's rows.
    case loadHome
    /// Pin or unpin a row.
    case togglePin(itemId: String)
    /// Open the first web shortcut with this text.
    case webSearch(text: String)
    /// Hide the bar.
    case hide
    /// Open Settings at a section.
    case openSettings(section: String)
}

/// A reduce: the next state and the effects to run.
public struct LauncherResult: Equatable, Sendable {
    /// Next state.
    public var state: LauncherState
    /// Effects, in order.
    public var effects: [LauncherEffect]
}
