using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>What the media commands decide from MPRIS data, with no bus involved, so a test can write the data down.</summary>
internal static class MprisMap
{
    /// <summary>Every player owns a bus name that starts with this.</summary>
    public const string BusPrefix = "org.mpris.MediaPlayer2.";

    /// <summary>The player a command goes to: the first that is playing, else the first that is paused, else the first listed. Null with none.</summary>
    public static string? Pick(IReadOnlyList<(string BusName, string Status)> players)
    {
        foreach (var wanted in new[] { "Playing", "Paused" })
        {
            foreach (var (busName, status) in players)
            {
                if (status == wanted)
                {
                    return busName;
                }
            }
        }

        return players.Count > 0 ? players[0].BusName : null;
    }

    /// <summary>The MPRIS <c>Player</c> method for a command.</summary>
    public static string MethodFor(MediaCmd command) => command switch
    {
        MediaCmd.PlayPause => "PlayPause",
        MediaCmd.Play => "Play",
        MediaCmd.Pause => "Pause",
        MediaCmd.Next => "Next",
        MediaCmd.Previous => "Previous",
        _ => "Stop",
    };

    /// <summary>The track from a player's <c>PlaybackStatus</c> and <c>Metadata</c> (<c>xesam:title</c>, <c>xesam:artist</c> as a string or a string array).</summary>
    public static NowPlaying ToNowPlaying(string status, IReadOnlyDictionary<string, object?> metadata)
    {
        var title = metadata.TryGetValue("xesam:title", out var rawTitle) && rawTitle is string t && t.Trim().Length > 0 ? t.Trim() : "Unknown track";
        var artist = metadata.TryGetValue("xesam:artist", out var rawArtist)
            ? rawArtist switch
            {
                string[] names => string.Join(", ", names.Where(part => !string.IsNullOrWhiteSpace(part))),
                string name => name,
                _ => string.Empty,
            }
            : string.Empty;
        var state = status switch
        {
            "Playing" => PlaybackState.Playing,
            "Paused" => PlaybackState.Paused,
            _ => PlaybackState.Stopped,
        };
        return new NowPlaying(title, artist.Trim(), state);
    }
}

/// <summary>
/// Media over MPRIS, the D-Bus interface every Linux player of consequence (Spotify, Firefox, Chromium, VLC, mpv with a plugin) exports on the
/// session bus as <c>org.mpris.MediaPlayer2.NAME</c>. Asked only when the user runs a media row; nothing polls. Calls block on the bus, so they
/// run on the pool.
/// </summary>
internal sealed class Mpris : IMediaBackend, IDisposable
{
    private const string PlayerPath = "/org/mpris/MediaPlayer2";
    private const string PlayerInterface = "org.mpris.MediaPlayer2.Player";

    // More than this many players is not a real desktop; the cap bounds the calls one command can make.
    private const int MaxPlayers = 8;

    private readonly Bus bus = Bus.OnSession();

    /// <inheritdoc />
    public Task<bool> Control(MediaCmd command, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            if (Choose() is not { } player)
            {
                return false;
            }

            return bus.Call(c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: player.BusName, path: PlayerPath, @interface: PlayerInterface, member: MprisMap.MethodFor(command));
                return writer.CreateMessage();
            });
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<NowPlaying?> Current(CancellationToken cancellationToken) => Task.Run(
        () => Choose() is { } player ? MprisMap.ToNowPlaying(player.Status, player.Metadata) : null,
        cancellationToken);

    /// <inheritdoc />
    public void Dispose() => bus.Dispose();

    private static object? Plain(VariantValue value)
    {
        try
        {
            return value.Type switch
            {
                VariantValueType.String => value.GetString(),
                VariantValueType.Array => value.GetArray<string>(),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidCastException or InvalidOperationException or ArgumentException or DBusExceptionBase)
        {
            // A player is free to send an odd type; the mapping treats it as absent.
            return null;
        }
    }

    private Player? Choose()
    {
        var listed = bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: "org.freedesktop.DBus", path: "/org/freedesktop/DBus", @interface: "org.freedesktop.DBus", member: "ListNames");
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadArrayOfString(),
            out var names);
        if (!listed || names is null)
        {
            return null;
        }

        List<Player> players = [];
        foreach (var name in names.Where(n => n.StartsWith(MprisMap.BusPrefix, StringComparison.Ordinal)).Take(MaxPlayers))
        {
            if (Snapshot(name) is { } player)
            {
                players.Add(player);
            }
        }

        return MprisMap.Pick([.. players.Select(p => (p.BusName, p.Status))]) is { } picked ? players.Find(p => p.BusName == picked) : null;
    }

    private Player? Snapshot(string busName)
    {
        var read = bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: busName, path: PlayerPath, @interface: "org.freedesktop.DBus.Properties", member: "GetAll", signature: "s");
                writer.WriteString(PlayerInterface);
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadDictionaryOfStringToVariantValue(),
            out var properties);
        if (!read || properties is null)
        {
            return null;
        }

        var status = properties.TryGetValue("PlaybackStatus", out var s) && Plain(s) is string text ? text : "Stopped";
        Dictionary<string, object?> metadata = [];
        if (properties.TryGetValue("Metadata", out var m) && m.Type == VariantValueType.Dictionary)
        {
            foreach (var (key, value) in m.GetDictionary<string, VariantValue>())
            {
                metadata[key] = Plain(value);
            }
        }

        return new Player(busName, status, metadata);
    }

    private sealed record Player(string BusName, string Status, IReadOnlyDictionary<string, object?> Metadata);
}
