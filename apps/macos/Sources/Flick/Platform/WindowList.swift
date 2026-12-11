import AppKit
import ApplicationServices
import FlickCore

/// Open windows for the switcher (`crates/win/src/windows.rs`). `CGWindowListCopyWindowInfo` gives the front-to-back
/// order and the owning processes; Accessibility gives each process's standard windows with their titles, minimised
/// state, raise and close. A window is tied to its window number by owner and frame, each number used once
/// (`WindowPairing`). Needs Accessibility only; titles never come from the window server, so Screen Recording is not
/// asked for. Blocking: call off the main thread.
struct MacWindows: WindowSource {
    /// Longest wait for one app's answer, in seconds, so a hung app cannot stall the list.
    private static let timeout: Float = 0.25

    /// One window the window server lists.
    private struct Shown {
        let number: Int
        let pid: pid_t
        let owner: String
        let bounds: CGRect
    }

    func allowed() -> Bool {
        AXIsProcessTrusted()
    }

    func list() -> [WindowInfo]? {
        guard AXIsProcessTrusted() else { return nil }
        let shown = MacWindows.shown()
        let own = getpid()
        var owners: [pid_t] = []
        var names: [pid_t: String] = [:]
        for window in shown where window.pid != own && names[window.pid] == nil {
            owners.append(window.pid)
            names[window.pid] = window.owner
        }
        var found: [(rank: Int, info: WindowInfo)] = []
        for pid in owners {
            let windows = MacWindows.windows(pid)
            let mine = shown.indices.filter { shown[$0].pid == pid }
            let pairs = WindowPairing.pair(windows.map(MacWindows.frame), mine.map { shown[$0].bounds })
            for (index, window) in windows.enumerated() {
                guard MacWindows.string(window, kAXSubroleAttribute) == kAXStandardWindowSubrole,
                    let title = MacWindows.string(window, kAXTitleAttribute), !title.isEmpty
                else { continue }
                let rank = pairs[index].map { mine[$0] }
                let number = rank.map { shown[$0].number } ?? -1 - index
                let minimised = MacWindows.attribute(window, kAXMinimizedAttribute) as? Bool ?? false
                let info = WindowInfo(
                    pid: pid, number: number, title: title, app: names[pid] ?? "", minimised: minimised)
                // Windows the server does not list on screen (minimised, hidden) go last, in owner order.
                found.append((rank ?? shown.count + found.count, info))
            }
        }
        return found.sorted { $0.rank < $1.rank }.map(\.info)
    }

    func focus(pid: Int32, number: Int) throws {
        let window = try MacWindows.resolve(pid, number)
        if MacWindows.attribute(window, kAXMinimizedAttribute) as? Bool == true {
            AXUIElementSetAttributeValue(window, kAXMinimizedAttribute as CFString, kCFBooleanFalse)
        }
        guard let app = NSRunningApplication(processIdentifier: pid) else { throw WindowError.gone }
        guard app.activate(options: []),
            AXUIElementPerformAction(window, kAXRaiseAction as CFString) == .success
        else { throw WindowError.denied }
    }

    func close(pid: Int32, number: Int) throws {
        let window = try MacWindows.resolve(pid, number)
        guard let button = MacWindows.attribute(window, kAXCloseButtonAttribute),
            CFGetTypeID(button) == AXUIElementGetTypeID()
        else { throw WindowError.failed("That window has no close button.") }
        let close = unsafeDowncast(button, to: AXUIElement.self)
        guard AXUIElementPerformAction(close, kAXPressAction as CFString) == .success else {
            throw WindowError.failed("macOS would not close that window.")
        }
    }

    /// The Accessibility window for a handle from `list`, or `gone`.
    private static func resolve(_ pid: pid_t, _ number: Int) throws -> AXUIElement {
        let windows = windows(pid)
        if number < 0 {
            let index = -1 - number
            guard index < windows.count else { throw WindowError.gone }
            return windows[index]
        }
        // Paired as `list` pairs them, so a window sharing its frame with another resolves to itself.
        let mine = shown().filter { $0.pid == pid }
        let pairs = WindowPairing.pair(windows.map(frame), mine.map(\.bounds))
        guard let index = pairs.firstIndex(where: { slot in slot.map { mine[$0].number } == number }) else {
            throw WindowError.gone
        }
        return windows[index]
    }

    /// Layer-0 windows of every process, front first, without desktop elements.
    private static func shown() -> [Shown] {
        let options: CGWindowListOption = [.optionAll, .excludeDesktopElements]
        guard let entries = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] else {
            return []
        }
        return entries.compactMap { entry in
            guard entry[kCGWindowLayer as String] as? Int == 0, let number = entry[kCGWindowNumber as String] as? Int,
                let pid = entry[kCGWindowOwnerPID as String] as? Int, let frame = bounds(entry)
            else { return nil }
            let owner = entry[kCGWindowOwnerName as String] as? String ?? ""
            return Shown(number: number, pid: pid_t(pid), owner: owner, bounds: frame)
        }
    }

    private static func bounds(_ entry: [String: Any]) -> CGRect? {
        guard let box = entry[kCGWindowBounds as String] as? NSDictionary else { return nil }
        return CGRect(dictionaryRepresentation: box as CFDictionary)
    }

    /// The process's Accessibility windows, front first.
    private static func windows(_ pid: pid_t) -> [AXUIElement] {
        let app = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(app, timeout)
        return attribute(app, kAXWindowsAttribute) as? [AXUIElement] ?? []
    }

    private static func attribute(_ element: AXUIElement, _ name: String) -> CFTypeRef? {
        var value: CFTypeRef?
        guard AXUIElementCopyAttributeValue(element, name as CFString, &value) == .success else { return nil }
        return value
    }

    private static func string(_ element: AXUIElement, _ name: String) -> String? {
        attribute(element, name) as? String
    }

    /// Top-left origin frame, as the window server reports bounds.
    private static func frame(_ window: AXUIElement) -> CGRect? {
        guard let position = attribute(window, kAXPositionAttribute), let size = attribute(window, kAXSizeAttribute),
            CFGetTypeID(position) == AXValueGetTypeID(), CFGetTypeID(size) == AXValueGetTypeID()
        else { return nil }
        var origin = CGPoint.zero
        var extent = CGSize.zero
        guard AXValueGetValue(unsafeDowncast(position, to: AXValue.self), .cgPoint, &origin),
            AXValueGetValue(unsafeDowncast(size, to: AXValue.self), .cgSize, &extent)
        else { return nil }
        return CGRect(origin: origin, size: extent)
    }
}
