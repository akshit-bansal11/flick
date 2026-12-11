using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Links and paths (<c>crates/features/src/links/mod.rs</c>): a typed <c>http(s)</c> URL, bare domain or absolute path gets one Open row.
/// <see cref="Query"/> only parses text; it never touches the disk, the environment or the network. <see cref="Execute"/> classifies the
/// payload again and, for a path, resolves links to the real file first. Folders and allowlisted document types open themselves; any other
/// file opens its folder, so a typed path never starts a program. Targets go to <c>xdg-open</c> as one argument, never as a command line.
/// </summary>
/// <param name="launcher">Runs <c>xdg-open</c>.</param>
/// <param name="home">The user's home folder, for <c>~</c> and <c>$HOME</c>.</param>
internal sealed class LinksFeature(IProcessLauncher launcher, string home) : IFeature
{
    /// <summary>Shown when a typed path cannot be resolved.</summary>
    public const string MissingMessage = "That path does not exist";

    /// <inheritdoc />
    public string Id => "links";

    /// <inheritdoc />
    public string Title => "Links and paths";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Typed links and paths get an Open row.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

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
        if (LinkClassifier.Classify(input.Text, home) is not { } target)
        {
            return [];
        }

        // No disk access here: a name that is not a safe document is a folder, or a file whose folder opens; either way a folder opens.
        var verb = !target.IsUrl && !LinkClassifier.IsSafeDocument(target.Text) ? "Open folder" : "Open";
        return
        [
            new Item($"links:{target.Text}", ItemKind.Command, $"{verb} {target.Text}", "links")
            {
                Subtitle = target.IsUrl ? "Link" : "Path",
                Score = 1f,
                Actions = [ActionKind.Primary],
                Payload = new JsonObject { ["target"] = target.Text, ["type"] = target.Kind },
            },
        ];
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        // Never trust the payload: classify it again and require the same type.
        var raw = item.Payload?["target"] is JsonValue rawValue && rawValue.TryGetValue<string>(out var text) ? text : null;
        var kind = item.Payload?["type"] is JsonValue kindValue && kindValue.TryGetValue<string>(out var type) ? type : null;
        if (raw is null || LinkClassifier.Classify(raw, home) is not { } target || target.Kind != kind)
        {
            throw FeatureException.Other("not a link or path");
        }

        // User text (the URL or path) never goes into an error: errors reach the UI and the logs.
        if (target.IsUrl)
        {
            return launcher.Start(["xdg-open", target.Text], null) is null
                ? Task.FromResult<Outcome>(new Outcome.HideLauncher())
                : throw FeatureException.Other("Could not open that link");
        }

        var opens = Resolve(target.Text) ?? throw FeatureException.Other(MissingMessage);
        return launcher.Start(["xdg-open", opens], null) is null
            ? Task.FromResult<Outcome>(new Outcome.HideLauncher())
            : throw FeatureException.Other("Could not open that path");
    }

    /// <summary>
    /// What to open for <paramref name="path"/>: its real location (a link followed to its final target), the folder or document itself, or the
    /// folder holding any other file. Null when it does not exist.
    /// </summary>
    internal static string? Resolve(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            var real = info.LinkTarget is null ? info.FullName : info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            if (real is null)
            {
                return null;
            }

            var isDirectory = Directory.Exists(real);
            return isDirectory || File.Exists(real) ? LinkClassifier.OpenTarget(real, isDirectory) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A link loop or a folder that cannot be read.
            return null;
        }
    }
}
