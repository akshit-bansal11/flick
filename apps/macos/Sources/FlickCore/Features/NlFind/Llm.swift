import Foundation

/// The LLM picker (`crates/decision/src/llm.rs`): asks the user's first enabled provider to choose a candidate. The
/// prompt holds the phrase and each candidate's name and parent folder, nothing else. Model output is untrusted:
/// only a strictly parsed index and probability leave this type.
public struct LlmPicker: DecisionEngine {
    /// Longest reply read, in UTF-8 bytes.
    static let maxReply = 4096

    public let id = "llm"
    private let provider: ChatProvider
    private let timeoutMs: UInt64

    /// A picker over `provider` (its configured model), answering within `timeoutMs` milliseconds.
    public init(provider: ChatProvider, timeoutMs: UInt64) {
        self.provider = provider
        self.timeoutMs = timeoutMs
    }

    /// The one user message sent.
    static func prompt(_ question: ChoiceQuestion) -> String {
        var text = "Choose the file that best matches the phrase. Reply with strict JSON only: "
        text += "{\"index\": <int>, \"p\": <0..1>}.\n"
        text += "Phrase: \(question.phrase)\nCandidates:\n"
        for (index, candidate) in question.candidates.enumerated() {
            text += "\(index). \(candidate.name) (in \(candidate.parent))\n"
        }
        return text
    }

    /// The model's reply parsed strictly: an optional ```json fence, then exactly `{"index", "p"}` with a whole
    /// non-negative index below `count` and `p` in 0...1.
    static func parse(_ raw: String, count: Int) throws -> (index: Int, p: Double) {
        var text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        for fence in ["```json", "```"] where text.hasPrefix(fence) {
            text.removeFirst(fence.count)
            guard text.hasSuffix("```") else { throw EngineError.badResponse("unclosed fence") }
            text = String(text.dropLast(3)).trimmingCharacters(in: .whitespacesAndNewlines)
            break
        }
        guard let object = CaptureJSON.object(Data(text.utf8)), Set(object.keys) == ["index", "p"],
            let index = object["index"] as? NSNumber, let p = object["p"] as? NSNumber,
            !isBool(index), !isBool(p), !CFNumberIsFloatType(index as CFNumber)
        else { throw EngineError.badResponse("not strict json") }
        guard index.int64Value >= 0, index.int64Value < Int64(count) else {
            throw EngineError.badResponse("index out of range")
        }
        guard (0...1).contains(p.doubleValue) else { throw EngineError.badResponse("p out of range") }
        return (Int(index.int64Value), p.doubleValue)
    }

    private static func isBool(_ number: NSNumber) -> Bool {
        CFGetTypeID(number) == CFBooleanGetTypeID()
    }

    public func choose(_ question: ChoiceQuestion) async throws -> ChoiceAnswer {
        let provider = self.provider
        let request = ChatRequest(messages: [ChatMessage(role: .user, content: LlmPicker.prompt(question))])
        let reply = try await withinEngineTimeout(timeoutMs) { try await LlmPicker.collect(provider, request) }
        let pick = try LlmPicker.parse(reply, count: question.candidates.count)
        return ChoiceAnswer(index: pick.index, probability: pick.p, engine: id)
    }

    /// The reply text; a provider failure is `unreachable` (its message holds no secret).
    private static func collect(_ provider: ChatProvider, _ request: ChatRequest) async throws -> String {
        var text = ""
        var tooLong = false
        do {
            try await provider.stream(request) { delta in
                guard case .text(let part) = delta else { return }
                if text.utf8.count + part.utf8.count > maxReply {
                    tooLong = true
                } else {
                    text += part
                }
            }
        } catch {
            throw EngineError.unreachable(String(describing: error))
        }
        if tooLong {
            throw EngineError.badResponse("reply too long")
        }
        return text
    }
}
