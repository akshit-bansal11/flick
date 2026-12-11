namespace Flick;

/// <summary>Where a typed translation is.</summary>
internal enum TranslateStatus
{
    /// <summary>Nothing sent yet: the hint shows.</summary>
    Idle,

    /// <summary>A request is in flight.</summary>
    Busy,

    /// <summary>The result is shown.</summary>
    Done,

    /// <summary>The request failed; the error shows.</summary>
    Error,
}

/// <summary>One rendering of a translation: Natural (Enter again) or Literal (Ctrl+Shift+C).</summary>
internal enum TranslatePart
{
    /// <summary>What a native speaker would write.</summary>
    Natural,

    /// <summary>Faithful and literal.</summary>
    Literal,
}

/// <summary>Translate (<c>?=</c>): one request per Enter, never per keystroke (<c>TranslateState</c> of <c>reducer.ts</c>).</summary>
internal sealed record TranslateState
{
    /// <summary>Where the request is.</summary>
    public TranslateStatus Status { get; init; }

    /// <summary>Id of the latest request; replies with another token are stale. Kept across show and hide.</summary>
    public int Token { get; init; }

    /// <summary>The text sent.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The translation, once done.</summary>
    public SnipTranslated? Result { get; init; }

    /// <summary>The error sentence, after a failure.</summary>
    public string? Error { get; init; }

    /// <summary>The error code, after a failure.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>The rendering the last copy took.</summary>
    public TranslatePart? CopiedPart { get; init; }

    /// <summary>The idle state that keeps <paramref name="token"/>.</summary>
    public static TranslateState Fresh(int token) => new() { Token = token };
}
