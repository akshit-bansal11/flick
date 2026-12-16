import AppKit
import FlickCore

/// The capture folder on this Mac: where it is, a folder picker, Open in Finder, and the write check
/// `CaptureFolderRules` asks for. The folder is created when a capture is first saved or Open is pressed, never at
/// launch.
@MainActor
enum CaptureFolder {
    /// `~/Pictures`.
    nonisolated static var pictures: URL {
        FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask).first
            ?? FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures", isDirectory: true)
    }

    /// The capture folder `config` names, or `~/Pictures/<App>`.
    nonisolated static func current(_ config: Config) -> URL {
        CaptureFolderRules.resolve(SnipOptions(config).folder, pictures: pictures)
    }

    /// True when `folder` is inside this app's bundle.
    static func insideApp(_ folder: URL) -> Bool {
        CaptureFolderRules.isInsideApp(folder, app: Bundle.main.bundleURL)
    }

    /// Asks for a folder, starting at `start`; `nil` when cancelled.
    static func choose(starting start: URL) -> String? {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.allowsMultipleSelection = false
        panel.prompt = "Choose"
        panel.message = FirstRun.folderTitle
        panel.directoryURL = FileManager.default.fileExists(atPath: start.path) ? start : pictures
        guard panel.runModal() == .OK else { return nil }
        return panel.url?.path
    }

    /// Creates `folder` when it is missing and shows it in Finder.
    static func open(_ folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        NSWorkspace.shared.activateFileViewerSelecting([folder])
    }

    /// Why `folder` cannot be created or written, or `nil`: an existing folder must be writable, a missing one needs
    /// a writable folder above it. Nothing is created.
    nonisolated static func creatable(_ folder: URL) -> String? {
        let files = FileManager.default
        var probe = folder.standardizedFileURL
        while !files.fileExists(atPath: probe.path) {
            let parent = probe.deletingLastPathComponent()
            if parent.path == probe.path {
                return "no part of the path exists"
            }
            probe = parent
        }
        var isDirectory: ObjCBool = false
        guard files.fileExists(atPath: probe.path, isDirectory: &isDirectory), isDirectory.boolValue else {
            return "\(probe.path) is a file"
        }
        return files.isWritableFile(atPath: probe.path) ? nil : "\(probe.path) cannot be written"
    }
}
