import Foundation

/// Links and paths: a typed `http(s)` URL, bare domain or absolute path gets one Open row.
///
/// `query` only parses text; it never touches the disk, the environment or the network. Opening happens only in
/// `execute`, which classifies the payload again and, for a path, resolves it to its real location first. Folders and
/// allowlisted document types open themselves; any other file opens its folder, so a typed path never starts a
/// program. Targets go to the shell as a file name or a URL, never as a command line.
public final class LinksFeature: Feature, @unchecked Sendable {
    /// Shown when a typed path cannot be resolved.
    static let missingMessage = "That path does not exist"

    private let opener: Opener
    private let home: String

    /// The feature for a user whose home folder is `home`.
    public init(opener: Opener, home: String) {
        self.opener = opener
        self.home = home
    }

    /// `links`.
    public let id = "links"
    /// Name on the Features page.
    public let title = "Links and paths"
    /// Version tag.
    public let versionTag = "v0.0.1"
    /// One line for the Features page.
    public let summary = "Typed links and paths get an Open row."
    /// On by default.
    public let defaultEnabled = true
    /// Plain text and Commands.
    public let modes: [SearchMode] = [.command]
    /// No options.
    public let settingsSchema = SettingsSchema()

    public func start(_ ctx: FeatureCtx) throws {}

    public func stop() {}

    public func query(_ input: Input) -> [Item] {
        guard let target = LinkClassifier.classify(input.text, home: home) else { return [] }
        // No disk access here: a name that does not look like a safe document is a folder, or a file whose folder
        // opens; either way a folder opens.
        let verb: String
        switch target {
        case .path(let path) where !LinkClassifier.isSafeDocument(path): verb = "Open folder"
        default: verb = "Open"
        }
        return [
            Item(
                id: "links:\(target.text)", kind: .command, title: "\(verb) \(target.text)",
                subtitle: target.kind == "url" ? "Link" : "Path", score: 1.0, source: "links", actions: [.primary],
                payload: .object(["target": .string(target.text), "type": .string(target.kind)]))
        ]
    }

    public func execute(_ item: Item, _ action: Action) async throws -> Outcome {
        guard action.kind == .primary else { throw FeatureError.other("unsupported action") }
        // Never trust the payload: classify it again and require the same type.
        guard let raw = item.payload.string("target"), let kind = item.payload.string("type"),
            let target = LinkClassifier.classify(raw, home: home), target.kind == kind
        else { throw FeatureError.other("not a link or path") }
        // User text (the URL or path) never goes into an error: errors reach the UI and the logs.
        switch target {
        case .url(let url):
            do {
                try opener.open(url: url)
            } catch {
                throw FeatureError.other("Could not open that link")
            }
        case .path(let path):
            guard let opened = await onBackground({ LinksFeature.resolve(path) }) else {
                throw FeatureError.other(LinksFeature.missingMessage)
            }
            do {
                try opener.open(path: opened)
            } catch {
                throw FeatureError.other("Could not open that path")
            }
        }
        return .hideLauncher
    }

    /// The path to open for `path`: its real location (links followed), the folder or document itself, or the
    /// folder holding any other file or package (an app). `nil` when it does not exist.
    static func resolve(_ path: String) -> String? {
        let real = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: real, isDirectory: &isFolder) else { return nil }
        let package = try? URL(fileURLWithPath: real).resourceValues(forKeys: [.isPackageKey]).isPackage
        // Fail closed: a folder whose package state cannot be read is treated as one.
        return LinkClassifier.openTarget(real, isDirectory: isFolder.boolValue, isPackage: package ?? true)
    }
}
