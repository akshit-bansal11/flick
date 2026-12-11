using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Saved text snippets after <c>;</c>, as <c>crates/features/src/snippets</c>. Enter pastes the expanded text into the window behind the
/// bar and moves the caret to <c>{cursor}</c>. The list lives in <c>snippets.toml</c> beside <c>config.toml</c>; edits made outside the
/// app are picked up on the next query (<see cref="Prepare"/> compares the file's time stamp). Row ids are list positions
/// (<c>snip:3</c>), never snippet text; the clipboard is read only when a chosen snippet contains <c>{clipboard}</c>. No text is logged.
/// </summary>
/// <param name="path">The snippets file.</param>
/// <param name="readClipboard">The clipboard's text, null when it holds none; a <see cref="FeatureException"/> when it cannot be read at all.</param>
/// <param name="clock">Local time now; the system clock when null.</param>
/// <param name="log">Gets warnings (never snippet text).</param>
internal sealed class SnippetsFeature(string path, Func<CancellationToken, Task<string?>> readClipboard, Func<DateTime>? clock = null, Action<string>? log = null) : IFeature
{
    private const int Limit = 16;
    private const int SubtitleChars = 80;

    private readonly Lock gate = new();
    private bool active;
    private List<Snippet> list = [];

    // Each snippet's name then keywords, prepared for scoring once per load (parallel to list).
    private List<Keywords.KeywordForm[]> forms = [];
    private DateTime? stamp;

    /// <inheritdoc />
    public string Id => "snippets";

    /// <inheritdoc />
    public string Title => "Snippets";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "After `;`: paste saved text with the date, time, clipboard or a caret position filled in.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Snippets];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>The first line of <paramref name="text"/>, cut to 80 characters.</summary>
    public static string Subtitle(string text)
    {
        var newline = text.IndexOf('\n', StringComparison.Ordinal);
        var line = newline < 0 ? text : text[..newline].TrimEnd('\r');
        var builder = new StringBuilder();
        var count = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (count++ == SubtitleChars)
            {
                break;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString();
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        lock (gate)
        {
            active = true;
        }

        Reload();
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            active = false;
            list = [];
            forms = [];
            stamp = null;
        }
    }

    /// <inheritdoc />
    public async Task Prepare(Input input, CancellationToken cancellationToken)
    {
        DateTime? known;
        lock (gate)
        {
            if (!active)
            {
                return;
            }

            known = stamp;
        }

        var now = await Task.Run(Stamp, cancellationToken).ConfigureAwait(false);
        if (now is not null && now != known)
        {
            await Task.Run(Reload, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();
        lock (gate)
        {
            if (text.Length == 0)
            {
                return [.. list.Take(Limit).Select((snippet, i) => Row(i, snippet, 1000 - i))];
            }

            var query = new Keywords.QueryForm(text);

            var hits = new List<(int Index, float Score)>(Limit + 1);
            for (var i = 0; i < forms.Count; i++)
            {
                float? best = null;
                foreach (var form in forms[i])
                {
                    if (Keywords.Score(query, form) is { } score && (best is null || score > best))
                    {
                        best = score;
                        if (score >= 1.0f)
                        {
                            break;
                        }
                    }
                }

                if (best is { } found)
                {
                    TopHits.Offer(hits, Limit, i, found);
                }
            }

            var rows = new List<Item>(hits.Count);
            foreach (var (index, score) in hits)
            {
                rows.Add(Row(index, list[index], score));
            }

            return rows;
        }
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        if (item.Payload?["text"] is not JsonValue value || !value.TryGetValue<string>(out var template))
        {
            throw FeatureException.Other("no snippet text");
        }

        string? clip = null;
        if (SnippetExpand.NeedsClipboard(template))
        {
            try
            {
                clip = await readClipboard(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException and not FeatureException)
            {
                // A FeatureException already says what to do (install wl-clipboard) and passes through as it is.
                throw FeatureException.Other($"clipboard read failed: {e.GetType().Name}");
            }
        }

        var (text, caretBack) = SnippetExpand.Expand(template, (clock ?? (() => DateTime.Now))(), clip);
        return new Outcome.Paste(text, caretBack);
    }

    private static Item Row(int index, Snippet snippet, float score) =>
        new("snip:" + index.ToString(CultureInfo.InvariantCulture), ItemKind.Snippet, snippet.Name, "snippets")
        {
            Subtitle = Subtitle(snippet.Text),
            Score = score,
            Actions = [ActionKind.Primary],
            Payload = new JsonObject { ["text"] = snippet.Text },
        };

    private DateTime? Stamp() => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;

    // Reads the file (writing the examples when it is missing). A broken file keeps the previous list; its stamp is kept so it is not read
    // again on every keystroke.
    private void Reload()
    {
        var before = Stamp();
        List<Snippet>? loaded = null;
        try
        {
            var (read, skipped) = SnippetFile.LoadOrCreate(path);
            if (skipped > 0)
            {
                log?.Invoke($"snippets: {skipped} entries skipped");
            }

            loaded = read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log?.Invoke($"snippets file not loaded: {e.GetType().Name}");
        }

        List<Keywords.KeywordForm[]>? prepared = loaded?.ConvertAll(snippet =>
        {
            var words = new Keywords.KeywordForm[snippet.Keywords.Count + 1];
            words[0] = new Keywords.KeywordForm(snippet.Name);
            for (var k = 0; k < snippet.Keywords.Count; k++)
            {
                words[k + 1] = new Keywords.KeywordForm(snippet.Keywords[k]);
            }

            return words;
        });
        var after = Stamp() ?? before;
        lock (gate)
        {
            // Stop may have run while the file was read.
            if (active && loaded is not null && prepared is not null)
            {
                list = loaded;
                forms = prepared;
            }

            if (active)
            {
                stamp = after;
            }
        }
    }
}
