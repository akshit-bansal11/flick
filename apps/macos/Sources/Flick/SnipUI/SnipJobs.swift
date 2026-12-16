import FlickCore
import Foundation

/// The snip jobs that read pixels or write files, run off the main thread (`snip_ocr` and `snip_shot` of the
/// Windows shell). Pixels and text stay on this Mac.
struct SnipJobs: Sendable {
    let config: ConfigBox
    let ai: SnipAI

    /// Copy text: the text in `rect`, which the overlay then copies.
    func text(_ rect: SnipRect, shot: SnipShot) async -> Result<String, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        guard let text = try? VisionOcr.read(crop) else { return .failure(.ocrFailed) }
        return text.isEmpty ? .failure(.noText) : .success(text)
    }

    /// Screenshot: `rect` at full size in the chosen format (PNG when this Mac cannot write it), saved as a new
    /// `shot-YYYYMMDD-HHMMSS` file in the capture folder, which is made when missing. A half-written file is removed.
    func save(_ rect: SnipRect, shot: SnipShot) async -> Result<URL, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        let current = config.current
        let options = SnipOptions(current)
        let format = SnipFormat.effective(options.shotFormat, offered: SnipFormat.offered(types: Imaging.writableTypes))
        guard let data = Imaging.encode(crop, format, quality: options.shotQuality) else {
            return .failure(.save("the image could not be written as \(format.ext)"))
        }
        let dir = CaptureFolder.current(current)
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let stem = "shot-" + SnipFiles.stamp(Date())
            return .success(try SnipFiles.write(data, in: dir, stem: stem, ext: format.ext))
        } catch let error as SnipError {
            return .failure(error)
        } catch {
            return .failure(.save(error.localizedDescription))
        }
    }

    /// The model label shown in the working AI card before the provider responds.
    func modelLabel(for role: ModelRole) -> String? {
        ai.modelLabel(for: role)
    }

    /// Text to AI: reads the area, checks for secrets and sends to the Text to AI model.
    func aiText(_ rect: SnipRect, shot: SnipShot) async -> Result<SnipAiResult, SnipError> {
        await ai.text(rect, shot: shot)
    }

    /// Screenshot to AI: checks the area, encodes the full PNG and thumbnail, and sends to the Screenshot to AI model.
    func aiShot(_ rect: SnipRect, shot: SnipShot, force: Bool) async -> Result<SnipAiResult, SnipError> {
        await ai.shot(rect, shot: shot, force: force)
    }

    /// Recording to AI: reads the saved file off the main thread, checks the size cap and sends to the video model.
    func sendVideo(
        _ file: RecordedFile, onSending: @escaping @Sendable (String?) -> Void
    ) async -> Result<SnipAiResult, SnipError> {
        await ai.sendVideo(file, onSending: onSending)
    }
}
