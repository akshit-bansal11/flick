namespace Flick;

/// <summary>What a card's fix button does (<c>FixKind</c> of <c>apps/desktop/src/snip/copy.ts</c>).</summary>
internal enum SnipFix
{
    /// <summary>Send again without the protected-video stop.</summary>
    Force,

    /// <summary>Send again.</summary>
    Retry,

    /// <summary>Back to selecting.</summary>
    Again,

    /// <summary>Open Settings at Providers to add one.</summary>
    Provider,

    /// <summary>Open Settings at Providers, where the failing one is.</summary>
    Providers,

    /// <summary>Open Settings at Models.</summary>
    Models,
}

/// <summary>
/// Why a snip or a typed translation did not finish: a code and the copy the card shows (what happened, then what to do). Messages never
/// carry screen content. The Windows copy, with Linux wording where the platform differs.
/// </summary>
/// <param name="Code">Stable code, such as <c>no_text</c>.</param>
/// <param name="Message">The card's text.</param>
internal sealed record SnipError(string Code, string Message)
{
    /// <summary>The Wayland screenshot portal was refused or closed. Linux wording: Windows names its own capture setting.</summary>
    public static SnipError Permission { get; } = new("permission", "The screenshot was not allowed, so the screen was not captured. Snip again and allow it.");

    /// <summary>No text was read in the area.</summary>
    public static SnipError NoText { get; } = new("no_text", "No text found in this area. Try a larger area or higher zoom.");

    /// <summary>The area is black, as protected video captures.</summary>
    public static SnipError ProtectedVideo { get; } = new("protected", "This area captured as black, which protected video does. Pause it or use a screenshot.");

    /// <summary>No provider is set up (typed Translate and the AI functions).</summary>
    public static SnipError NoProvider { get; } = new("no_provider", "This needs an AI provider. " + Brand.DisplayName + " sends nothing until you add one.");

    /// <summary>The network is down.</summary>
    public static SnipError Offline { get; } = new("offline", "You're offline. The snip was not sent. Copy text still works offline.");

    /// <summary>The selection is too small.</summary>
    public static SnipError NoSelection { get; } = new("no_selection", "Select a larger area, then try again.");

    /// <summary>The user stopped the request.</summary>
    public static SnipError Cancelled { get; } = new("cancelled", "The translation was stopped.");

    /// <summary>The capture is gone.</summary>
    public static SnipError NoCapture { get; } = new("no_capture", "The snip was closed. Snip again.");

    /// <summary>What any other failure shows when it has no message of its own.</summary>
    public static SnipError Unknown { get; } = new("unknown", "The snip did not finish. Try again.");

    /// <summary>The card's button for this error, if any.</summary>
    public SnipFix? Fix => Code switch
    {
        "no_text" => SnipFix.Again,
        "protected" => SnipFix.Force,
        "no_provider" => SnipFix.Provider,
        "provider" => SnipFix.Providers,
        "no_model" => SnipFix.Models,
        "secret_blocked" => SnipFix.Again,
        "unchecked" => SnipFix.Force,
        "offline" => SnipFix.Retry,
        _ => null,
    };

    /// <summary>The label of <paramref name="fix"/>'s button.</summary>
    public static string FixLabel(SnipFix fix) => fix switch
    {
        SnipFix.Force => "Send anyway",
        SnipFix.Retry => "Try again",
        SnipFix.Again => "Snip again",
        SnipFix.Providers => "Open Providers",
        SnipFix.Models => "Open Models",
        _ => "Set up a provider",
    };

    /// <summary>The screen could not be captured for a reason other than permission.</summary>
    public static SnipError Capture(string why) => new("capture", "Could not capture the screen: " + why);

    /// <summary>The screenshot file could not be written; nothing partial is left behind.</summary>
    public static SnipError Save(string why) => new("save", "Could not save the screenshot: " + why);

    /// <summary>The clipboard did not take the text.</summary>
    public static SnipError Copy(string why) => new("copy", "Could not copy: " + why + ".");

    /// <summary>The function cannot run in this session; <paramref name="why"/> says what to do.</summary>
    public static SnipError NotAvailable(string why) => new("not_available", why);

    /// <summary>No model reads <paramref name="what"/> (images or video) and none is picked, so an AI function sent nothing.</summary>
    public static SnipError NoModel(string what) => new("no_model", $"None of your models reads {what}. Add one in Settings > Providers or pick a model in Settings > Models.");

    /// <summary>Text recognition failed for a reason other than finding no text.</summary>
    public static SnipError Ocr(string why) => new("ocr", "Could not read the text: " + why);

    /// <summary>
    /// A hub failure as <c>no_provider</c>, <c>offline</c> or <c>provider</c> (<c>hub_error</c>): <c>all_failed</c> reports the last
    /// provider's reason instead of the generic "every provider failed".
    /// </summary>
    public static SnipError Hub(string code, string message, string? lastReason)
    {
        if (code == "no_provider")
        {
            return NoProvider;
        }

        var why = code == "all_failed" ? lastReason ?? message : message;
        return why.StartsWith("network error", StringComparison.Ordinal) ? Offline : new SnipError("provider", why);
    }
}
