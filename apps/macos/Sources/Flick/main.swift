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
    exit(MainActor.assumeIsolated { Gallery.render(to: arguments[flag + 1]) })
}
// CI only (.github/workflows/e2e-macos.yml): drives the real bar in this process. The run loop must turn for the
// features' tasks and the panel, so the app runs and the scenarios end it.
if let flag = arguments.firstIndex(of: "--e2e") {
    guard flag + 1 < arguments.count else {
        fputs("usage: Flick --e2e <output folder>\n", stderr)
        exit(2)
    }
    let folder = arguments[flag + 1]
    MainActor.assumeIsolated {
        application.setActivationPolicy(.accessory)
        Task {
            let code = await EndToEnd.run(to: folder)
            exit(code)
        }
        application.run()
    }
}

// Top-level code runs on the main thread, but Swift 6 does not treat it as main-actor isolated.
MainActor.assumeIsolated {
    let delegate = AppDelegate()
    application.delegate = delegate
    application.setActivationPolicy(.accessory)
    application.run()
}
