namespace Flick;

/// <summary>
/// What a snip does once the area is chosen (<c>SnipMode</c> of <c>crates/features/src/snip.rs</c>), in tab order. Copy text is not here:
/// Linux has no system OCR, so it is hidden (PLAN-linux, Fixed design).
/// </summary>
internal enum SnipMode
{
    /// <summary>Translate the snip with a provider.</summary>
    Translate,

    /// <summary>Attach the snip to an Ask question.</summary>
    Ask,

    /// <summary>Pick a pixel's colour.</summary>
    Colour,

    /// <summary>Copy or save the image only.</summary>
    Image,
}

/// <summary>Names and order of <see cref="SnipMode"/>.</summary>
internal static class SnipModes
{
    /// <summary>Every mode in tab order.</summary>
    public static IReadOnlyList<SnipMode> All { get; } = [SnipMode.Translate, SnipMode.Ask, SnipMode.Colour, SnipMode.Image];

    /// <summary>The mode's id in config and payloads, as on Windows.</summary>
    public static string Id(this SnipMode mode) => mode switch
    {
        SnipMode.Translate => "translate",
        SnipMode.Ask => "ask",
        SnipMode.Colour => "colour",
        _ => "image",
    };

    /// <summary>The mode with this id, or null.</summary>
    public static SnipMode? FromId(string id) => id switch
    {
        "translate" => SnipMode.Translate,
        "ask" => SnipMode.Ask,
        "colour" => SnipMode.Colour,
        "image" => SnipMode.Image,
        _ => null,
    };

    /// <summary>Name of the mode's hotkey in Settings and in clash messages.</summary>
    public static string Label(this SnipMode mode) => mode switch
    {
        SnipMode.Translate => "Translate",
        SnipMode.Ask => "Ask about this snip",
        SnipMode.Colour => "Pick colour",
        _ => "Snip an image",
    };

    /// <summary>Name of the mode on the overlay (<c>MODE_LABEL</c> of <c>apps/desktop/src/snip/types.ts</c>).</summary>
    public static string OverlayLabel(this SnipMode mode) => mode switch
    {
        SnipMode.Ask => "Ask about this",
        SnipMode.Image => "Copy image",
        _ => mode.Label(),
    };

    /// <summary>The mode after this one in tab order, or before it with <paramref name="back"/>, wrapping.</summary>
    public static SnipMode Cycled(this SnipMode mode, bool back)
    {
        var at = Math.Max(0, IndexOf(mode));
        return All[(at + (back ? All.Count - 1 : 1)) % All.Count];
    }

    private static int IndexOf(SnipMode mode)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i] == mode)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>What a card's fix button does (<c>FixKind</c> of <c>apps/desktop/src/snip/copy.ts</c>).</summary>
internal enum SnipFix
{
    /// <summary>Send again without the protected-video stop.</summary>
    Force,

    /// <summary>Send again.</summary>
    Retry,

    /// <summary>Back to selecting.</summary>
    Again,

    /// <summary>Open Settings at Providers.</summary>
    Provider,
}

/// <summary>
/// Why a snip did not finish: a code and the copy the card shows (what happened, then what to do). Messages never carry screen content.
/// The Windows copy, with Linux wording where the platform differs.
/// </summary>
/// <param name="Code">Stable code, such as <c>protected</c>.</param>
/// <param name="Message">The card's text.</param>
internal sealed record SnipError(string Code, string Message)
{
    /// <summary>The Wayland screenshot portal was refused or closed. Linux wording: Windows names its own capture setting.</summary>
    public static SnipError Permission { get; } = new("permission", "The screenshot was not allowed, so the screen was not captured. Snip again and allow it.");

    /// <summary>The model read no text in the image.</summary>
    public static SnipError NoText { get; } = new("no_text", "No text found in this area. Try a larger area or higher zoom.");

    /// <summary>The area is black, as protected video captures.</summary>
    public static SnipError ProtectedVideo { get; } = new("protected", "This area captured as black, which protected video does. Pause it or use a screenshot.");

    /// <summary>No provider is set up.</summary>
    public static SnipError NoProvider { get; } = new("no_provider", "Translate needs an AI provider. " + Brand.DisplayName + " sends nothing until you add one.");

    /// <summary>The network is down. Linux wording: Copy text, which Windows names, is not on Linux.</summary>
    public static SnipError Offline { get; } = new("offline", "You're offline. The snip was not sent. Copy image and Save PNG still work offline.");

    /// <summary>The model cannot read images, and Linux has no recognised text to send instead (PLAN-linux, Fixed design).</summary>
    public static SnipError NoVision { get; } = new("no_vision", "This model cannot read images. Choose a vision model in Settings, Providers.");

    /// <summary>Ask is off.</summary>
    public static SnipError ModeDisabled { get; } = new("mode_disabled", "Ask is off, so the snip was not attached. Turn on Ask in Settings, Prefixes, then snip again.");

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
        "no_provider" or "no_vision" => SnipFix.Provider,
        "offline" => SnipFix.Retry,
        _ => null,
    };

    /// <summary>The label of <paramref name="fix"/>'s button.</summary>
    public static string FixLabel(SnipFix fix) => fix switch
    {
        SnipFix.Force => "Send anyway",
        SnipFix.Retry => "Try again",
        SnipFix.Again => "Snip again",
        _ => "Set up a provider",
    };

    /// <summary>The screen could not be captured for a reason other than permission.</summary>
    public static SnipError Capture(string why) => new("capture", "Could not capture the screen: " + why);

    /// <summary>The PNG could not be written.</summary>
    public static SnipError Save(string why) => new("save", "Could not save the PNG: " + why);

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
