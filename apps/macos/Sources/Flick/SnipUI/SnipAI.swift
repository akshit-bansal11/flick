import CoreGraphics
import FlickCore
import Foundation

/// Runs Text to AI, Screenshot to AI and Recording to AI off the main thread (`snip_ai.rs`). Checks run on this Mac
/// first (protected video, local OCR secret check, inline video size cap), then the request goes to the role's model
/// (`Settings > Models`). Only error codes are logged.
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

    /// Reads and base64-encodes `file` off the main thread, enforces `SnipAIRequest.maxVideoBytes`, re-checks Snip and
    /// Recording to AI are enabled right before sending (reading live config after encoding), and sends the video
    /// with the rendered prompt. Only error codes are logged; the file stays on disk.
    func sendVideo(
        _ file: RecordedFile, onSending: @escaping @Sendable (String?) -> Void
    ) async -> Result<SnipAiResult, SnipError> {
        guard SnipAIRequest.allowed(running: snipRunning(), options: SnipOptions(config.current), fn: .aiVideo) else {
            return .failure(SnipAIRequest.stopped)
        }
        let path = file.path
        let encoded = await onBackground { SnipAIRequest.readVideo(at: path) }
        let base64: String
        switch encoded {
        case .success(let data): base64 = data
        case .failure(let error): return fail(error)
        }
        guard !Task.isCancelled else { return .failure(SnipAIRequest.stopped) }
        let current = config.current
        guard SnipAIRequest.allowed(running: snipRunning(), options: SnipOptions(current), fn: .aiVideo) else {
            return .failure(SnipAIRequest.stopped)
        }
        let hub = providers.hub(current.providers)
        let index = providers.models.index
        let label = SnipAIRequest.modelLabel(config: current, index: index, role: .snipVideo, hub: hub)
        onSending(label)
        let prompt = SnipOptions(current).prompt(.aiVideo)
        let request = SnipAIRequest.request(prompt: prompt, text: nil, video: VideoClip(base64: base64))
        let outcome = await SnipAIRequest.send(
            fn: .aiVideo, role: .snipVideo, request: request, seed: SnipAiResult(), running: snipRunning,
            config: current, index: index, hub: hub)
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
