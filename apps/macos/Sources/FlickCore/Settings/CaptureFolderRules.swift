import Foundation

/// The capture folder rules (`commands/snip_files.rs` of the Windows shell): empty means `~/Pictures/<App>`; a set
/// folder must be a full path that exists or can be created. Settings warns when it is inside the app itself, since
/// replacing or deleting the app would take the captures with it.
public enum CaptureFolderRules {
    /// The warning under a folder inside the app.
    public static let insideApp =
        "This folder is inside the app. Replacing or deleting \(Brand.displayName) deletes it with your captures."

    /// The folder `[features.snip] folder` names, or `<pictures>/<App>` when it is empty.
    public static func resolve(_ folder: String, pictures: URL) -> URL {
        let trimmed = folder.trimmingCharacters(in: .whitespaces)
        if trimmed.isEmpty {
            return SnipFiles.defaultDir(pictures: pictures, app: Brand.displayName)
        }
        return URL(fileURLWithPath: trimmed, isDirectory: true)
    }

    /// Why `folder` cannot be the capture folder, or `nil` when it can. `creatable` answers, for a full path, why
    /// the folder cannot be created or written (`nil` when it can).
    public static func check(_ folder: String, creatable: (URL) -> String?) -> SnipError? {
        let trimmed = folder.trimmingCharacters(in: .whitespaces)
        if trimmed.isEmpty {
            return nil
        }
        guard trimmed.hasPrefix("/") else {
            return SnipError(
                code: "invalid_folder", message: "Pick a full folder path, for example /Users/you/Pictures/Captures.")
        }
        guard let why = creatable(URL(fileURLWithPath: trimmed, isDirectory: true)) else { return nil }
        return SnipError(code: "invalid_folder", message: "Could not use \(trimmed) as the capture folder: \(why)")
    }

    /// True when `folder` is the app bundle at `app` or inside it.
    public static func isInsideApp(_ folder: URL, app: URL) -> Bool {
        SnipFiles.isInside(folder.path, app.path)
    }

    /// Stores `folder` (empty for the default) after `check`; the rest of `[features.snip]` stays as it is.
    public static func set(_ folder: String, in config: inout Config, creatable: (URL) -> String?) throws {
        if let error = check(folder, creatable: creatable) {
            throw SettingsError(error.message)
        }
        var table = config.features["snip"] ?? TomlTable()
        table["folder"] = .string(folder.trimmingCharacters(in: .whitespaces))
        config.features["snip"] = table
    }
}
