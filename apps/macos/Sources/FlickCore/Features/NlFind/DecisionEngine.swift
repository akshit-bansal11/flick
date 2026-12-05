import Foundation

/// A candidate file as an engine sees it: its name and its folder, never its contents. The type has no other field,
/// so nothing else can be sent.
public struct NlCandidate: Equatable, Sendable {
    /// File name.
    public var name: String
    /// Path of the folder holding it.
    public var parent: String

    /// A candidate with these values.
    public init(name: String, parent: String) {
        self.name = name
        self.parent = parent
    }
}

/// A question to a decision engine: the phrase and at most eight candidates.
public struct ChoiceQuestion: Equatable, Sendable {
    /// What the user typed.
    public var phrase: String
    /// The candidates, best first.
    public var candidates: [NlCandidate]

    /// A question with these values.
    public init(phrase: String, candidates: [NlCandidate]) {
        self.phrase = phrase
        self.candidates = candidates
    }
}

/// An engine's answer.
public struct ChoiceAnswer: Equatable, Sendable {
    /// Index into the question's candidates.
    public var index: Int
    /// The engine's confidence, 0 to 1.
    public var probability: Double
    /// The id of the engine that answered.
    public var engine: String

    /// An answer with these values.
    public init(index: Int, probability: Double, engine: String) {
        self.index = index
        self.probability = probability
        self.engine = engine
    }
}

/// Picks one candidate for a phrase. The engines (Laya, Kev, Jev, the LLM picker) arrive with step 6.4; the finder
/// only asks the ones the user turned on, and only when the parser alone found no clear winner.
public protocol DecisionEngine: Sendable {
    /// Engine id.
    var id: String { get }
    /// The pick for `question`; throws when the engine cannot be reached or answers badly.
    func choose(_ question: ChoiceQuestion) async throws -> ChoiceAnswer
}
