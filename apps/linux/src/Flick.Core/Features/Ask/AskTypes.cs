namespace Flick;

/// <summary>Where the current ask is.</summary>
internal enum AskStatus
{
    /// <summary>Nothing asked yet, or cancelled.</summary>
    Idle,

    /// <summary>Waiting for, or receiving, the answer.</summary>
    Streaming,

    /// <summary>The answer is complete.</summary>
    Done,

    /// <summary>The ask failed; <see cref="QueryState.Error"/> says why.</summary>
    Error,
}

/// <summary>The Ask view's state (<c>QueryState</c> in <c>apps/desktop/src/launcher/reducer.ts</c>).</summary>
internal sealed record QueryState
{
    /// <summary>Where the ask is.</summary>
    public AskStatus Status { get; init; }

    /// <summary>The answer so far: untrusted model output, shown as text and never acted on.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Id of the provider answering.</summary>
    public string? Provider { get; init; }

    /// <summary>Model answering.</summary>
    public string? Model { get; init; }

    /// <summary>The error shown, without secrets or response bodies.</summary>
    public string? Error { get; init; }

    /// <summary>The error's code, for example <c>no_provider</c>.</summary>
    public string? ErrorCode { get; init; }

    /// <summary>True while the model reasons and no text has come.</summary>
    public bool Thinking { get; init; }

    /// <summary>The chosen effort: <see cref="Flick.Thinking.Auto"/> or a level.</summary>
    public string Effort { get; init; } = Flick.Thinking.Auto;
}

/// <summary>One model of an enabled provider that Ctrl+T can pick (<c>ThinkingMode</c> of <c>commands/providers.rs</c>).</summary>
/// <param name="Id"><c>provider/model</c>.</param>
/// <param name="ProviderId">Provider id.</param>
/// <param name="ProviderLabel">Provider title.</param>
/// <param name="Model">Model name.</param>
/// <param name="Local">True for a server on this machine.</param>
/// <param name="Efforts">Effort levels the model takes; empty when it has no reasoning control.</param>
internal sealed record ThinkingMode(string Id, string ProviderId, string ProviderLabel, string Model, bool Local, IReadOnlyList<string> Efforts);

/// <summary>Thinking modes and efforts (<c>commands/providers.rs</c> and <c>apps/desktop/src/query/effort.ts</c>).</summary>
internal static class Thinking
{
    /// <summary>No effort parameter is sent.</summary>
    public const string Auto = "auto";

    // Levels offered when the model's own list is unknown.
    private static readonly string[] DefaultEfforts = ["low", "medium", "high"];

    /// <summary>One mode per model of each enabled provider, in fallback order; blank and repeated models are skipped.</summary>
    public static List<ThinkingMode> Modes(ProvidersConfig config)
    {
        List<ThinkingMode> modes = [];
        foreach (var id in config.Order)
        {
            if (!config.Entries.TryGetValue(id, out var entry) || !entry.Enabled)
            {
                continue;
            }

            var preset = ProviderPresets.Find(id) ?? ProviderPresets.Find("custom")!;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (var raw in entry.Models.Prepend(entry.Model))
            {
                var model = raw.Trim();
                if (model.Length == 0 || !seen.Add(model))
                {
                    continue;
                }

                IReadOnlyList<string> efforts = DefaultEfforts;
                if (!preset.SupportsEffort)
                {
                    efforts = [];
                }
                else if (entry.Efforts.TryGetValue(model, out var listed))
                {
                    efforts = listed;
                }

                modes.Add(new ThinkingMode($"{id}/{model}", id, preset.Title, model, preset.Group == ProviderGroup.Local, efforts));
            }
        }

        return modes;
    }

    /// <summary>The stored mode when it still exists, else the first; null when there are none.</summary>
    public static string? Selected(string? stored, IReadOnlyList<ThinkingMode> modes) =>
        (modes.FirstOrDefault(m => m.Id == stored) ?? (modes.Count > 0 ? modes[0] : null))?.Id;

    /// <summary>The mode with <paramref name="id"/>, else the first one (the ask path falls back the same way).</summary>
    public static ThinkingMode? Pick(IReadOnlyList<ThinkingMode> modes, string? id) => modes.FirstOrDefault(m => m.Id == id) ?? (modes.Count > 0 ? modes[0] : null);

    /// <summary>The stored level when the model supports it, else <see cref="Auto"/>.</summary>
    public static string Effective(IReadOnlyList<string> efforts, string stored) => efforts.Contains(stored) ? stored : Auto;

    /// <summary>The next of <see cref="Auto"/> and the model's levels, wrapping; null when the model has no levels.</summary>
    public static string? Next(IReadOnlyList<string> efforts, string stored)
    {
        if (efforts.Count == 0)
        {
            return null;
        }

        List<string> cycle = [Auto, .. efforts];
        return cycle[(cycle.IndexOf(Effective(efforts, stored)) + 1) % cycle.Count];
    }
}
