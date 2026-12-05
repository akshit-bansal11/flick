import Foundation

/// What kind of thing an item is, as in `crates/launcher-core/src/types.rs`.
public enum ItemKind: String, CaseIterable, Sendable {
    /// Installed application.
    case app
    /// Built-in command.
    case command
    /// File.
    case file
    /// Folder.
    case folder
    /// Computed result.
    case result
    /// Running process.
    case process
    /// Media control.
    case media
    /// Capture target.
    case capture
    /// Disambiguation choice.
    case choice
    /// Open window.
    case window
    /// Text snippet.
    case snippet
    /// Clipboard history entry.
    case clip
    /// Emoji or symbol.
    case symbol
}

/// Reference to an icon.
public enum IconRef: Equatable, Sendable {
    /// Icon file on disk.
    case file(String)
    /// Inline data URL.
    case dataUrl(String)
    /// Named glyph.
    case glyph(String)
}

/// An action that can be run on an item. The Mac has no `admin` action in its menus, but the case stays so a
/// payload from shared code still decodes.
public enum ActionKind: Equatable, Sendable {
    /// Default action (Enter).
    case primary
    /// Run as administrator (Windows only).
    case admin
    /// Open the containing folder.
    case location
    /// Copy the path.
    case copyPath
    /// Copy the result text.
    case copyResult
    /// Kill a process.
    case kill
    /// Feature-defined action.
    case custom(String)
}

/// A result row.
public struct Item: Equatable, Sendable {
    /// Stable id.
    public var id: String
    /// Kind of item.
    public var kind: ItemKind
    /// Main line.
    public var title: String
    /// Secondary line.
    public var subtitle: String
    /// Optional icon.
    public var icon: IconRef?
    /// Ranking score, higher first.
    public var score: Float
    /// Feature id, or `apps` or `files`.
    public var source: String
    /// Actions offered; the first is primary.
    public var actions: [ActionKind]
    /// Feature-specific data.
    public var payload: JSONValue

    /// A row with these values.
    public init(
        id: String, kind: ItemKind, title: String, subtitle: String = "", icon: IconRef? = nil, score: Float = 0,
        source: String, actions: [ActionKind] = [], payload: JSONValue = .null
    ) {
        self.id = id
        self.kind = kind
        self.title = title
        self.subtitle = subtitle
        self.icon = icon
        self.score = score
        self.source = source
        self.actions = actions
        self.payload = payload
    }
}
