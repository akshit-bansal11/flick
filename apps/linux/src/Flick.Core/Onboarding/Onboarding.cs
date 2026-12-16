namespace Flick;

/// <summary>Which real hotkey a tour step shows in place of its fixed keys.</summary>
internal enum TourHotkey
{
    /// <summary>The step shows its own keys.</summary>
    None,

    /// <summary>The launcher hotkey.</summary>
    Launcher,

    /// <summary>The Explain this hotkey.</summary>
    Explain,
}

/// <summary>One tour card.</summary>
/// <param name="Id">Stable id (the Windows step id).</param>
/// <param name="Title">Card title.</param>
/// <param name="Body">Card text.</param>
/// <param name="Keys">Key caps shown on the card.</param>
/// <param name="Hotkey">The configured hotkey to show instead of the fixed keys.</param>
internal sealed record TourStep(string Id, string Title, string Body, IReadOnlyList<string> Keys, TourHotkey Hotkey = TourHotkey.None);

/// <summary>A local model server first run offers (<c>Detect.tsx</c>).</summary>
/// <param name="Id">Provider preset id.</param>
/// <param name="Label">Radio label.</param>
/// <param name="Hint">The models it reported.</param>
internal sealed record ServerOffer(string Id, string Label, string Hint);

/// <summary>
/// First run and the tour, as <c>apps/desktop/src/firstrun</c> and <c>apps/desktop/src/tour/steps.ts</c>: the decisions, kept out of the
/// windows. First run offers the local servers detection found and enables only the one the user picks; it never switches the Ask mode on.
/// The tour is the Windows step list in Linux words, stepped with the keyboard; it has no sample launcher, so steps do not check
/// themselves off.
/// </summary>
internal static class Onboarding
{
    /// <summary>What the Ask step says when no local server answered.</summary>
    public const string NoneFound = "No local server found. Commands, apps and files work without one. You can connect a model later in Settings.";

    /// <summary>The tour, in order. The Ask and mode-tab steps name the keys as they are bound now.</summary>
    public static IReadOnlyList<TourStep> Steps => BuildSteps();

    private static List<TourStep> BuildSteps()
    {
        var model = Shortcuts.KeysOf("model") ?? "Ctrl+T";
        var effort = Shortcuts.KeysOf("effort") ?? "Shift+Tab";
        var tabPrev = Shortcuts.KeysOf("tabPrev") ?? "Ctrl+Shift+Tab";
        return
        [
            new("open", "Open the bar", "Press your hotkey from anywhere and the bar appears. Try it once the tour is over.", [], TourHotkey.Launcher),
            new("plain", "Type anything", "Type without a prefix to search apps and commands. An empty bar lists your recent picks. The last rows search files, the web or ask.", []),
            new("find", "/ Open apps and files", "Find apps, files and folders. Enter opens one, Ctrl+Enter shows it in the file manager.", ["/", "Enter", "Ctrl+Enter"]),
            new("commands", "> Commands", "Lock the screen, end a process, free a port. Type lock, then press Enter to run it.", [">", "Enter"]),
            new("calc", "= Calc", "Math, units, currency and time zones. Type 5 km to mi, then press Enter to copy the answer.", ["=", "Enter"]),
            new("ask", "? Ask", $"Ask your own AI. {model} switches the model, {effort} the effort, Enter asks. Nothing is sent from this tour.", ["?", model, effort, "Enter"]),
            new("explain", "Explain this", "Select text in any app, then press the Explain hotkey. You see the captured text before anything is sent. X11 only.", [], TourHotkey.Explain),
            new("snip", "Snip the screen", "Copy text (Alt+Shift+T, with tesseract installed) reads text on screen, offline. Screenshot (Alt+Shift+S) copies and saves an image. Copy colour (Alt+Shift+C) copies a pixel's colour. Record (Alt+Shift+R, with ffmpeg on X11 or GStreamer on Wayland) records the screen. The AI functions are optional and off. Change the keys in Settings > Snip.", ["Alt+Shift+T", "Alt+Shift+S", "Alt+Shift+C", "Alt+Shift+R"]),
            new("around", "Getting around", $"Backspace on an empty bar leaves a mode. Ctrl+Tab and {tabPrev} switch mode tabs. Ctrl+1 jumps to Open. F1 lists every shortcut and Esc steps back: close, clear, hide.", ["Backspace", "Ctrl+1", "F1"]),
            new("themes", "Themes", "In the bar, > theme opens a quick pick and the bar restyles on the spot. Settings > Appearance has more.", []),
            new("done", "You are set", "Press the hotkey any time and pick a prefix. Find this tour again in Settings > General.", ["/", ">", "=", "?"]),
        ];
    }

    /// <summary>The step after <paramref name="step"/>; null when it was the last (the tour ends).</summary>
    public static int? Next(int step) => step >= Steps.Count - 1 ? null : step + 1;

    /// <summary>The step before <paramref name="step"/>, never below the first.</summary>
    public static int Previous(int step) => Math.Max(0, step - 1);

    /// <summary>The local servers that answered, as radios: Windows' titles, and the models they listed.</summary>
    public static List<ServerOffer> Offers(IReadOnlyList<DetectedServer> found) =>
    [
        .. found.Select(server => new ServerOffer(
            server.PresetId,
            server.PresetId switch
            {
                "ollama" => "Ollama",
                "lmstudio" => "LM Studio",
                "llamacpp" => "llama.cpp server",
                _ => server.PresetId,
            },
            server.Models.Count == 0 ? "No models listed" : string.Join(", ", server.Models))),
    ];

    /// <summary>
    /// Moves the pick from <paramref name="previous"/> to <paramref name="next"/> (null is "Skip, keep Ask off"): the new provider is enabled,
    /// then the old one is turned off. The Ask mode switch is never touched.
    /// </summary>
    public static void Choose(string? previous, string? next, AppConfig config)
    {
        if (next == previous)
        {
            return;
        }

        if (next is not null)
        {
            ProviderSettings.Apply(new ProviderPatch(Enabled: true), next, config);
        }

        if (previous is not null)
        {
            ProviderSettings.Apply(new ProviderPatch(Enabled: false), previous, config);
        }
    }
}
