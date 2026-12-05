import Foundation
import FlickCore

/// Runs the system commands: `pmset` for Lock and Sleep, System Events and Finder AppleScript for Restart, Shut
/// down, Sign out and Empty Trash (they need the Automation permission, which macOS asks for on the first run),
/// `networksetup` for Wi-Fi, `killall` for Restart Finder.
struct MacPower: SysExec {
    func available(_ id: String) -> Bool {
        switch id {
        case "wifi_on", "wifi_off": return Radios.wifiDevice() != nil
        case "bluetooth_on", "bluetooth_off": return Radios.bluetoothAvailable
        default: return true
        }
    }

    func run(_ id: String) async throws {
        switch id {
        case "lock": try await tool("/usr/bin/pmset", ["displaysleepnow"])
        case "sleep": try await tool("/usr/bin/pmset", ["sleepnow"])
        case "restart": try await script("restart", app: "System Events")
        case "shutdown": try await script("shut down", app: "System Events")
        case "sign_out": try await script("log out", app: "System Events")
        case "empty_trash": try await script("empty trash", app: "Finder")
        case "restart_finder": try await tool("/usr/bin/killall", ["Finder"])
        case "wifi_on": try await Radios.setWifi(on: true)
        case "wifi_off": try await Radios.setWifi(on: false)
        case "bluetooth_on": try Radios.setBluetooth(on: true)
        case "bluetooth_off": try Radios.setBluetooth(on: false)
        default: throw SysError.unavailable(id)
        }
    }

    private func tool(_ path: String, _ arguments: [String]) async throws {
        guard let result = await Subprocess.run(path, arguments), result.status == 0 else {
            throw SysError.failed("The command failed")
        }
    }

    /// `tell application "<app>" to <verb>`. Error -1743 is the refused Automation permission.
    private func script(_ verb: String, app: String) async throws {
        let source = "tell application \"\(app)\" to \(verb)"
        guard let result = await Subprocess.run("/usr/bin/osascript", ["-e", source], mergeError: true) else {
            throw SysError.failed("The command failed")
        }
        if result.status != 0 {
            let refused = result.output.contains("-1743") || result.output.contains("not authorized")
            throw refused ? SysError.denied(app) : SysError.failed("The command failed")
        }
    }
}
