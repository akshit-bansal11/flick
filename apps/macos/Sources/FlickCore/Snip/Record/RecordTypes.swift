import Foundation

/// The part of the screen to record (`crates/snip/src/record/types.rs`).
public enum RecordArea: Equatable, Sendable {
    /// A rectangle in physical pixels, relative to the display's top-left.
    case rect(SnipPixelRect)
    /// One window, by its Core Graphics window number. Captured as itself, so windows on top do not show.
    case window(UInt32)
    /// The whole display.
    case screen
}

/// Which sound goes into the recording.
public enum RecordSound: String, CaseIterable, Sendable {
    /// No audio track.
    case none
    /// The default microphone.
    case mic
    /// What the Mac plays.
    case system
    /// Microphone and system sound mixed.
    case both

    /// Parses the config value (`none`, `mic`, `system`, `both`).
    public static func parse(_ text: String) -> RecordSound? {
        RecordSound(rawValue: text)
    }

    /// Whether the microphone is captured.
    public var mic: Bool { self == .mic || self == .both }

    /// Whether system sound is captured.
    public var system: Bool { self == .system || self == .both }
}

/// Container and codecs. The Mac writes fragmented MP4 only; Windows' `wmv` does not parse here.
public enum RecordFormat: String, CaseIterable, Sendable {
    /// Fragmented MP4, H.264 and AAC.
    case mp4
    /// Fragmented MP4, HEVC and AAC. Needs an HEVC encoder on this Mac.
    case mp4Hevc = "mp4-hevc"

    /// Parses the config value (`mp4`, `mp4-hevc`).
    public static func parse(_ text: String) -> RecordFormat? {
        RecordFormat(rawValue: text)
    }

    /// File extension without the dot.
    public var ext: String { "mp4" }
}

/// Why a recording could not start or ended early. Messages never carry screen content.
public enum RecordError: Error, Equatable, Sendable, CustomStringConvertible {
    /// Recording is not available on this system; the text says why.
    case unsupported(String)
    /// ScreenCaptureKit is missing.
    case noCaptureSupport
    /// The chosen sound source has no device; the text names it, such as `microphone`.
    case noAudioDevice(String)
    /// The encoder or capture pipeline failed; the text is the system's message.
    case encoder(String)
    /// Recording could not begin; the text says why and what to do. Nothing was written.
    case notStarted(String)
    /// Reading or writing the file failed.
    case io(String)
    /// The disk is full; what was recorded so far is kept.
    case diskFull
    /// The captured window or screen went away, or the recording was already stopped.
    case stopped

    /// The text a person sees.
    public var message: String {
        switch self {
        case .unsupported(let why): "Screen recording is not available here: \(why)"
        case .noCaptureSupport: "Screen recording needs macOS 13 or later."
        case .noAudioDevice(let name): "No \(name) found. Connect one or choose another sound option."
        case .notStarted(let why): "Could not start recording: \(why)"
        case .encoder(let why): "The recording failed: \(why)"
        case .io(let why): "Could not write the recording: \(why)"
        case .diskFull: "The disk is full. The recording was stopped and saved up to this point."
        case .stopped: "The recording stopped because the window or screen it was capturing went away."
        }
    }

    public var description: String { message }
}

/// Everything a recording needs to start.
public struct RecordConfig: Equatable, Sendable {
    /// The display to record; for a window, the display it is on (its scale sets the pixel size).
    public var displayID: UInt32
    /// What to record.
    public var area: RecordArea
    /// Which sound to record.
    public var sound: RecordSound
    /// Container and codecs.
    public var format: RecordFormat
    /// Output file; written while recording.
    public var url: URL

    /// A configuration with these values.
    public init(displayID: UInt32, area: RecordArea, sound: RecordSound, format: RecordFormat, url: URL) {
        self.displayID = displayID
        self.area = area
        self.sound = sound
        self.format = format
        self.url = url
    }

    /// `pixels` rounded down to an even number, at least 2: H.264 and HEVC need even sides.
    public static func even(_ pixels: Int) -> Int {
        max(2, pixels - pixels % 2)
    }
}

/// A finished recording.
public struct SavedRecording: Equatable, Sendable {
    /// The file.
    public var url: URL
    /// How long the recording ran, in seconds.
    public var duration: TimeInterval
    /// File size in bytes.
    public var bytes: Int64

    /// A saved recording with these values.
    public init(url: URL, duration: TimeInterval, bytes: Int64) {
        self.url = url
        self.duration = duration
        self.bytes = bytes
    }
}
