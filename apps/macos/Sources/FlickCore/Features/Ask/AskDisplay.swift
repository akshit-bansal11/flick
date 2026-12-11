import Foundation

/// What the Ask view draws, worked out from the launcher state as `QueryView.tsx`, `Attachment.tsx` and
/// `EmptyState.tsx` do it, so the AppKit view only lays the strings out.
public struct AskDisplay: Equatable, Sendable {
    /// The empty state's title when no provider is on.
    public static let emptyTitle = "Connect a model to ask questions"
    /// The empty state's body.
    public static let emptyBody = "Local models are free. Commands, apps and files work without AI."
    /// The empty state's button.
    public static let emptyButton = "AI providers"

    /// No provider is on: the view shows the empty state instead of an answer.
    public let noProvider: Bool
    /// The thinking modes as `provider/model`, in fallback order.
    public let models: [String]
    /// Which of `models` are servers on this machine (tagged `local`).
    public let localModels: [Bool]
    /// Index of the chosen mode in `models`, or `nil`.
    public let selectedModel: Int?
    /// The effort shown under `# effort`; `nil` when the model has no levels.
    public let effort: String?
    /// The question asked; `nil` before the first Enter.
    public let question: String?
    /// The AI disclosure line (EU AI Act Art. 50), shown with every answer; `nil` when there is none.
    public let marker: String?
    /// True while the model reasons and no text has come.
    public let thinking: Bool
    /// The answer: untrusted model output, drawn and never acted on.
    public let answer: String
    /// The error line, or `nil`.
    public let error: String?
    /// The attached text's summary line, or `nil` when nothing is attached.
    public let attachmentHead: String?
    /// The attached text, or why it is blocked.
    public let attachmentBody: String?
    /// True when the attached text will not be sent.
    public let attachmentBlocked: Bool

    /// The Ask view of `state`.
    public init(_ state: LauncherState) {
        let query = state.query
        let mode = Thinking.pick(state.thinkingModes, state.thinkingSelected)
        let efforts = mode?.efforts ?? []
        let shown = Thinking.effective(efforts, query.effort)
        let who = [query.provider ?? mode?.providerLabel, query.model ?? mode?.model].compactMap { $0 }
        let marker = ["AI answer"] + who.filter { !$0.isEmpty } + (efforts.isEmpty ? [] : [shown])
        let noProvider = query.errorCode == "no_provider"
        self.noProvider = noProvider
        models = state.thinkingModes.map { "\($0.providerLabel)/\($0.model)" }
        localModels = state.thinkingModes.map(\.local)
        selectedModel = mode.flatMap { chosen in state.thinkingModes.firstIndex { $0.id == chosen.id } }
        effort = efforts.isEmpty ? nil : shown
        let asked = state.input.isEmpty ? AskService.defaultQuestion : state.input
        question = query.status == .idle ? nil : asked
        self.marker = !query.text.isEmpty || query.status == .streaming ? marker.joined(separator: " \u{00B7} ") : nil
        thinking = query.thinking && query.text.isEmpty
        answer = query.text
        error = noProvider ? nil : query.error
        let attachment = state.attachment
        attachmentHead = attachment.map { captured in
            let from = captured.sourceApp.isEmpty ? "" : "From \(captured.sourceApp) \u{00B7} "
            return "\(from)\(captured.length) characters"
        }
        attachmentBody = attachment.map { $0.blocked ? $0.reason ?? "This text cannot be sent." : $0.preview }
        attachmentBlocked = attachment?.blocked ?? false
    }
}
