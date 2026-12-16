using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// <c>[features.snip]</c> with defaults filled in (<c>SnipOptions</c> of <c>crates/features/src/snip.rs</c>), every key Windows reads, so
/// one config serves both. Missing, mistyped or unknown values get defaults; old keys (<c>translate_hotkey</c>, <c>ask_hotkey</c>,
/// <c>copy_hotkey</c>, <c>text_only</c>) are ignored. Pinned by <c>vectors/snip.txt</c>.
/// </summary>
internal sealed record SnipOptions
{
    /// <summary>The language Translate and the AI prompts target by default.</summary>
    public const string DefaultLanguage = "English";

    /// <summary>The JPEG quality when none is set.</summary>
    public const int DefaultQuality = 90;

    /// <summary>Area option values, in Settings order.</summary>
    public static IReadOnlyList<string> Areas { get; } = ["rectangle", "window", "screen"];

    /// <summary>Image format option values; the first is the default. Linux writes only <see cref="SnipFiles.Formats"/>.</summary>
    public static IReadOnlyList<string> ShotFormats { get; } = ["png", "jpg", "webp", "bmp"];

    /// <summary>Text formats Copy colour writes; the first is the default.</summary>
    public static IReadOnlyList<string> ColourFormats { get; } = ["hex", "rgb", "oklch"];

    /// <summary>Sound a recording can take; the first is the default.</summary>
    public static IReadOnlyList<string> RecordSounds { get; } = ["none", "mic", "system", "both"];

    /// <summary>Recording file formats; the first is the default.</summary>
    public static IReadOnlyList<string> RecordFormats { get; } = ["mp4", "mp4-hevc", "wmv"];

    /// <summary>Target languages offered for Translate and the AI prompts' <c>{language}</c>, as on Windows.</summary>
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

    /// <summary>Each function's default hotkey, in row order; empty is unbound.</summary>
    internal static IReadOnlyList<(SnipFn Fn, string Default)> DefaultHotkeys { get; } =
    [
        (SnipFn.Text, "Alt+Shift+T"),
        (SnipFn.Shot, "Alt+Shift+S"),
        (SnipFn.Colour, "Alt+Shift+C"),
        (SnipFn.Record, "Alt+Shift+R"),
        (SnipFn.AiText, string.Empty),
        (SnipFn.AiShot, "Alt+Shift+A"),
        (SnipFn.AiVideo, string.Empty),
    ];

    private Dictionary<SnipFn, bool> On { get; init; } = new Dictionary<SnipFn, bool>();

    private Dictionary<SnipFn, string> HotkeyMap { get; init; } = new Dictionary<SnipFn, string>();

    /// <summary>The area a screenshot starts with.</summary>
    public SnipArea ShotArea { get; init; }

    /// <summary>One of <see cref="ShotFormats"/>, as stored.</summary>
    public string ShotFormat { get; init; } = "png";

    /// <summary>JPEG quality, 1 to 100.</summary>
    public int ShotQuality { get; init; } = DefaultQuality;

    /// <summary>One of <see cref="ColourFormats"/>.</summary>
    public string ColourFormat { get; init; } = "hex";

    /// <summary>The area a recording starts with.</summary>
    public SnipArea RecordArea { get; init; }

    /// <summary>One of <see cref="RecordSounds"/>.</summary>
    public string RecordSound { get; init; } = "none";

    /// <summary>One of <see cref="RecordFormats"/>.</summary>
    public string RecordFormat { get; init; } = "mp4";

    /// <summary>Text to AI's prompt; empty is the default.</summary>
    public string AiTextPrompt { get; init; } = string.Empty;

    /// <summary>Screenshot to AI's prompt; empty is the default.</summary>
    public string AiShotPrompt { get; init; } = string.Empty;

    /// <summary>The area Screenshot to AI starts with.</summary>
    public SnipArea AiShotArea { get; init; }

    /// <summary>Recording to AI's prompt; empty is the default.</summary>
    public string AiVideoPrompt { get; init; } = string.Empty;

    /// <summary>The area Recording to AI starts with.</summary>
    public SnipArea AiVideoArea { get; init; }

    /// <summary>The capture folder; empty is <c>$XDG_PICTURES_DIR/&lt;App&gt;</c>.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>The target language; any text is kept.</summary>
    public string TargetLanguage { get; init; } = DefaultLanguage;

    /// <summary>Stores one <c>[features.snip]</c> key in <paramref name="config"/>, keeping the table's other keys.</summary>
    public static void Store(AppConfig config, string key, object value)
    {
        var table = config.Features.TryGetValue("snip", out var existing) ? existing : new TomlTable();
        table[key] = value;
        config.Features["snip"] = table;
    }

    /// <summary>The options in a <c>[features.snip]</c> table.</summary>
    public static SnipOptions From(TomlTable table)
    {
        string Text(string key, string fallback) => table.TryGetValue(key, out var value) && value is string text ? text : fallback;
        string Pick(string key, IReadOnlyList<string> allowed) => table.TryGetValue(key, out var value) && value is string text && allowed.Contains(text) ? text : allowed[0];
        SnipArea Area(string key) => table.TryGetValue(key, out var value) && value is string text && SnipFns.AreaFromId(text) is { } area ? area : SnipArea.Rectangle;
        double? raw = table.TryGetValue("shot_quality", out var quality) ? quality switch
        {
            long whole => whole,
            double real when double.IsFinite(real) => real,
            _ => (double?)null,
        } : null;
        return new SnipOptions
        {
            On = SnipFns.All.ToDictionary(fn => fn, fn => table.TryGetValue(fn.Id() + "_enabled", out var value) && value is bool on ? on : !fn.IsAi()),
            HotkeyMap = DefaultHotkeys.ToDictionary(pair => pair.Fn, pair => Text(pair.Fn.Id() + "_hotkey", pair.Default)),
            ShotArea = Area("shot_area"),
            ShotFormat = Pick("shot_format", ShotFormats),
            ShotQuality = raw is { } q ? (int)Math.Clamp(Math.Round(q, MidpointRounding.AwayFromZero), 1, 100) : DefaultQuality,
            ColourFormat = Pick("colour_format", ColourFormats),
            RecordArea = Area("record_area"),
            RecordSound = Pick("record_sound", RecordSounds),
            RecordFormat = Pick("record_format", RecordFormats),
            AiTextPrompt = Text("ai_text_prompt", string.Empty),
            AiShotPrompt = Text("ai_shot_prompt", string.Empty),
            AiShotArea = Area("ai_shot_area"),
            AiVideoPrompt = Text("ai_video_prompt", string.Empty),
            AiVideoArea = Area("ai_video_area"),
            Folder = Text("folder", string.Empty),
            TargetLanguage = Text("target_language", DefaultLanguage),
        };
    }

    /// <summary>
    /// The prompt <paramref name="fn"/> sends (<c>render_prompt</c>): <paramref name="prompt"/>, or the function's default when it is empty
    /// or blank, with every <c>{language}</c> replaced by <paramref name="language"/>. Pinned by the P rows of <c>vectors/snip.txt</c>.
    /// </summary>
    public static string RenderPrompt(SnipFn fn, string prompt, string language) =>
        (prompt.Trim() is { Length: > 0 } own ? own : fn.DefaultPrompt()).Replace("{language}", language, StringComparison.Ordinal);

    /// <summary>The prompt AI function <paramref name="fn"/> sends, rendered with the target language.</summary>
    public string Prompt(SnipFn fn) => RenderPrompt(
        fn,
        fn switch
        {
            SnipFn.AiText => AiTextPrompt,
            SnipFn.AiShot => AiShotPrompt,
            SnipFn.AiVideo => AiVideoPrompt,
            _ => string.Empty,
        },
        TargetLanguage);

    /// <summary>Whether <paramref name="fn"/> is switched on.</summary>
    public bool Enabled(SnipFn fn) => On.TryGetValue(fn, out var on) ? on : !fn.IsAi();

    /// <summary><paramref name="fn"/>'s hotkey; empty is unbound.</summary>
    public string Hotkey(SnipFn fn) => HotkeyMap.TryGetValue(fn, out var key) ? key : string.Empty;

    /// <summary>The hotkeys to bind, in row order: each function that is on and has one. A function that is off binds nothing.</summary>
    public IReadOnlyList<(SnipFn Fn, string Accelerator)> Hotkeys() =>
        [.. DefaultHotkeys.Select(pair => pair.Fn).Where(fn => Enabled(fn) && Hotkey(fn).Length > 0).Select(fn => (fn, Hotkey(fn)))];
}

/// <summary>
/// Snip (<c>crates/features/src/snip.rs</c>): hotkeys that copy text from the screen, take a screenshot or copy a colour, and the matching
/// Commands rows, one per function that is on and this session offers. The feature holds no state but the config; capture, the overlay,
/// the clipboard and the capture folder live in the shell, which acts only while the feature runs. Everything works offline.
/// </summary>
/// <param name="availability">Whether this session can capture the screen.</param>
/// <param name="unavailable">Why this session cannot run a function (tesseract missing, not on Linux yet), or null when it can.</param>
/// <param name="start">Starts a function (the shell's overlay); called off the UI thread.</param>
internal sealed class SnipFeature(Availability availability, Func<SnipFn, string?> unavailable, Action<SnipFn> start) : IFeature
{
    /// <summary>The functions Linux has so far, in row order.</summary>
    public static IReadOnlyList<SnipFn> Linux { get; } = [SnipFn.Text, SnipFn.Shot, SnipFn.Colour, SnipFn.Record, SnipFn.AiText, SnipFn.AiShot, SnipFn.AiVideo];

    private const string HotkeyHelp = "Empty means no hotkey; the Commands row still works.";

    /// <summary>The help under every AI prompt.</summary>
    public const string PromptHelp = "What the model is asked. {language} becomes the Translate into language. Empty means the default.";
    private const string AreaHelp = "Rectangle and window open the overlay (Tab switches between them). Screen takes the whole monitor at once.";

    private static readonly (SnipFn Fn, string Title, string[] Keywords)[] Rows =
    [
        (SnipFn.Text, "Copy text from the screen", ["copy text", "snip", "ocr", "text"]),
        (SnipFn.Shot, "Take a screenshot", ["screenshot", "snip", "image", "capture"]),
        (SnipFn.Colour, "Copy a colour", ["pick a color", "colour", "color", "eyedropper"]),
        (SnipFn.Record, "Record the screen", ["record", "screen recording", "video"]),
        (SnipFn.AiText, "Text to AI", ["text to ai", "translate", "ai", "ocr"]),
        (SnipFn.AiShot, "Screenshot to AI", ["screenshot to ai", "translate", "ai", "image"]),
        (SnipFn.AiVideo, "Recording to AI", ["recording to ai", "record", "ai", "video"]),
    ];

    private FeatureCtx? ctx;

    /// <inheritdoc />
    public string Id => "snip";

    /// <inheritdoc />
    public string Title => "Snip";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Hotkeys that copy text from the screen, take a screenshot, copy a colour or record the screen, all offline. Optional AI functions send text, images or recordings to your model.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public Availability Availability => availability;

    /// <summary>
    /// Every key Windows has, in its order, so saving keeps them valid. The Snip page shows only the functions Linux has; the others
    /// keep their stored values.
    /// </summary>
    public SettingsSchema SettingsSchema { get; } = new(
    [
        Switch(SnipFn.Text, "Reads the text in the area with tesseract on this computer and copies it."),
        Hotkey(SnipFn.Text),
        Switch(SnipFn.Shot, "Copies the area as an image and saves it to the capture folder."),
        Hotkey(SnipFn.Shot),
        Choice("shot_area", "Area", AreaHelp + " A window shot shows whatever covers the window.", SnipOptions.Areas),
        Choice("shot_format", "Image format", "The clipboard always gets the image itself.", SnipOptions.ShotFormats),
        new Field("shot_quality", "JPEG quality", new FieldKind.Number(1, 100, 1)) { Help = "1 to 100. Used only for JPEG.", Default = JsonValue.Create(SnipOptions.DefaultQuality) },
        Switch(SnipFn.Colour, "Copies the colour of the pixel you click."),
        Hotkey(SnipFn.Colour),
        Choice("colour_format", "Colour format", "hex #1E90FF, rgb rgb(30, 144, 255) or oklch.", SnipOptions.ColourFormats),
        Switch(SnipFn.Record, "Records the screen to the capture folder, with no length limit. Press the hotkey again or Esc to stop."),
        Hotkey(SnipFn.Record),
        Choice("record_area", "Area", "Rectangle and window open the overlay (Tab switches between them). Screen starts at once.", SnipOptions.Areas),
        Choice("record_sound", "Sound", "mic is the default microphone, system is what your speakers play, both mixes them. Without the device the recording does not start.", SnipOptions.RecordSounds),
        Choice("record_format", "Video format", "mp4 (H.264) plays everywhere. mp4-hevc is smaller but needs an HEVC encoder. The file is written while recording, so a crash keeps what was recorded.", SnipOptions.RecordFormats),
        Switch(SnipFn.AiText, "Reads the text in the area on this computer, then sends that text and the prompt to the Text to AI model (Settings > Models). Nothing is sent until you run it; text that looks like a secret is never sent."),
        Hotkey(SnipFn.AiText),
        Prompt(SnipFn.AiText),
        Switch(SnipFn.AiShot, "Sends the image of the area, at full size, and the prompt to the Screenshot to AI model (Settings > Models). Nothing is sent until you run it; an image whose text looks like a secret is never sent."),
        Hotkey(SnipFn.AiShot),
        Prompt(SnipFn.AiShot),
        Choice("ai_shot_area", "Area", "Rectangle and window open the overlay (Tab switches between them). Screen sends the whole monitor at once.", SnipOptions.Areas),
        Switch(SnipFn.AiVideo, "Records like Record, then sends the whole recording, as recorded, and the prompt to the Recording to AI model (Settings > Models). A video cannot be checked for secrets. Always saved as mp4 (H.264), whatever the Record format; sound follows Record. Nothing is sent until you stop the recording."),
        Hotkey(SnipFn.AiVideo),
        Prompt(SnipFn.AiVideo),
        Choice("ai_video_area", "Area", "Rectangle and window open the overlay (Tab switches between them). Screen starts at once.", SnipOptions.Areas),
        new Field("folder", "Capture folder", new FieldKind.Path()) { Help = "Where screenshots and recordings are saved. Empty means your Pictures folder.", Default = JsonValue.Create(string.Empty) },
        Choice("target_language", "Translate into", "Used by Translate (?=) and as {language} in the AI prompts.", SnipOptions.Languages, SnipOptions.DefaultLanguage),
    ]);

    /// <inheritdoc />
    public void Start(FeatureCtx ctx) => Volatile.Write(ref this.ctx, ctx);

    /// <inheritdoc />
    public void Stop() => Volatile.Write(ref ctx, null);

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (input.Text.Trim().Length == 0)
        {
            return [];
        }

        var options = SnipOptions.From(Volatile.Read(ref ctx)?.Options(Id) ?? new TomlTable());
        var items = new List<Item>();
        foreach (var (fn, title, keywords) in Rows)
        {
            if (!options.Enabled(fn) || unavailable(fn) is not null)
            {
                continue;
            }

            var score = keywords.Prepend(title).Select(keyword => Keywords.Score(input.Text, keyword) ?? 0f).Max();
            if (score > 0)
            {
                items.Add(new Item("snip:" + fn.Id(), ItemKind.Command, title, Id)
                {
                    Subtitle = "Snip",
                    Score = score,
                    Actions = [ActionKind.Primary],
                    Payload = new JsonObject { ["fn"] = fn.Id() },
                });
            }
        }

        return items;
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary || item.Payload?["fn"] is not JsonValue value || !value.TryGetValue<string>(out var id) || SnipFns.FromId(id) is not { } fn)
        {
            throw FeatureException.Other("unsupported action");
        }

        start(fn);
        return Task.FromResult<Outcome>(new Outcome.HideLauncher());
    }

    private static Field Switch(SnipFn fn, string help) =>
        new(fn.Id() + "_enabled", fn.Label(), new FieldKind.Bool()) { Help = help, Default = JsonValue.Create(!fn.IsAi()) };

    private static Field Hotkey(SnipFn fn) =>
        new(fn.Id() + "_hotkey", "Hotkey", new FieldKind.Text("Alt+Shift+Key")) { Help = HotkeyHelp, Default = JsonValue.Create(SnipOptions.DefaultHotkeys.First(pair => pair.Fn == fn).Default) };

    private static Field Prompt(SnipFn fn) =>
        new(fn.Id() + "_prompt", "Prompt", new FieldKind.LongText(fn.DefaultPrompt())) { Help = PromptHelp, Default = JsonValue.Create(string.Empty) };

    private static Field Choice(string key, string label, string help, IReadOnlyList<string> options, string? fallback = null) =>
        new(key, label, new FieldKind.Select(options)) { Help = help, Default = JsonValue.Create(fallback ?? options[0]) };
}
