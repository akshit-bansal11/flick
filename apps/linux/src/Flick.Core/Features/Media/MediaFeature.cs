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

    /// <summary><c>queue &lt;q&gt;</c> (connected only).</summary>
    public sealed record Enqueue(string Query) : MediaAsk;

    /// <summary><c>like</c>: save the current track (connected only).</summary>
    public sealed record Like : MediaAsk;

    /// <summary><c>devices</c> (connected only).</summary>
    public sealed record Devices : MediaAsk;

    /// <summary><c>playlist &lt;q&gt;</c>: your own playlists (connected only).</summary>
    public sealed record Playlist(string Query) : MediaAsk;
}

/// <summary>
/// Media controls: play, pause, next, previous, stop and now playing on any MPRIS player, plus <c>play &lt;q&gt; on spotify|youtube</c> search links,
/// as <c>crates/features/src/media/mod.rs</c>. <c>query()</c> only parses; the player is asked in <c>Execute</c>, so nothing runs while the feature
/// is on. With Spotify connected (optional, <see cref="SpotifyApi"/>) extra rows appear: the cheap connected flag decides them and every API
/// call happens in <c>Execute</c>. The YouTube row opens the first video when the YouTube API is on and a key is stored. The API exists only
/// while the feature runs, and only when a keyring was given.
/// </summary>
internal sealed class MediaFeature(IMediaBackend backend, IProcessLauncher launcher, ISecretStore? secrets = null, ISecretVault? vault = null, HttpMessageHandler? handler = null) : IFeature
{
    private const string PremiumNote = "Spotify Premium";

    private static readonly string[] Verbs = ["play", "pause", "next", "previous", "stop", "like", "devices"];

    private SpotifyApi? spotify;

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

    /// <summary>The Spotify connection while the feature runs; null when it is off (or no keyring was given).</summary>
    public SpotifyApi? Spotify => Volatile.Read(ref spotify);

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
            case "like":
                return new MediaAsk.Like();
            case "devices":
                return new MediaAsk.Devices();
            default:
                break;
        }

        // A single mistyped verb ("plya", "pasue"); tried again as the verb itself.
        if (Words.FirstWhiteSpace(typed) < 0 && Keywords.FuzzyPick(typed.ToLowerInvariant(), Verbs) is { } verb)
        {
            return Parse(verb);
        }

        foreach (var (prefix, queue) in new[] { ("queue ", true), ("playlist ", false) })
        {
            if (typed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var query = typed[prefix.Length..].Trim();
                if (query.Length == 0)
                {
                    return null;
                }

                return queue ? new MediaAsk.Enqueue(query) : new MediaAsk.Playlist(query);
            }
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

    /// <summary>The rows for <paramref name="ask"/>; the Spotify API rows only when <paramref name="connected"/>.</summary>
    public static IReadOnlyList<Item> Rows(MediaAsk? ask, bool connected) => ask switch
    {
        MediaAsk.Send(var command) => [Row($"media:{CommandName(command)}", CommandTitle(command), "Current media player", new JsonObject { ["cmd"] = CommandName(command) })],
        MediaAsk.Track => [Row("media:now", "Now playing", "Show the current track", new JsonObject { ["now"] = true })],
        MediaAsk.OnSpotify(var query) => SpotifyRows(query, connected),
        MediaAsk.OnYouTube(var query) => [Row($"media:youtube:{query}", $"Search YouTube for {query}", "Opens your browser", new JsonObject { ["url"] = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query), ["yt"] = query })],
        _ when !connected => [],
        MediaAsk.Enqueue(var query) => [ApiRow("queue", query, $"Queue {query} on Spotify", PremiumNote, new JsonObject { ["sp"] = "queue", ["q"] = query })],
        MediaAsk.Like => [ApiRow("like", string.Empty, "Like current Spotify track", "Saves it to your library", new JsonObject { ["sp"] = "like" })],
        MediaAsk.Devices => [ApiRow("devices", string.Empty, "Spotify devices", "Pick one to move playback (Premium)", new JsonObject { ["sp"] = "devices" })],
        MediaAsk.Playlist(var query) => [ApiRow("playlist", query, $"Find your playlist {query}", "Plays it on Spotify (Premium)", new JsonObject { ["sp"] = "playlists", ["q"] = query })],
        _ => [],
    };

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        if (secrets is null || vault is null)
        {
            return;
        }

        var api = new SpotifyApi(secrets, vault, () => ctx.Config.Current, handler);
        Interlocked.Exchange(ref spotify, api)?.Dispose();

        // The keyring answers off the caller's thread; until then the API rows stay hidden.
        ctx.Tasks.Spawn(_ =>
        {
            api.Init();
            return Task.CompletedTask;
        });
    }

    /// <inheritdoc />
    public void Stop() => Interlocked.Exchange(ref spotify, null)?.Dispose();

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input) => Rows(Parse(input.Text), Spotify?.IsConnected == true);

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        if (Text(item, "sp") is { } kind)
        {
            return await RunSpotify(kind, item, cancellationToken).ConfigureAwait(false);
        }

        if (Text(item, "url") is { } url)
        {
            var hit = Text(item, "yt") is { } query && Spotify is { } api ? await api.YoutubeFirst(query, cancellationToken).ConfigureAwait(false) : null;
            return Open(hit?.AbsoluteUri ?? url);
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

    private static List<Item> SpotifyRows(string query, bool connected)
    {
        List<Item> rows = [];
        if (connected)
        {
            rows.Add(ApiRow("play", query, $"Play {query} on Spotify", "Premium; opens the Spotify app instead without it", new JsonObject { ["sp"] = "play", ["q"] = query }));
        }

        rows.Add(Row($"media:spotify:{query}", $"Search Spotify for {query}", "Opens the Spotify app", new JsonObject { ["url"] = SpotifyApi.SearchLink(query) }));
        return rows;
    }

    private static Item ApiRow(string kind, string key, string title, string subtitle, JsonObject payload) => Row($"media:sp:{kind}:{key}", title, subtitle, payload);

    private static Outcome.ShowItems Listed(List<SpotifyEntry> found, string kind, string subtitle, string empty)
    {
        if (found.Count == 0)
        {
            throw FeatureException.Other(empty);
        }

        return new Outcome.ShowItems([.. found.Select(entry => ApiRow(
            kind,
            entry.Id,
            entry.Detail.Length == 0 ? entry.Name : $"{entry.Name} ({entry.Detail})",
            subtitle,
            new JsonObject { ["sp"] = kind, ["id"] = entry.Id }))]);
    }

    private async Task<Outcome> RunSpotify(string kind, Item item, CancellationToken cancellationToken)
    {
        var api = Spotify ?? throw FeatureException.Other(SpotifyApi.NotConnected);
        var query = Text(item, "q") ?? string.Empty;
        var id = Text(item, "id") ?? string.Empty;
        switch (kind)
        {
            case "play":
                if (await api.PlayQuery(query, cancellationToken).ConfigureAwait(false) is { } fallback)
                {
                    // The URI comes from the API: open only a track or search link, else the search link.
                    var link = fallback.StartsWith("spotify:track:", StringComparison.Ordinal) || fallback.StartsWith("spotify:search:", StringComparison.Ordinal)
                        ? fallback
                        : SpotifyApi.SearchLink(query);
                    return Open(link);
                }

                break;
            case "queue":
                await api.Queue(query, cancellationToken).ConfigureAwait(false);
                break;
            case "like":
                await api.Like(cancellationToken).ConfigureAwait(false);
                break;
            case "transfer":
                await api.Transfer(id, cancellationToken).ConfigureAwait(false);
                break;
            case "context":
                await api.PlayContext(id, cancellationToken).ConfigureAwait(false);
                break;
            case "devices":
                return Listed(await api.Devices(cancellationToken).ConfigureAwait(false), "transfer", "Move playback here (Premium)", "No Spotify devices found - open Spotify on a device");
            case "playlists":
                return Listed(await api.Playlists(query, cancellationToken).ConfigureAwait(false), "context", "Play on Spotify (Premium)", "None of your first 50 playlists match");
            default:
                throw FeatureException.Other("unsupported action");
        }

        return new Outcome.HideLauncher();
    }

    // Opens a web page (https) or a Spotify app link with xdg-open; nothing else.
    private Outcome.HideLauncher Open(string url)
    {
        if (!url.StartsWith("https://", StringComparison.Ordinal) && !url.StartsWith("spotify:", StringComparison.Ordinal))
        {
            throw FeatureException.Other("item has no link");
        }

        // The error never carries the link: it holds the user's search text.
        return launcher.Start(["xdg-open", url], null) is { } error ? throw FeatureException.Other($"Could not open that link ({error})") : new Outcome.HideLauncher();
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
