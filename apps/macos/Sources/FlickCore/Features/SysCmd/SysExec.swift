import Foundation

/// Why a system command failed. `message` is shown to the user, so it never carries typed text.
public enum SysError: Error, Equatable, CustomStringConvertible {
    /// macOS refused: the Automation permission is missing.
    case denied(String)
    /// Not offered on this Mac.
    case unavailable(String)
    /// Ran and failed, with a readable reason.
    case failed(String)

    /// The message shown to the user.
    public var description: String {
        switch self {
        case .denied(let what):
            return "macOS denied access to \(what). Allow Flick in System Settings > Privacy & Security > Automation."
        case .unavailable(let what): return "Not available on this Mac: \(what)"
        case .failed(let text): return text
        }
    }
}

/// Runs a system command. The app implements it with `pmset`, `osascript`, `networksetup` and IOBluetooth; tests
/// pass a fake.
public protocol SysExec: Sendable {
    /// True when command `id` works on this Mac. Blocking: called once from `start`, never per keystroke.
    func available(_ id: String) -> Bool
    /// Runs command `id`.
    func run(_ id: String) async throws
}

/// One system command: id, title, lowercase aliases, whether it needs the double Enter.
struct SysCommand: Sendable {
    let id: String
    let title: String
    let aliases: [String]
    let guarded: Bool
}

extension SysCommand {
    /// The Mac set: `crates/features/src/syscmd/mod.rs` without Hibernate, with Restart Finder and Empty Trash.
    static let all: [SysCommand] = [
        SysCommand(id: "lock", title: "Lock", aliases: ["lock"], guarded: false),
        SysCommand(id: "sleep", title: "Sleep", aliases: ["sleep"], guarded: false),
        SysCommand(id: "restart", title: "Restart", aliases: ["restart", "reboot"], guarded: true),
        SysCommand(id: "shutdown", title: "Shut down", aliases: ["shut down", "shutdown", "power off"], guarded: true),
        SysCommand(id: "sign_out", title: "Sign out", aliases: ["sign out", "log off", "logout"], guarded: true),
        SysCommand(id: "empty_trash", title: "Empty Trash", aliases: ["empty trash", "empty bin"], guarded: true),
        SysCommand(id: "restart_finder", title: "Restart Finder", aliases: ["restart finder"], guarded: false),
        SysCommand(id: "wifi_on", title: "Wi-Fi on", aliases: ["wifi on", "wi-fi on"], guarded: false),
        SysCommand(id: "wifi_off", title: "Wi-Fi off", aliases: ["wifi off", "wi-fi off"], guarded: false),
        SysCommand(id: "bluetooth_on", title: "Bluetooth on", aliases: ["bluetooth on", "bt on"], guarded: false),
        SysCommand(id: "bluetooth_off", title: "Bluetooth off", aliases: ["bluetooth off", "bt off"], guarded: false),
    ]
}
