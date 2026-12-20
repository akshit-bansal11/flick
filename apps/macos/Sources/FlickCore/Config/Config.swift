import Foundation

/// Current config schema version.
public let configSchemaVersion: UInt32 = 1

/// What a document holds that the typed `Config` has no field for: Windows-only keys, keys from a newer
/// version, a hand-written comment's neighbours. It is kept so a write returns them, and it never takes part
/// in equality.
public struct PreservedKeys: Equatable, Sendable {
    /// The whole document as it was read.
    public var table = TomlTable()

    /// Nothing preserved.
    public init() {}

    /// Always equal: two configs are the same when their typed values are.
    public static func == (lhs: PreservedKeys, rhs: PreservedKeys) -> Bool {
        true
    }
}

/// The whole config file, the same schema as the Windows app (`crates/launcher-core/src/config.rs`): the same keys
/// and the same defaults. No secret is ever stored here.
public struct Config: Equatable, Sendable {
    /// Schema version of this file.
    public var schemaVersion = configSchemaVersion
    /// `[general]`
    public var general = General()
    /// `[appearance]`: the colour scheme and the two theme slots.
    public var appearance = Appearance()
    /// `[window]`
    public var window = WindowConfig()
    /// `[modes]`
    public var modes = Modes()
    /// `[providers]`: model providers, all disabled by default.
    public var providers = Providers()
    /// `[decision]`: decision engines, all disabled by default.
    public var decision = Decision()
    /// `[features.<id>]`: options keyed by feature id; each table has `enabled` plus options.
    public var features = defaultFeatures()
    /// `[integrations]`: third-party integrations, no secrets.
    public var integrations = Integrations()
    /// `[apps]`
    public var apps = AppsConfig()
    /// `[home]`: pinned items.
    public var home = HomeConfig()
    /// `[models]`: explicit model picks per role; the table is omitted while empty.
    public var models = ModelPicks()
    /// `[keys]`: Ask key overrides (`model`, `effort`, `tabPrev` to a chord); absent means the default. The Mac
    /// stores its own spelling (`Cmd`), so the map is not portable between operating systems.
    public var keys: [String: String] = [:]
    /// `[prefixes]`: mode id to the symbol that replaces its default (`PrefixRules`); only changes are stored, and the
    /// table is omitted while empty.
    public var prefixes: [String: String] = [:]
    /// Keys this version does not model, returned on write.
    public var preserved = PreservedKeys()

    /// The defaults.
    public init() {}

    /// Reads a parsed document. A missing key keeps its default; a key of the wrong type throws. Then the same
    /// load-time cleanup as Windows: invalid skip entries and pins dropped, the `custom` engine added to the
    /// order, the legacy `theme` keys moved into `appearance`.
    public init(_ document: TomlTable) throws {
        let r = TableReader(document)
        schemaVersion = try r.uint32("schema_version", schemaVersion)
        general = try General(r.section("general"))
        appearance = try Appearance(r.section("appearance"))
        window = try WindowConfig(r.section("window"))
        modes = try Modes(r.section("modes"))
        if r.has("providers") {
            providers = try Providers(r.section("providers"))
        }
        if r.has("decision") {
            decision = try Decision(r.section("decision"))
        }
        if r.has("features") {
            features = try Config.readFeatures(r.section("features"))
        }
        integrations = try Integrations(r.section("integrations"))
        apps = try AppsConfig(r.section("apps"))
        home = try HomeConfig(r.section("home"))
        models = try ModelPicks(r.section("models"))
        keys = try Config.readKeys(r.section("keys"))
        prefixes = PrefixRules.sanitize(try Config.readKeys(r.section("prefixes")))
        preserved.table = document
        cleanUp()
    }

    private static func readKeys(_ r: TableReader) throws -> [String: String] {
        var out: [String: String] = [:]
        for key in r.table.keys {
            out[key] = try r.string(key, "")
        }
        return out
    }

    /// The explicit pick of `role`; Ask keeps its pick in `[modes.query] thinking_mode`.
    public func pick(_ role: ModelRole) -> String? {
        switch role {
        case .ask: return modes.query.thinkingMode
        case .translate: return models.translate
        case .snipText: return models.snipText
        case .snipImage: return models.snipImage
        case .snipVideo: return models.snipVideo
        }
    }

    /// Sets or clears the explicit pick of `role`.
    public mutating func setPick(_ role: ModelRole, _ id: String?) {
        switch role {
        case .ask: modes.query.thinkingMode = id
        case .translate: models.translate = id
        case .snipText: models.snipText = id
        case .snipImage: models.snipImage = id
        case .snipVideo: models.snipVideo = id
        }
    }

    private static func readFeatures(_ r: TableReader) throws -> [String: TomlTable] {
        var out: [String: TomlTable] = [:]
        for id in r.table.keys {
            out[id] = try r.section(id).table
        }
        return out
    }

    private mutating func cleanUp() {
        apps.skip = SkipRules.sanitize(apps.skip)
        home.pins = Pins.sanitize(home.pins)
        // Configs written before the Custom engine existed lack it in the order.
        if !decision.order.contains("custom") {
            decision.order.append("custom")
        }
        // Old configs kept the colour scheme in `[general] theme`.
        if let theme = general.legacyTheme {
            general.legacyTheme = nil
            if colourSchemes.contains(theme) && appearance.scheme == "system" {
                appearance.scheme = theme
            }
        }
        appearance.migrateLegacy()
    }

    /// Every typed key as a table: what the Windows app would write for the same values. Unknown keys are not in
    /// it, so it is what `vectors/config.txt` lists.
    public func typedTable() -> TomlTable {
        overlay(on: TomlTable())
    }

    /// The document to write: the typed keys laid over the document that was read, so unknown keys and tables
    /// survive and the legacy `theme` keys, once consumed, are gone.
    public func document() -> TomlTable {
        overlay(on: preserved.table)
    }

    private func overlay(on base: TomlTable) -> TomlTable {
        var root = base
        root.put("schema_version", schemaVersion)
        root.edit("general") { general.apply(to: &$0) }
        root.edit("appearance") { appearance.apply(to: &$0) }
        root.edit("window") { window.apply(to: &$0) }
        root.edit("modes") { modes.apply(to: &$0) }
        root.edit("providers") { providers.apply(to: &$0) }
        root.edit("decision") { decision.apply(to: &$0) }
        root["features"] = .table(TomlTable(features.mapValues { .table($0) }))
        root.edit("integrations") { integrations.apply(to: &$0) }
        root.edit("apps") { apps.apply(to: &$0) }
        root.edit("home") { home.apply(to: &$0) }
        root.edit("models") { models.apply(to: &$0) }
        if root["models"]?.table?.isEmpty == true {
            root["models"] = nil
        }
        if keys.isEmpty {
            root["keys"] = nil
        } else {
            root["keys"] = .table(TomlTable(keys.mapValues { .string($0) }))
        }
        if prefixes.isEmpty {
            root["prefixes"] = nil
        } else {
            root["prefixes"] = .table(TomlTable(prefixes.mapValues { .string($0) }))
        }
        return root
    }

    /// The TOML text `save` writes.
    public func text() -> String {
        TomlWriter.write(document())
    }
}

/// A config that was read, and what to tell the user about it.
public struct ConfigLoad: Equatable, Sendable {
    /// The config in effect: the file's, or the defaults when the file could not be used.
    public var config: Config
    /// A line for the user when the file could not be used; `nil` when all is well.
    public var notice: String?
}

extension Config {
    /// Loads the config at `url`. Never throws and never loses the file: a missing file gives the defaults; an
    /// unreadable or invalid one is moved to `aside` (an older copy there is replaced), the defaults are used
    /// and a notice says so.
    public static func load(
        from url: URL, aside: URL? = nil, fileManager: FileManager = .default
    ) -> ConfigLoad {
        guard fileManager.fileExists(atPath: url.path) else {
            return ConfigLoad(config: Config(), notice: nil)
        }
        let text: String
        do {
            text = try String(contentsOf: url, encoding: .utf8)
        } catch {
            // Not UTF-8, or no permission: moved aside like an invalid file, so the next save cannot overwrite it.
            return setAside(url, aside, fileManager, why: "could not be read")
        }
        do {
            let config = try Config(TomlParser.parse(text))
            return ConfigLoad(config: config, notice: nil)
        } catch {
            return setAside(url, aside, fileManager, why: "is not valid (\(error))")
        }
    }

    /// Moves an unusable config to `aside` (default `<url>.bad`) and loads the defaults, with a notice saying `why`.
    private static func setAside(_ url: URL, _ aside: URL?, _ fileManager: FileManager, why: String) -> ConfigLoad {
        let destination = aside ?? url.appendingPathExtension("bad")
        let moved = quarantine(url, to: destination, fileManager: fileManager)
        let kept = moved ? "It was saved as \(destination.lastPathComponent)." : "It could not be moved aside."
        return ConfigLoad(config: Config(), notice: "\(url.lastPathComponent) \(why). \(kept) Defaults are in use.")
    }

    /// Writes the config atomically with mode 0600, unknown keys included.
    public func save(to url: URL, fileManager: FileManager = .default) throws {
        try AtomicFile.write(Data(text().utf8), to: url, fileManager: fileManager)
    }

    /// One queue for every background save, so saves land in the order they were asked for.
    private static let saves = DispatchQueue(label: "flick.config.save")

    /// Saves off the calling thread, after every save asked for before it, so an older config never lands after a
    /// newer one (two detached saves would race for the same temp file). `done` gets the error, if any.
    public func saveInOrder(to url: URL, done: @escaping @Sendable (Error?) -> Void) {
        let config = self
        Config.saves.async {
            do {
                try config.save(to: url)
                done(nil)
            } catch {
                done(error)
            }
        }
    }

    private static func quarantine(_ url: URL, to destination: URL, fileManager: FileManager) -> Bool {
        try? fileManager.removeItem(at: destination)
        do {
            try fileManager.moveItem(at: url, to: destination)
            return true
        } catch {
            return false
        }
    }
}
