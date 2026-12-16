import FlickCore
import Foundation

/// The snip jobs that read pixels, run off the main thread (`snip_ocr` of the Windows shell). Pixels and text stay on
/// this Mac.
struct SnipJobs: Sendable {
    let config: ConfigBox

    /// Copy text: the text in `rect`, which the overlay then copies.
    func text(_ rect: SnipRect, shot: SnipShot) async -> Result<String, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        guard let text = try? VisionOcr.read(crop) else { return .failure(.ocrFailed) }
        return text.isEmpty ? .failure(.noText) : .success(text)
    }
}
