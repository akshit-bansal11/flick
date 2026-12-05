using System.Text.Json.Nodes;

namespace Flick;

/// <summary>A command for the current media player.</summary>
internal enum MediaCmd
{
    /// <summary>Toggle.</summary>
    PlayPause,

    /// <summary>Play.</summary>
    Play,

    /// <summary>Pause.</summary>
    Pause,

    /// <summary>Next track.</summary>
    Next,

    /// <summary>Previous track.</summary>
    Previous,

    /// <summary>Stop.</summary>
    Stop,
}

/// <summary>What a player is doing.</summary>
internal enum PlaybackState
{
    /// <summary>Playing.</summary>
    Playing,

    /// <summary>Paused.</summary>
    Paused,

    /// <summary>Stopped.</summary>
    Stopped,
}

/// <summary>The current track.</summary>
internal sealed record NowPlaying(string Title, string Artist, PlaybackState State);

/// <summary>Talks to the media players. The Linux shell uses MPRIS over the session bus; tests use a fake. Never throws: a bus that fails answers "no player".</summary>
internal interface IMediaBackend
{
    /// <summary>Sends <paramref name="command"/> to the player in use. False when no player is active.</summary>
    Task<bool> Control(MediaCmd command, CancellationToken cancellationToken);

    /// <summary>The track of the player in use; null when no player is active.</summary>
    Task<NowPlaying?> Current(CancellationToken cancellationToken);
}

/// <summary>What the typed text asks for.</summary>
internal abstract record MediaAsk
{
    /// <summary>Send a command to the current player.</summary>
    public sealed record Send(MediaCmd Command) : MediaAsk;

    /// <summary>Show the current track.</summary>
    public sealed record Track : MediaAsk;

    /// <summary><c>play &lt;q&gt; on spotify</c>.</summary>
    public sealed record OnSpotify(string Query) : MediaAsk;

    /// <summary><c>play &lt;q&gt; on youtube</c>.</summary>
    public sealed record OnYouTube(string Query) : MediaAsk;
}

/// <summary>
/// Media controls: play, pause, next, previous, stop and now playing on any MPRIS player, plus <c>play &lt;q&gt; on spotify|youtube</c> search links,
/// as <c>crates/features/src/media/mod.rs</c>. <c>query()</c> only parses; the player is asked in <c>Execute</c>, so nothing runs while the feature
/// is on. The Spotify Web API rows (queue, like, devices, playlist) and the YouTube first-result lookup belong to the integrations step.
/// </summary>
internal sealed class MediaFeature(IMediaBackend backend, IProcessLauncher launcher) : IFeature
{
    private static readonly string[] Verbs = ["play", "pause", "next", "previous", "stop"];

    /// <inheritdoc />
    public string Id => "media";

    /// <inheritdoc />
    public string Title => "Media controls";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "play, pause, next, previous, now playing; \"play <song> on spotify|youtube\".";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>Parses the query text. Pure; no I/O.</summary>
    public static MediaAsk? Parse(string text)
    {
        var typed = text.Trim();
        switch (typed.ToLowerInvariant())
        {
            case "play":
                return new MediaAsk.Send(MediaCmd.Play);
            case "pause":
                return new MediaAsk.Send(MediaCmd.Pause);
            case "next":
                return new MediaAsk.Send(MediaCmd.Next);
            case "previous" or "prev":
                return new MediaAsk.Send(MediaCmd.Previous);
            case "stop":
                return new MediaAsk.Send(MediaCmd.Stop);
            case "now playing" or "np":
                return new MediaAsk.Track();
            default:
                break;
        }

        // A single mistyped verb ("plya", "pasue"); tried again as the verb itself.
        if (Words.FirstWhiteSpace(typed) < 0 && Keywords.FuzzyPick(typed.ToLowerInvariant(), Verbs) is { } verb)
        {
            return Parse(verb);
        }

        if (typed.Length < 5 || !typed.AsSpan(0, 5).Equals("play ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var body = typed[5..].Trim();
        foreach (var (suffix, onSpotify) in new[] { (" on spotify", true), (" on youtube", false) })
        {
            if (body.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                var query = body[..^suffix.Length].Trim();
                if (query.Length == 0)
                {
                    return null;
                }

                return onSpotify ? new MediaAsk.OnSpotify(query) : new MediaAsk.OnYouTube(query);
            }
        }

        return null;
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
    }

    /// <inheritdoc />
    public void Stop()
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input) => Parse(input.Text) switch
    {
        MediaAsk.Send(var command) => [Row($"media:{CommandName(command)}", CommandTitle(command), "Current media player", new JsonObject { ["cmd"] = CommandName(command) })],
        MediaAsk.Track => [Row("media:now", "Now playing", "Show the current track", new JsonObject { ["now"] = true })],
        MediaAsk.OnSpotify(var query) => [Row($"media:spotify:{query}", $"Search Spotify for {query}", "Opens the Spotify app", new JsonObject { ["url"] = "spotify:search:" + Uri.EscapeDataString(query) })],
        MediaAsk.OnYouTube(var query) => [Row($"media:youtube:{query}", $"Search YouTube for {query}", "Opens your browser", new JsonObject { ["url"] = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query) })],
        _ => [],
    };

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        if (Text(item, "url") is { } url)
        {
            if (!url.StartsWith("https://", StringComparison.Ordinal) && !url.StartsWith("spotify:", StringComparison.Ordinal))
            {
                throw FeatureException.Other("item has no link");
            }

            // The error never carries the link: it holds the user's search text.
            return launcher.Start(["xdg-open", url], null) is { } error ? throw FeatureException.Other($"Could not open that link ({error})") : new Outcome.HideLauncher();
        }

        if (Text(item, "cmd") is { } name && FromName(name) is { } command)
        {
            return await backend.Control(command, cancellationToken).ConfigureAwait(false)
                ? new Outcome.HideLauncher()
                : throw FeatureException.Other("No media player is active");
        }

        var track = await backend.Current(cancellationToken).ConfigureAwait(false) ?? throw FeatureException.Other("No media player is active");
        var state = track.State switch
        {
            PlaybackState.Playing => "Playing",
            PlaybackState.Paused => "Paused",
            _ => "Stopped",
        };
        var subtitle = string.Join(" · ", new[] { track.Artist, state }.Where(part => part.Length > 0));
        return new Outcome.ShowItems([Row("media:track", track.Title, subtitle, null) with { Actions = [] }]);
    }

    private static string? Text(Item item, string key) => item.Payload?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static Item Row(string id, string title, string subtitle, JsonObject? payload) =>
        new(id, ItemKind.Media, title, "media")
        {
            Subtitle = subtitle,
            Score = 1.0f,
            Actions = [ActionKind.Primary],
            Payload = payload,
        };

    private static MediaCmd? FromName(string name) => Enum.GetValues<MediaCmd>().Select(c => (MediaCmd?)c).FirstOrDefault(c => CommandName(c!.Value) == name);

    private static string CommandName(MediaCmd command) => command switch
    {
        MediaCmd.PlayPause => "playpause",
        MediaCmd.Play => "play",
        MediaCmd.Pause => "pause",
        MediaCmd.Next => "next",
        MediaCmd.Previous => "previous",
        _ => "stop",
    };

    private static string CommandTitle(MediaCmd command) => command switch
    {
        MediaCmd.PlayPause => "Play/Pause",
        MediaCmd.Play => "Play",
        MediaCmd.Pause => "Pause",
        MediaCmd.Next => "Next track",
        MediaCmd.Previous => "Previous track",
        _ => "Stop",
    };
}
