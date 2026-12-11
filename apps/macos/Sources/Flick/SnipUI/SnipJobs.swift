import FlickCore
import Foundation

/// A snip handed to Ask: what the bar shows before anything is sent, and the image sent with the question.
struct SnipAttachment: Sendable {
    /// The OCR text as Explain this shows it, secret check included.
    let capture: ExplainCapture
    /// The crop as a provider PNG.
    let image: PngImage
}

/// The snip jobs that read pixels or reach a provider, run off the main thread (`snip_ocr`, `snip_translate` and
/// `snip_ask` of the Windows shell). Pixels and text stay on this Mac; only Translate and Ask send, only to the
/// user's own providers, and only text that passed the secret check.
struct SnipJobs: Sendable {
    let config: ConfigBox
    let providers: ProviderSetup

    /// Copy text: the text in `rect`, which the overlay then copies.
    func text(_ rect: SnipRect, shot: SnipShot) async -> Result<String, SnipError> {
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        guard let text = try? VisionOcr.read(crop) else { return .failure(.ocrFailed) }
        return text.isEmpty ? .failure(.noText) : .success(text)
    }

    /// Translate: the OCR text and, unless Send as text only is on, the image, through the provider hub (same order,
    /// fallback and keys as Ask). Stopped when the calling task is cancelled.
    func translate(_ rect: SnipRect, shot: SnipShot, force: Bool) async -> Result<SnipTranslated, SnipError> {
        let current = config.current
        let options = SnipOptions(current.features["snip"] ?? TomlTable())
        let hub = providers.hub(current.providers)
        if hub.isEmpty {
            return .failure(.noProvider)
        }
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        if !force && Imaging.isMostlyBlack(crop) {
            return .failure(.protectedVideo)
        }
        let image = options.textOnly ? nil : Imaging.providerImage(crop)
        let checked = SnipTranslate.checked(ocr: try? VisionOcr.read(crop), hasImage: image != nil, force: force)
        let source: String
        switch checked {
        case .success(let text): source = text
        case .failure(let error): return .failure(error)
        }
        let request = SnipTranslate.request(ocr: source, image: image, lang: options.targetLanguage)
        let events = Locked<[HubEvent]>([])
        await hub.ask(request) { event in events.withLock { $0.append(event) } }
        let all = events.withLock { $0 }
        return SnipTranslate.finish(all, source: source, target: options.targetLanguage, textOnly: options.textOnly)
    }

    /// Ask about this snip: the OCR text and the image for the bar, refused while Ask is off. Text that could not be
    /// read went unchecked for secrets, so it goes only with `force`.
    func attachment(_ rect: SnipRect, shot: SnipShot, force: Bool) async -> Result<SnipAttachment, SnipError> {
        guard config.current.modes.query.enabled else { return .failure(.modeDisabled) }
        guard let crop = shot.crop(rect) else { return .failure(.noSelection) }
        let text = try? VisionOcr.read(crop)
        if text == nil && !force {
            return .failure(.unchecked)
        }
        guard let image = Imaging.providerImage(crop) else {
            return .failure(.capture("the image could not be encoded"))
        }
        let capture = ExplainFeature.analyze(text ?? "", sourceApp: "Snip \(crop.width) \u{00D7} \(crop.height)")
        return .success(SnipAttachment(capture: capture, image: image))
    }
}
