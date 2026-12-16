namespace Flick;

/// <summary>
/// Copy text on Linux: the pure side of reading an area with <c>tesseract</c>, a run-time tool the user installs (owner answer,
/// 2026-12-15). Nothing is bundled and nothing is sent anywhere. The shell runs the tool; this cleans its output and picks its languages.
/// </summary>
internal static class TextOcr
{
    /// <summary>What Copy text shows when <c>tesseract</c> is not on <c>PATH</c>.</summary>
    public const string Missing =
        "Install tesseract to copy text: sudo apt install tesseract-ocr (Debian, Ubuntu), sudo dnf install tesseract (Fedora) or sudo pacman -S tesseract (Arch).";

    /// <summary>What a function Linux does not have yet shows.</summary>
    public const string NotYet = "This Snip function is not on Linux yet.";

    // Language data tesseract lists that is not a language: orientation and script detection, and the old maths model.
    private static readonly string[] NotLanguages = ["osd", "equ"];

    /// <summary>
    /// Why this session cannot run <paramref name="fn"/>, or null when it can. Copy text and Text to AI need <c>tesseract</c>; Record and Recording to AI
    /// need the session's recorder, and <paramref name="recorder"/> is why it is missing (null when it is there).
    /// </summary>
    public static string? Unavailable(SnipFn fn, bool tesseract, string? recorder) => fn switch
    {
        SnipFn.Text or SnipFn.AiText => tesseract ? null : Missing,
        SnipFn.Shot or SnipFn.Colour or SnipFn.AiShot => null,
        SnipFn.Record or SnipFn.AiVideo => recorder,
        _ => NotYet,
    };

    /// <summary>
    /// The text tesseract wrote: page breaks (form feeds) and carriage returns dropped, trailing space cut from each line, and blank lines
    /// at both ends removed. Empty when it read nothing.
    /// </summary>
    public static string Clean(string output)
    {
        var lines = output.Replace("\f", string.Empty, StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n')
            .Select(line => line.TrimEnd())
            .ToList();
        var first = lines.FindIndex(line => line.Length > 0);
        if (first < 0)
        {
            return string.Empty;
        }

        var last = lines.FindLastIndex(line => line.Length > 0);
        return string.Join('\n', lines.GetRange(first, last - first + 1));
    }

    /// <summary>The number of lines in <paramref name="text"/> (0 when empty).</summary>
    public static int Lines(string text) => text.Length == 0 ? 0 : text.Count(c => c == '\n') + 1;

    /// <summary>
    /// The languages <c>tesseract --list-langs</c> printed: one per line after the "List of available languages" heading, without
    /// <c>osd</c> and <c>equ</c>.
    /// </summary>
    public static IReadOnlyList<string> Languages(string output) =>
    [
        .. output.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("List of available languages", StringComparison.Ordinal) && !NotLanguages.Contains(line)),
    ];

    /// <summary>
    /// The <c>-l</c> value: every installed language joined with <c>+</c>, English first; null when none is listed (tesseract then uses
    /// its own default). No language is invented.
    /// </summary>
    public static string? LanguageArgument(IReadOnlyList<string> installed) =>
        installed.Count == 0 ? null : string.Join('+', installed.OrderBy(language => language == "eng" ? 0 : 1).ThenBy(language => language, StringComparer.Ordinal));
}
