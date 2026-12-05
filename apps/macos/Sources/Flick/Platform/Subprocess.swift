import Foundation
import FlickCore

/// What one finished tool printed and returned.
struct ToolResult: Sendable {
    let status: Int32
    let output: String
}

/// Runs a system tool by absolute path with an argument list, never through a shell.
enum Subprocess {
    /// Runs `path` and waits for it. `nil` when it could not start. Blocking: call it off the keystroke path.
    static func runSync(_ path: String, _ arguments: [String], mergeError: Bool = false) -> ToolResult? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path)
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = mergeError ? pipe : FileHandle.nullDevice
        do {
            try process.run()
        } catch {
            return nil
        }
        // Read to the end before waiting, so a full pipe never stalls the tool.
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return ToolResult(status: process.terminationStatus, output: String(decoding: data, as: UTF8.self))
    }

    /// `runSync` on a background queue.
    static func run(_ path: String, _ arguments: [String], mergeError: Bool = false) async -> ToolResult? {
        await onBackground { runSync(path, arguments, mergeError: mergeError) }
    }
}
