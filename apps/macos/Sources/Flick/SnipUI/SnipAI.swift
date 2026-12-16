import CoreGraphics
import FlickCore
import Foundation

/// Runs Text to AI and Screenshot to AI off the main thread (`snip_ai.rs`). Checks run on this Mac first (protected
/// video, local OCR secret check), then the request goes to the role's model (`Settings > Models`). Only error codes
/// are logged.
struct SnipAI: Sendable {
    let config: ConfigBox
    let providers: ProviderSetup
    let snipRunning: @Sendable () -> Bool

    /// The model label shown in the working AI card before the provider responds.
    func modelLabel(for role: ModelRole) -> String? {
        let current = config.current
        return SnipAIRequest.modelLabel(
            config: current, index: providers.models.index, role: role, hub: providers.hub(current.providers))
    }

    /// Reads text from `rect`, blocks secret-looking text before any provider is contacted, re-checks Snip and
    /// Text to AI are enabled, and sends the rendered prompt with a `<snip>` block.
    func text(_ rect: SnipRect, shot: SnipShot) async -> Result<SnipAiResult, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        guard let raw = try? VisionOcr.read(crop) else { return fail(.ocrFailed) }
        guard !Task.isCancelled else { return .failure(SnipAIRequest.stopped) }
        let clean: String
        switch SnipAIRequest.checkText(raw) {
        case .success(let value): clean = value
        case .failure(let error): return fail(error)
        }
        let current = config.current
        let prompt = SnipOptions(current).prompt(.aiText)
        let request = SnipAIRequest.request(prompt: prompt, text: clean)
        let seed = SnipAiResult(original: clean)
        let outcome = await SnipAIRequest.send(
            fn: .aiText, role: .snipText, request: request, seed: seed, running: snipRunning, config: current,
            index: providers.models.index, hub: providers.hub(current.providers))
        return logIfFailed(outcome)
    }

    /// Checks `rect` for protected video and secrets (OCR is used only to block, never sent), encodes the full PNG
    /// and a <= 480 px thumbnail data URL, re-checks Snip and Screenshot to AI are enabled, and sends the image.
    func shot(_ rect: SnipRect, shot: SnipShot, force: Bool) async -> Result<SnipAiResult, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        let black = Imaging.isMostlyBlack(crop)
        let gate = SnipAIRequest.imageGate(black: black, force: force) {
            try? VisionOcr.read(crop)
        }
        if case .failure(let error) = gate {
            return fail(error)
        }
        guard !Task.isCancelled else { return .failure(SnipAIRequest.stopped) }
        guard let png = Imaging.encode(crop, .png, quality: 100) else {
            return fail(.encode("could not encode PNG"))
        }
        guard let small = Imaging.fitLongEdge(crop, maxEdge: SnipAIRequest.thumbEdge),
            let thumbPng = Imaging.encode(small, .png, quality: 100)
        else {
            return fail(.encode("could not encode thumbnail"))
        }
        guard !Task.isCancelled else { return .failure(SnipAIRequest.stopped) }
        let current = config.current
        let prompt = SnipOptions(current).prompt(.aiShot)
        let image = PngImage(base64: png.base64EncodedString())
        let request = SnipAIRequest.request(prompt: prompt, text: nil, image: image)
        let seed = SnipAiResult(thumbnail: SnipAIRequest.thumbnailDataUrl(thumbPng))
        let outcome = await SnipAIRequest.send(
            fn: .aiShot, role: .snipImage, request: request, seed: seed, running: snipRunning, config: current,
            index: providers.models.index, hub: providers.hub(current.providers))
        return logIfFailed(outcome)
    }

    private func fail(_ error: SnipError) -> Result<SnipAiResult, SnipError> {
        Log.error("snip ai: \(error.code)")
        return .failure(error)
    }

    private func logIfFailed(_ result: Result<SnipAiResult, SnipError>) -> Result<SnipAiResult, SnipError> {
        if case .failure(let error) = result {
            Log.error("snip ai: \(error.code)")
        }
        return result
    }
}
