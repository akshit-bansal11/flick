import AppKit
import FlickCore

let arguments = Array(CommandLine.arguments.dropFirst())
let application = NSApplication.shared

if arguments.contains("--version") {
    print(Brand.devVersion)
    exit(0)
}
if let flag = arguments.firstIndex(of: "--gallery") {
    guard flag + 1 < arguments.count else {
        fputs("usage: Flick --gallery <output folder>\n", stderr)
        exit(2)
    }
    exit(Gallery.render(to: arguments[flag + 1]))
}

// Top-level code runs on the main thread, but Swift 6 does not treat it as main-actor isolated.
MainActor.assumeIsolated {
    let delegate = AppDelegate()
    application.delegate = delegate
    application.setActivationPolicy(.accessory)
    application.run()
}
