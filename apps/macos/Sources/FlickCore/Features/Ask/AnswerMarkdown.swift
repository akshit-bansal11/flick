import Foundation

/// One styled run of an answer.
public struct AnswerRun: Equatable, Sendable {
    /// The text.
    public var text: String
    /// Bold.
    public var strong = false
    /// Italic.
    public var emphasis = false
    /// Inline code.
    public var code = false
    /// An `http` or `https` link, opened only when clicked; `nil` for plain text and for every other scheme.
    public var link: URL?

    /// A run with these values.
    public init(text: String, strong: Bool = false, emphasis: Bool = false, code: Bool = false, link: URL? = nil) {
        self.text = text
        self.strong = strong
        self.emphasis = emphasis
        self.code = code
        self.link = link
    }
}

/// The answer's Markdown as styled runs, through Foundation's `AttributedString(markdown:)` (no dependency). Only the
/// inline subset is read (bold, italic, code, links), with the line breaks kept; block syntax (headings, lists,
/// quotes, fences) stays as typed text. Raw HTML is never interpreted, an image shows its alt text and nothing is
/// fetched, and a link that is not http or https is plain text (ADR-011 rule 4, as `mdast.ts`). Model output is
/// untrusted: a link only opens on the user's click.
public enum AnswerMarkdown {
    /// Longest answer parsed; a longer one is shown as plain text (`MAX_INPUT` in `mdast.ts`).
    public static let maxInput = 200_000

    /// The runs of `text`; one plain run when it is too long or does not parse.
    public static func runs(_ text: String) -> [AnswerRun] {
        let options = AttributedString.MarkdownParsingOptions(
            allowsExtendedAttributes: false, interpretedSyntax: .inlineOnlyPreservingWhitespace,
            failurePolicy: .returnPartiallyParsedIfPossible)
        guard text.utf16.count <= maxInput, let parsed = try? AttributedString(markdown: text, options: options)
        else { return [AnswerRun(text: text)] }
        return parsed.runs.map { run in
            let intent = run.inlinePresentationIntent ?? []
            return AnswerRun(
                text: String(parsed[run.range].characters), strong: intent.contains(.stronglyEmphasized),
                emphasis: intent.contains(.emphasized), code: intent.contains(.code), link: safe(run.link))
        }
    }

    /// `url` when it is http or https.
    static func safe(_ url: URL?) -> URL? {
        let scheme = url?.scheme?.lowercased()
        return scheme == "http" || scheme == "https" ? url : nil
    }
}
