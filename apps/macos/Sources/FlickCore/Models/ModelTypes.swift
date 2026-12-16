import Foundation

/// What one model can do and costs (`ModelCaps` in `crates/launcher-core/src/models.rs`). A `nil` price is unknown and
/// ranks last.
public struct ModelCaps: Equatable, Sendable {
    /// Effort levels the model accepts, low to max; empty when none.
    public var efforts: [String]
    /// Accepts image input.
    public var image: Bool
    /// Accepts video input.
    public var video: Bool
    /// USD per 1M input tokens.
    public var priceIn: Double?
    /// USD per 1M output tokens.
    public var priceOut: Double?

    /// Capabilities with these values; no argument means text only, price unknown.
    public init(
        efforts: [String] = [], image: Bool = false, video: Bool = false, priceIn: Double? = nil,
        priceOut: Double? = nil
    ) {
        self.efforts = efforts
        self.image = image
        self.video = video
        self.priceIn = priceIn
        self.priceOut = priceOut
    }

    /// The rank key: input plus output price; `nil` when either is unknown.
    public var rank: Double? {
        guard let input = priceIn, let output = priceOut else { return nil }
        return input + output
    }
}

/// One model id with its capabilities.
public struct ModelRecord: Equatable, Sendable {
    /// The id as the provider names it.
    public var id: String
    /// What it can do.
    public var caps: ModelCaps

    /// A record with these values.
    public init(id: String, caps: ModelCaps = ModelCaps()) {
        self.id = id
        self.caps = caps
    }
}

/// What a model is picked for (`Role` in `models.rs`).
public enum ModelRole: String, CaseIterable, Sendable {
    /// The Ask prefix.
    case ask
    /// The Translate prefix.
    case translate
    /// Snip text to AI.
    case snipText = "snip_text"
    /// Snip screenshot to AI.
    case snipImage = "snip_image"
    /// Snip recording to AI.
    case snipVideo = "snip_video"

    /// The role named `name` in config and vectors; `nil` when there is none.
    public static func parse(_ name: String) -> ModelRole? {
        ModelRole(rawValue: name)
    }
}

/// The input a role needs beyond text.
enum ModelNeeds {
    case none
    case image
    case video
}

extension ModelRole {
    var needs: ModelNeeds {
        switch self {
        case .snipImage: return .image
        case .snipVideo: return .video
        default: return .none
        }
    }
}

/// `[models]`: explicit `<provider>/<model>` picks. Absent means the cheapest capable model. Ask keeps its pick in
/// `modes.query.thinking_mode`.
public struct ModelPicks: Equatable, Sendable {
    /// The Translate prefix.
    public var translate: String?
    /// Snip text to AI.
    public var snipText: String?
    /// Snip screenshot to AI.
    public var snipImage: String?
    /// Snip recording to AI.
    public var snipVideo: String?

    /// No picks.
    public init() {}

    init(_ r: TableReader) throws {
        translate = try r.optionalString("translate")
        snipText = try r.optionalString("snip_text")
        snipImage = try r.optionalString("snip_image")
        snipVideo = try r.optionalString("snip_video")
    }

    /// True when no role has a pick.
    public var isEmpty: Bool { self == ModelPicks() }

    func apply(to t: inout TomlTable) {
        t.put("translate", optional: translate)
        t.put("snip_text", optional: snipText)
        t.put("snip_image", optional: snipImage)
        t.put("snip_video", optional: snipVideo)
    }
}

/// One model read from a provider's list (`ModelInfo` in `crates/providers/src/types.rs`). `nil` means the API said
/// nothing; the catalog and the defaults fill it (`ModelCatalog.merge`).
public struct ModelInfo: Equatable, Sendable {
    /// The id as the API names it.
    public var id: String
    /// Effort levels the model accepts, low to max; an empty list means none.
    public var efforts: [String]?
    /// Accepts image input.
    public var image: Bool?
    /// Accepts video input.
    public var video: Bool?
    /// USD per 1M input tokens.
    public var priceIn: Double?
    /// USD per 1M output tokens.
    public var priceOut: Double?

    /// A model that says only its id unless given more.
    public init(
        id: String, efforts: [String]? = nil, image: Bool? = nil, video: Bool? = nil, priceIn: Double? = nil,
        priceOut: Double? = nil
    ) {
        self.id = id
        self.efforts = efforts
        self.image = image
        self.video = video
        self.priceIn = priceIn
        self.priceOut = priceOut
    }
}
