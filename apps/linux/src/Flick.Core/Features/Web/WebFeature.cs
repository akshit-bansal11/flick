using System.Collections;
using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>Web shortcuts: <c>&lt;keyword&gt; &lt;text&gt;</c> opens a URL template with <c>{q}</c> filled in, as <c>crates/features/src/web/mod.rs</c>.</summary>
internal sealed class WebFeature(IProcessLauncher launcher) : IFeature
{
    private WebShortcuts shortcuts = WebShortcuts.Defaults;

    /// <inheritdoc />
    public string Id => "web";

    /// <inheritdoc />
    public string Title => "Web shortcuts";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "A keyword plus text opens a URL template with {q}.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        new Field("shortcuts", "Shortcuts", new FieldKind.KeyedList([new Column("keyword", "Keyword"), new Column("title", "Title"), new Column("url", "URL")]))
        {
            Help = "Keyword, title and an http(s) URL containing {q}. Order is kept.",
            Default = new JsonArray(WebShortcuts.Builtin.Select(row => (JsonNode)new JsonObject { ["keyword"] = row.Keyword, ["title"] = row.Title, ["url"] = row.Url }).ToArray()),
            Restart = true,
        },
    ]);

    /// <summary>The title of the first shortcut, for the plain-text "Search &lt;title&gt;" row; null with no shortcuts.</summary>
    public string? FallbackTitle => Volatile.Read(ref shortcuts).All is { Count: > 0 } all ? all[0].Title : null;

    /// <summary>The row for the first shortcut and <paramref name="text"/>, id <c>web:fallback</c>; null for blank text. Opening goes through <see cref="Execute"/>.</summary>
    public Item? FallbackItem(string text) => Volatile.Read(ref shortcuts).FallbackItem(text);

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var options = ctx.Options("web");
        SchemaCheck.Validate(SettingsSchema, options);
        Volatile.Write(ref shortcuts, options.TryGetValue("shortcuts", out var raw) && raw is IEnumerable and not string and not TomlTable
            ? WebShortcuts.FromRows(Rows((IEnumerable)raw))
            : WebShortcuts.Defaults);
    }

    /// <inheritdoc />
    public void Stop() => Volatile.Write(ref shortcuts, WebShortcuts.Defaults);

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input) => Volatile.Read(ref shortcuts).Query(input);

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        var url = item.Payload?["url"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;
        if (!url.StartsWith("http://", StringComparison.Ordinal) && !url.StartsWith("https://", StringComparison.Ordinal))
        {
            throw FeatureException.Other("item has no URL");
        }

        // The error never carries the URL: it holds the user's search text.
        return launcher.Start(["xdg-open", url], null) is { } error
            ? throw FeatureException.Other($"Could not open that link ({error})")
            : Task.FromResult<Outcome>(new Outcome.HideLauncher());
    }

    private static IEnumerable<(string Keyword, string Title, string Url)> Rows(IEnumerable raw)
    {
        foreach (var row in raw.OfType<TomlTable>())
        {
            string Cell(string key) => row.TryGetValue(key, out var cell) && cell is string text ? text : string.Empty;

            // The default config names the column "name"; the Features page calls it "title". Either reads.
            yield return (Cell("keyword"), Cell("title").Length > 0 ? Cell("title") : Cell("name"), Cell("url"));
        }
    }
}
