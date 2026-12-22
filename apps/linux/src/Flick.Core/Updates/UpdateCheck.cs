using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Fetches the release feed. The app uses <see cref="HttpUpdateTransport"/>; tests use a stub that counts requests.</summary>
internal interface IUpdateTransport
{
    /// <summary>The body of <paramref name="url"/>; null on any failure.</summary>
    Task<string?> Get(Uri url, CancellationToken cancellationToken);
}

/// <summary>What one update check found.</summary>
internal abstract record UpdateResult
{
    /// <summary>Checking is switched off: nothing was sent.</summary>
    public sealed record Off : UpdateResult;

    /// <summary>The last check is less than a day old, or a check is already running: nothing was sent.</summary>
    public sealed record NotDue : UpdateResult;

    /// <summary>This is the newest release.</summary>
    public sealed record Latest : UpdateResult;

    /// <summary>The feed could not be fetched or read.</summary>
    public sealed record Failed : UpdateResult;

    /// <summary>A newer release; <c>Notify</c> is false when this version was already announced.</summary>
    public sealed record Available(string NewVersion, Uri Page, bool Notify) : UpdateResult;
}

/// <summary>Where the update check stands, for Settings.</summary>
internal enum UpdateStateKind
{
    NeverChecked,
    Checking,
    UpToDate,
    Available,
    Failed,
}

/// <summary>What Settings &gt; General shows about updates.</summary>
/// <param name="Kind">Which state.</param>
/// <param name="Version">The newer release, when one is available.</param>
/// <param name="At">The last successful check (Unix seconds), when up to date.</param>
internal sealed record UpdateState(UpdateStateKind Kind, string? Version = null, long At = 0)
{
    /// <summary>The button beside the status; <see cref="UpdateStateKind.Checking"/> shows it disabled.</summary>
    public string ButtonTitle => Kind switch
    {
        UpdateStateKind.Available => "Open release page",
        UpdateStateKind.Failed => "Try again",
        _ => "Check now",
    };

    /// <summary>The status line; <paramref name="at"/> and <paramref name="zone"/> decide between "today" and a date.</summary>
    public string Text(DateTimeOffset at, TimeZoneInfo zone)
    {
        switch (Kind)
        {
            case UpdateStateKind.Checking:
                return "Checking…";
            case UpdateStateKind.Available:
                return $"{Brand.DisplayName} {Version} is available";
            case UpdateStateKind.Failed:
                return "Could not check for updates. Check your connection and try again.";
            case UpdateStateKind.UpToDate:
                var last = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(At), zone);
                var day = last.Date == TimeZoneInfo.ConvertTime(at, zone).Date ? "today" : last.ToString("d MMM", CultureInfo.InvariantCulture);
                return $"Up to date. Last checked {day}, {last.ToString("HH:mm", CultureInfo.InvariantCulture)}";
            default:
                return "Not checked yet";
        }
    }
}

/// <summary>
/// The update-available notice, as <c>apps/desktop/src-tauri/src/update.rs</c> but notify-only: at most once a day (unless asked from the tray)
/// one GET of the release feed <c>latest.json</c>, its <c>version</c> compared with this build's, and a newer one announced once and offered
/// as the release page. Nothing is downloaded or installed. With <c>check_updates</c> off nothing is sent. The last check time and the last
/// announced version are kept in <paramref name="statePath"/> (never anything secret).
/// </summary>
internal sealed class UpdateCheck(Func<AppConfig> config, IUpdateTransport transport, string statePath, string current, Func<DateTimeOffset>? clock = null)
{
    /// <summary>A check is due when the last one is this old (or the clock went backwards).</summary>
    public const long StaleSeconds = 24 * 60 * 60;

    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.UtcNow);
    private UpdateResult.Available? known;
    private int running;
    private long lastSuccess;
    private bool manualFailed;

    /// <summary>The release feed: the same <c>latest.json</c> the Windows updater reads.</summary>
    public static Uri Feed { get; } = new($"https://github.com/{Brand.Repo}/releases/latest/download/latest.json");

    /// <summary>The page a newer release is shown on.</summary>
    public static Uri ReleasePage { get; } = new($"https://github.com/{Brand.Repo}/releases/latest");

    /// <summary>Raised on the checking thread when a request starts and when it ends.</summary>
    public event Action? Changed;

    /// <summary>Where the check stands.</summary>
    public UpdateState State
    {
        get
        {
            var found = Known;
            var at = Interlocked.Read(ref lastSuccess);
            return Volatile.Read(ref running) == 1 ? new(UpdateStateKind.Checking)
                : found is not null ? new(UpdateStateKind.Available, found.NewVersion)
                : Volatile.Read(ref manualFailed) ? new(UpdateStateKind.Failed)
                : at > 0 ? new(UpdateStateKind.UpToDate, At: at)
                : new(UpdateStateKind.NeverChecked);
        }
    }

    /// <summary>Reads what the last run learnt: its time, and a release it found that is still newer.</summary>
    public void Restore()
    {
        var (last, _, found) = Load();
        Interlocked.Exchange(ref lastSuccess, last);
        if (found is not null && IsNewer(found, current))
        {
            Volatile.Write(ref known, new UpdateResult.Available(found, ReleasePage, false));
        }
    }

    /// <summary>The newer release found so far, for the tray's Download row.</summary>
    public UpdateResult.Available? Known => Volatile.Read(ref known);

    /// <summary><c>MAJOR.MINOR.PATCH</c> of a plain release tag (a leading <c>v</c> and build metadata allowed); null for anything else or a pre-release.</summary>
    public static (ulong Major, ulong Minor, ulong Patch)? ParseVersion(string tag)
    {
        var text = tag.Trim().TrimStart('v');
        if (text.Contains('-', StringComparison.Ordinal))
        {
            return null;
        }

        var parts = text.Split('+')[0].Split('.');
        return parts.Length == 3 && Number(parts[0]) is { } major && Number(parts[1]) is { } minor && Number(parts[2]) is { } patch
            ? (major, minor, patch)
            : null;
    }

    /// <summary>True when <paramref name="tag"/> is a newer release than <paramref name="version"/>; false when either does not parse.</summary>
    public static bool IsNewer(string tag, string version) =>
        ParseVersion(tag) is { } found && ParseVersion(version) is { } mine && found.CompareTo(mine) > 0;

    /// <summary>True when a check made at <paramref name="last"/> is over a day old at <paramref name="at"/> (Unix seconds), or in the future.</summary>
    public static bool IsStale(long at, long last) => last > at || at - last >= StaleSeconds;

    /// <summary>The <c>version</c> of a <c>latest.json</c> body; null when it has none.</summary>
    public static string? FeedVersion(string body)
    {
        try
        {
            return JsonNode.Parse(body) is JsonObject root && root["version"] is JsonValue value && value.TryGetValue<string>(out var version) ? version : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// One check. <paramref name="manual"/> (the tray row) ignores the setting and the daily gate and announces whatever it finds; otherwise
    /// a newer version is announced only once.
    /// </summary>
    public async Task<UpdateResult> Run(bool manual, CancellationToken cancellationToken)
    {
        if (!manual && !config().General.CheckUpdates)
        {
            return new UpdateResult.Off();
        }

        if (Interlocked.Exchange(ref running, 1) == 1)
        {
            return new UpdateResult.NotDue();
        }

        try
        {
            var (last, announced, _) = Load();
            var at = now().ToUnixTimeSeconds();
            if (!manual && !IsStale(at, last))
            {
                return new UpdateResult.NotDue();
            }

            Changed?.Invoke();
            var body = await transport.Get(Feed, cancellationToken).ConfigureAwait(false);
            UpdateResult result;
            if (body is null || FeedVersion(body) is not { } tag || ParseVersion(tag) is null)
            {
                result = new UpdateResult.Failed();
            }
            else if (!IsNewer(tag, current))
            {
                Volatile.Write(ref known, null);
                result = new UpdateResult.Latest();
            }
            else
            {
                var version = tag.Trim().TrimStart('v');
                var found = new UpdateResult.Available(version, ReleasePage, manual || announced != version);
                Volatile.Write(ref known, found);
                announced = version;
                result = found;
            }

            // A failed fetch leaves no stamp, so the next run tries again instead of waiting a day. It never drops a found release.
            if (result is UpdateResult.Failed)
            {
                Volatile.Write(ref manualFailed, manual || manualFailed);
            }
            else
            {
                Volatile.Write(ref manualFailed, false);
                Interlocked.Exchange(ref lastSuccess, at);
                Save(at, announced, Known?.NewVersion);
            }

            Volatile.Write(ref running, 0);
            Changed?.Invoke();
            return result;
        }
        finally
        {
            Volatile.Write(ref running, 0);
        }
    }

    private static ulong? Number(string text) => ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private (long Last, string? Announced, string? Found) Load()
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(statePath)) is not JsonObject root)
            {
                return (0, null, null);
            }

            var last = root["last_check_unix"] is JsonValue time && time.TryGetValue<long>(out var seconds) ? seconds : 0;
            var announced = root["notified_version"] is JsonValue text && text.TryGetValue<string>(out var version) ? version : null;
            var found = root["found_version"] is JsonValue offered && offered.TryGetValue<string>(out var newer) ? newer : null;
            return (last, announced, found);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return (0, null, null);
        }
    }

    // A failed write only means the next start checks again.
    private void Save(long last, string? announced, string? found)
    {
        try
        {
            PrivateFile.WriteAtomic(statePath, new JsonObject { ["last_check_unix"] = last, ["notified_version"] = announced, ["found_version"] = found }.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing to do: the check result still stands.
        }
    }
}

/// <summary>The real feed fetch: HTTPS, at most five redirects (GitHub sends the asset from its download host), ten seconds, a 1 MiB cap.</summary>
internal sealed class HttpUpdateTransport(string version) : IUpdateTransport, IDisposable
{
    private const int MaxBody = 1 << 20;

    private readonly HttpClient http = new(new SocketsHttpHandler { MaxAutomaticRedirections = 5 }) { Timeout = TimeSpan.FromSeconds(10) };

    /// <inheritdoc />
    public async Task<string?> Get(Uri url, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            _ = request.Headers.UserAgent.TryParseAdd($"{Brand.AppName}/{version}");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBody)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return bytes.Length > MaxBody ? null : Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>Releases the HTTP client.</summary>
    public void Dispose() => http.Dispose();
}
