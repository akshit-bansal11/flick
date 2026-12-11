using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Quick capture: <c>log 250 lunch</c>, <c>note ...</c>, <c>todo ...</c> go to an Obsidian daily note, a Markdown file, Notion or a
/// webhook (ADR-010), as <c>crates/features/src/capture/mod.rs</c>. <c>Query</c> reads config and parses text: one row per configured
/// target, no I/O. Everything else (files, keyring, network) happens in <c>Execute</c> off the UI thread. Text that looks like a secret is
/// blocked before it is written or sent (ADR-011). The Query-provider fill of a log line with no amount is not ported: no provider layer exists yet.
/// </summary>
internal sealed class CaptureFeature(ISecretStore secrets, Func<DateTimeOffset>? clock = null, HttpMessageHandler? handler = null, IReadOnlyList<TimeSpan>? delays = null) : IFeature
{
    private const string Blocked = "Blocked: looks like a secret";

    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.Now);
    private readonly IReadOnlyList<TimeSpan> retryDelays = delays ?? CaptureNet.WebhookDelays;
    private readonly Lock gate = new();
    private ConfigBox? config;
    private HttpClient? http;
    private (string Database, NotionSchema Schema)? notion;

    /// <inheritdoc />
    public string Id => "capture";

    /// <inheritdoc />
    public string Title => "Quick capture";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "\"log 250 lunch\", \"note ...\", \"todo ...\" go to Obsidian, a Markdown file, Notion or a webhook.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>The configured, enabled targets in a fixed order: id (<c>obsidian</c>, <c>markdown</c>, <c>notion</c>, <c>webhook.name</c>) and row title.</summary>
    public static IReadOnlyList<(string Id, string Title)> Targets(AppConfig config)
    {
        var integrations = config.Integrations;
        List<(string, string)> targets = [];
        if (integrations.Obsidian.Vault.Trim().Length > 0)
        {
            targets.Add(("obsidian", "Add to Obsidian daily note"));
        }

        if (Path.GetFileName(integrations.MarkdownFile.Trim()) is { Length: > 0 } name)
        {
            targets.Add(("markdown", $"Append to {name}"));
        }

        if (integrations.Notion.DatabaseId.Length > 0)
        {
            targets.Add(("notion", "Add to Notion"));
        }

        targets.AddRange(integrations.Webhooks.Where(hook => hook.Enabled && hook.Host.Length > 0).Select(hook => ($"webhook.{hook.Name}", $"Send to {hook.Name}")));
        return targets;
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        lock (gate)
        {
            config = ctx.Config;
            http?.Dispose();
            http = handler is null
                ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
                : new HttpClient(handler, false);
        }
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (gate)
        {
            config = null;
            http?.Dispose();
            http = null;
            notion = null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (CaptureParse.SplitKeyword(input.Text) is not { } split || split.Body.Length == 0)
        {
            return [];
        }

        var (kind, rest) = split;

        AppConfig current;
        lock (gate)
        {
            if (config is null)
            {
                return [];
            }

            current = config.Current;
        }

        if (SecretDetector.Find(rest) is not null)
        {
            return [new Item("capture:blocked", ItemKind.Capture, Blocked, "capture") { Subtitle = "Not captured. Remove the key or token from the text.", Score = 1f, Payload = new JsonObject { ["blocked"] = true } }];
        }

        var targets = Targets(current);
        if (targets.Count == 0)
        {
            return
            [
                new Item("capture:setup", ItemKind.Capture, "Set up quick capture", "capture")
                {
                    Subtitle = "Pick Obsidian, a Markdown file, Notion or a webhook",
                    Score = 1f,
                    Actions = [ActionKind.Primary],
                    Payload = new JsonObject { ["open_settings"] = "integrations" },
                },
            ];
        }

        var preview = CaptureParse.Parse(kind, rest, DateOnly.FromDateTime(now().DateTime)).Preview();
        var raw = input.Text.Trim();
        return [.. targets.Select(target => new Item($"capture:{target.Id}", ItemKind.Capture, target.Title, "capture")
        {
            Subtitle = preview,
            Score = 1f,
            Actions = [ActionKind.Primary],
            Payload = new JsonObject { ["target"] = target.Id, ["raw"] = raw },
        })];
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        var payload = item.Payload;
        if (payload?["open_settings"] is not null)
        {
            return new Outcome.Done();
        }

        AppConfig current;
        HttpClient client;
        lock (gate)
        {
            current = config?.Current ?? throw FeatureException.Other("Quick capture is off");
            client = http ?? throw FeatureException.Other("Quick capture is off");
        }

        var id = Text(payload, "target");
        var (kind, rest) = CaptureParse.SplitKeyword(Text(payload, "raw")) ?? throw FeatureException.Other("Nothing to capture");

        // The check runs before any write or send, on the text as the user typed it.
        if (payload?["blocked"] is not null || SecretDetector.Find(rest) is not null)
        {
            throw FeatureException.SecretBlocked("capture");
        }

        var local = now();
        var today = DateOnly.FromDateTime(local.DateTime);
        var parsed = CaptureParse.Parse(kind, rest, today);
        if (parsed.Text.Length == 0)
        {
            parsed = parsed with { Text = rest };
        }

        if (!Targets(current).Any(target => target.Id == id))
        {
            throw FeatureException.Other("That target is not set up");
        }

        var line = parsed.Line(TimeOnly.FromDateTime(local.DateTime));
        switch (id)
        {
            case "obsidian":
                await Task.Run(() => CaptureFiles.AppendDaily(current.Integrations.Obsidian, parsed.Date ?? today, line), cancellationToken).ConfigureAwait(false);
                break;
            case "markdown":
                await Task.Run(() => CaptureFiles.AppendMarkdown(current.Integrations.MarkdownFile, line), cancellationToken).ConfigureAwait(false);
                break;
            case "notion":
                await ToNotion(client, current, parsed, today, cancellationToken).ConfigureAwait(false);
                break;
            default:
                await ToWebhook(client, current, id, parsed, local, cancellationToken).ConfigureAwait(false);
                break;
        }

        return new Outcome.HideLauncher();
    }

    private static string Text(JsonNode? payload, string key) =>
        payload?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    // The integration secret integration.<id>@<host>, as on Windows; null when none is saved (or the id cannot name one). The string is
    // only for building the request.
    private async Task<string?> Secret(string id, string host, CancellationToken cancellationToken)
    {
        if (SecretName.Integration(id, host) is not { } name)
        {
            return null;
        }

        using var secret = await secrets.Read(name, cancellationToken).ConfigureAwait(false);
        return secret?.Reveal();
    }

    private async Task ToWebhook(HttpClient client, AppConfig current, string id, Captured parsed, DateTimeOffset local, CancellationToken cancellationToken)
    {
        var hook = current.Integrations.Webhooks.FirstOrDefault(w => w.Enabled && $"webhook.{w.Name}" == id)
            ?? throw FeatureException.Other("That webhook is not enabled");
        var url = await Secret(id, hook.Host, cancellationToken).ConfigureAwait(false) ?? throw FeatureException.Other("Add the webhook URL first");
        var body = new JsonObject { ["text"] = parsed.Text, ["fields"] = parsed.Fields(), ["time"] = local.ToString("O", System.Globalization.CultureInfo.InvariantCulture) };
        await CaptureNet.PostWebhook(client, url, hook.Host, body, retryDelays, cancellationToken).ConfigureAwait(false);
    }

    private async Task ToNotion(HttpClient client, AppConfig current, Captured parsed, DateOnly today, CancellationToken cancellationToken)
    {
        var database = current.Integrations.Notion.DatabaseId;
        var token = await Secret("notion", CaptureNet.NotionHost, cancellationToken).ConfigureAwait(false) ?? throw FeatureException.Other("Add the Notion token first");
        NotionSchema? schema;
        lock (gate)
        {
            schema = notion is { } cached && cached.Database == database ? cached.Schema : null;
        }

        if (schema is null)
        {
            schema = await CaptureNet.LoadSchema(client, CaptureNet.NotionBase, token, database, cancellationToken).ConfigureAwait(false);
            lock (gate)
            {
                notion = (database, schema);
            }
        }

        await CaptureNet.CreatePage(client, CaptureNet.NotionBase, token, schema.Page(parsed, today), cancellationToken).ConfigureAwait(false);
    }
}
