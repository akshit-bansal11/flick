import CoreGraphics
import Vision

/// Reads the text in a snip with Vision (`VNRecognizeTextRequest`, accurate, automatic language). It runs on this
/// Mac and sends nothing anywhere, so Copy text works offline. Blocking: call it off the main thread.
enum VisionOcr {
    /// The recognised lines in Vision's reading order, joined by newlines; empty when the area holds no text.
    static func read(_ image: CGImage) throws -> String {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = true
        request.automaticallyDetectsLanguage = true
        try VNImageRequestHandler(cgImage: image, options: [:]).perform([request])
        let lines = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }
        return lines.joined(separator: "\n")
    }
}
