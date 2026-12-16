import Foundation

/// One section of Settings > Snip: a function, its words and the option keys it owns (`snipGroups.ts`).
public struct SnipGroup: Equatable, Sendable {
    /// The function; its id is also the prefix of its keys.
    public let fn: SnipFn
    /// The section's title.
    public let title: String
    /// The line under the title.
    public let description: String
    /// Its option keys: the switch, the hotkey, then its other fields in display order.
    public let keys: [String]
}

/// The Snip page's sections, in order, and how one change is saved. Later cards add the AI functions, one entry each.
public enum SnipGroups {
    /// The sections this app has.
    public static let all = [
        SnipGroup(
            fn: .text, title: "Copy text",
            description: "Reads the text in an area or a window and copies it. Works offline.",
            keys: ["text_enabled", "text_hotkey"]),
        SnipGroup(
            fn: .shot, title: "Screenshot",
            description: "Copies an area, a window or the screen and saves it to the capture folder.",
            keys: ["shot_enabled", "shot_hotkey", "shot_area", "shot_format", "shot_quality"]),
        SnipGroup(
            fn: .colour, title: "Copy colour", description: "Copies the colour of the pixel you click.",
            keys: ["colour_enabled", "colour_hotkey", "colour_format"]),
        SnipGroup(
            fn: .record, title: "Record",
            description: "Records an area, a window or the screen to the capture folder as fragmented MP4.",
            keys: ["record_enabled", "record_hotkey", "record_area", "record_sound", "record_format"]),
        SnipGroup(
            fn: .aiText, title: "Text to AI",
            description: "Reads the text in an area or a window on this Mac, then sends it with your prompt to the "
                + "Text to AI model (Settings > Models). Nothing is sent until you run it.",
            keys: ["ai_text_enabled", "ai_text_hotkey", "ai_text_prompt"]),
        SnipGroup(
            fn: .aiShot, title: "Screenshot to AI",
            description: "Sends the full-size image with your prompt to the Screenshot to AI model "
                + "(Settings > Models). Nothing is sent until you run it.",
            keys: ["ai_shot_enabled", "ai_shot_hotkey", "ai_shot_prompt", "ai_shot_area"]),
        SnipGroup(
            fn: .aiVideo, title: "Recording to AI",
            description: "Records like Record as mp4, then sends the whole recording to your model when you stop. "
                + "The whole recording goes to the provider: video cannot be checked for secrets. Off until you turn "
                + "it on.",
            keys: ["ai_video_enabled", "ai_video_hotkey", "ai_video_prompt", "ai_video_area"]),
    ]

    /// The colour the Copy colour examples are written in (dodger blue, as on Windows).
    public static let sample = SnipColourPick(r: 30, g: 144, b: 255)

    /// The line under "Translate into".
    public static let translateNote =
        "Used by Translate (?=) in the bar and as {language} in the AI prompts. It needs a provider; add one in "
        + "Providers."

    /// The fields a section draws under its switch and hotkey, from `schema`, in the group's order. Screenshot's
    /// format offers only `formats` (what ImageIO writes here), and Record's offers only `recordFormats`.
    public static func fields(
        _ group: SnipGroup, _ schema: SettingsSchema, formats: [SnipFormat],
        recordFormats: [RecordFormat] = RecordFormat.allCases
    ) -> [Field] {
        group.keys.dropFirst(2).compactMap { key in
            guard var field = schema.fields.first(where: { $0.key == key }) else { return nil }
            if key == "shot_format" {
                field.kind = .select(options: formats.map(\.rawValue))
            } else if key == "record_format" {
                field.kind = .select(options: recordFormats.map(\.rawValue))
            }
            return field
        }
    }

    /// A select option's text: colour formats show the sample in that format.
    public static func optionText(_ key: String, _ option: String) -> String {
        key == "colour_format" ? "\(option): \(sample.text(option))" : option
    }

    /// The table one change saves (`save` of `Snip.tsx`): the stored `[features.snip]` with `key` set to `value`.
    /// Keys this app does not know stay; the first Snip's old keys go.
    public static func saving(_ stored: TomlTable, _ key: String, _ value: TomlValue) -> TomlTable {
        var table = stored
        for old in SnipOptions.oldKeys {
            table[old] = nil
        }
        table[key] = value
        return table
    }
}
