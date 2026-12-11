import AppKit
import CoreImage
import CoreMedia
import FlickCore
import ScreenCaptureKit

/// Captures the display under the pointer with ScreenCaptureKit, before the overlay shows (ADR-017): the pixels stay
/// in this process and are dropped on the next snip. Needs Screen Recording; macOS asks for it the first time a snip
/// requests it, never at launch.
enum ScreenCapture {
    /// Whether Screen Recording is granted. Asks nothing.
    static var allowed: Bool { CGPreflightScreenCaptureAccess() }

    /// Shows the system's Screen Recording prompt; macOS shows it once and remembers the answer.
    static func requestAccess() {
        _ = CGRequestScreenCaptureAccess()
    }

    /// The display under the pointer, else the main one.
    @MainActor
    static func screenUnderPointer() -> NSScreen? {
        NSScreen.screens.first { NSMouseInRect(NSEvent.mouseLocation, $0.frame, false) } ?? NSScreen.main
    }

    /// The Core Graphics id of `screen`.
    @MainActor
    static func displayId(_ screen: NSScreen) -> CGDirectDisplayID? {
        (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value
    }

    /// Captures display `id`, `screen` points at `scale` pixels a point, without this app's own windows (the bar may
    /// still be fading out). `SCScreenshotManager` on macOS 14 and later, one frame of a stream on macOS 13.
    static func capture(display id: CGDirectDisplayID, screen: SnipSize, scale: Double) async throws -> SnipShot {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard let display = content.displays.first(where: { $0.displayID == id }) else {
            throw SnipError.capture("the display is no longer connected")
        }
        let own = content.applications.filter { $0.processID == getpid() }
        let filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
        let config = SCStreamConfiguration()
        config.width = Int((screen.w * scale).rounded())
        config.height = Int((screen.h * scale).rounded())
        config.showsCursor = false
        let image: CGImage
        if #available(macOS 14.0, *) {
            image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        } else {
            image = try await OneFrame.capture(filter, config).image
        }
        return SnipShot(image: image, scale: Double(image.width) / screen.w, screen: screen)
    }
}

/// The first frame of a short `SCStream`: macOS 13 has no `SCScreenshotManager`.
private final class OneFrame: NSObject, SCStreamOutput, @unchecked Sendable {
    /// Longest wait for the first frame, in seconds.
    private static let timeout = 2.0

    /// A captured frame, passed out of the stream's queue. Immutable.
    struct Frame: @unchecked Sendable {
        let image: CGImage
    }

    private let lock = NSLock()
    private var waiting: CheckedContinuation<Frame, Error>?

    static func capture(_ filter: SCContentFilter, _ config: SCStreamConfiguration) async throws -> Frame {
        let output = OneFrame()
        let stream = SCStream(filter: filter, configuration: config, delegate: nil)
        try stream.addStreamOutput(output, type: .screen, sampleHandlerQueue: DispatchQueue(label: "snip.frame"))
        let image = try await withCheckedThrowingContinuation { continuation in
            output.lock.withLock { output.waiting = continuation }
            stream.startCapture { error in
                if let error {
                    output.finish(.failure(error))
                }
            }
            DispatchQueue.global().asyncAfter(deadline: .now() + timeout) {
                output.finish(.failure(SnipError.capture("no frame arrived")))
            }
        }
        do {
            try await stream.stopCapture()
        } catch {
            Log.error("snip: stopping the capture stream failed: \(String(describing: error))")
        }
        return image
    }

    func stream(_ stream: SCStream, didOutputSampleBuffer sampleBuffer: CMSampleBuffer, of type: SCStreamOutputType) {
        guard type == .screen, let pixels = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        let frame = CIImage(cvPixelBuffer: pixels)
        guard let image = CIContext().createCGImage(frame, from: frame.extent) else { return }
        finish(.success(Frame(image: image)))
    }

    /// Resumes the waiting capture once; later calls do nothing.
    private func finish(_ result: Result<Frame, Error>) {
        let continuation = lock.withLock { () -> CheckedContinuation<Frame, Error>? in
            defer { waiting = nil }
            return waiting
        }
        continuation?.resume(with: result)
    }
}
