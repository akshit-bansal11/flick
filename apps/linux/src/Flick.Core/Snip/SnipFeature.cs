using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// <c>[features.snip]</c> with defaults filled in (<c>SnipOptions</c> of <c>crates/features/src/snip.rs</c>). Linux has no Copy text
/// hotkey and no "Send as text only" (there is no OCR text to send), so neither is read.
/// </summary>
internal sealed record SnipOptions(IReadOnlyList<(SnipMode Mode, string Accelerator)> Hotkeys, string TargetLanguage)
{
    /// <summary>The language Translate targets by default.</summary>
    public const string DefaultLanguage = "English";

    /// <summary>Target languages offered for Translate, as on Windows.</summary>
    public static IReadOnlyList<string> Languages { get; } =
    [
        "Arabic",
        "Bengali",
        "Bulgarian",
        "Catalan",
        "Chinese (Simplified)",
        "Chinese (Traditional)",
        "Croatian",
        "Czech",
        "Danish",
        "Dutch",
        "English",
        "Filipino",
        "Finnish",
        "French",
        "German",
        "Greek",
        "Gujarati",
        "Hebrew",
        "Hindi",
        "Hungarian",
        "Indonesian",
        "Italian",
        "Japanese",
        "Kannada",
        "Korean",
        "Malay",
        "Malayalam",
        "Marathi",
        "Norwegian",
        "Persian",
        "Polish",
        "Portuguese (Brazil)",
        "Portuguese (Portugal)",
        "Punjabi",
        "Romanian",
        "Russian",
        "Serbian",
        "Slovak",
        "Spanish",
        "Swahili",
        "Swedish",
        "Tamil",
        "Telugu",
        "Thai",
        "Turkish",
        "Ukrainian",
        "Urdu",
        "Vietnamese",
    ];

    /// <summary>(key, mode, default) of the hotkey fields Linux shows.</summary>
    internal static IReadOnlyList<(string Key, SnipMode Mode, string Default)> HotkeyFields { get; } =
    [
        // Not Windows' Ctrl+Alt+T: on Ubuntu, GNOME and most desktops that opens a terminal.
        ("translate_hotkey", SnipMode.Translate, "Ctrl+Alt+Shift+T"),
        ("ask_hotkey", SnipMode.Ask, "Ctrl+Alt+A"),
        ("colour_hotkey", SnipMode.Colour, string.Empty),
    ];

    /// <summary>The options in a <c>[features.snip]</c> table; missing or mistyped keys get defaults.</summary>
    public static SnipOptions From(TomlTable table) => new(
        [.. HotkeyFields.Select(field => (field.Mode, table.TryGetValue(field.Key, out var value) && value is string text ? text : field.Default))],
        table.TryGetValue("target_language", out var language) && language is string name ? name : DefaultLanguage);
}

/// <summary>
/// Snip (<c>crates/features/src/snip.rs</c>): hotkeys that translate the screen, ask about it, pick a colour or snip an image, and the
/// matching Commands rows. The feature holds no state; the shell acts on the hotkeys only while the registry runs it; capture, the overlay and the
/// clipboard live in the shell. Translate and Ask send nothing without a provider. Not available where nothing can capture the screen.
/// </summary>
/// <param name="availability">Whether this session can capture the screen.</param>
/// <param name="start">Starts a snip in a mode (the shell's overlay); called off the UI thread.</param>
internal sealed class SnipFeature(Availability availability, Action<SnipMode> start) : IFeature
{
    private static readonly (SnipMode Mode, string Title, string[] Keywords)[] Rows =
    [
        (SnipMode.Translate, "Translate the screen", ["translate", "snip"]),
        (SnipMode.Ask, "Ask about the screen", ["ask about", "snip", "screenshot"]),
        (SnipMode.Colour, "Pick a colour", ["pick a color", "colour", "color", "eyedropper"]),
        (SnipMode.Image, "Snip an image", ["snip", "screenshot", "image"]),
    ];

    /// <inheritdoc />
    public string Id => "snip";

    /// <inheritdoc />
    public string Title => "Snip";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Hotkeys that translate the screen, ask about it, pick a colour or snip an image.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public Availability Availability => availability;

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        .. SnipOptions.HotkeyFields.Select(field => new Field(field.Key, field.Mode.Label(), new FieldKind.Text("Ctrl+Alt+Key"))
        {
            Help = "Empty means no hotkey; the Commands row still works.",
            Default = JsonValue.Create(field.Default),
        }),
        new Field("target_language", "Translate into", new FieldKind.Select(SnipOptions.Languages))
        {
            Default = JsonValue.Create(SnipOptions.DefaultLanguage),
        },
    ]);

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
    }

    /// <inheritdoc />
    public void Stop()
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (input.Text.Trim().Length == 0)
        {
            return [];
        }

        var items = new List<Item>();
        foreach (var (mode, title, keywords) in Rows)
        {
            var score = keywords.Prepend(title).Select(keyword => Keywords.Score(input.Text, keyword) ?? 0f).Max();
            if (score > 0)
            {
                items.Add(new Item("snip:" + mode.Id(), ItemKind.Command, title, Id)
                {
                    Subtitle = "Snip",
                    Score = score,
                    Actions = [ActionKind.Primary],
                    Payload = new JsonObject { ["mode"] = mode.Id() },
                });
            }
        }

        return items;
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary || item.Payload?["mode"] is not JsonValue value || !value.TryGetValue<string>(out var id) || SnipModes.FromId(id) is not { } mode)
        {
            throw FeatureException.Other("unsupported action");
        }

        start(mode);
        return Task.FromResult<Outcome>(new Outcome.HideLauncher());
    }
}
