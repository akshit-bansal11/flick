using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

namespace Flick;

/// <summary>PKCE (RFC 7636) for the Spotify sign-in, as <c>new_verifier</c> and <c>challenge</c> in <c>spotify.rs</c>.</summary>
internal static class Pkce
{
    /// <summary>A random code verifier: 64 random bytes, 86 url-safe characters (RFC 7636 allows 43 to 128).</summary>
    public static string NewVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(64));

    /// <summary>The S256 code challenge of <paramref name="verifier"/>.</summary>
    public static string Challenge(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A random <c>state</c>: 16 random bytes, url-safe.</summary>
    public static string NewState() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}

/// <summary>What one request on the loopback listener means (<c>Callback</c> in <c>spotify.rs</c>).</summary>
internal abstract record SpotifyCallback
{
    /// <summary>An authorization code with the matching state.</summary>
    public sealed record Code(string Value) : SpotifyCallback;

    /// <summary>The user denied, or Spotify reported an error, with the matching state.</summary>
    public sealed record Denied : SpotifyCallback;

    /// <summary>Not our callback: another path, another method, a wrong state, or no code.</summary>
    public sealed record Ignore : SpotifyCallback;

    /// <summary>Reads <c>GET /callback?...</c> against the expected <paramref name="state"/>.</summary>
    public static SpotifyCallback Parse(string method, Uri? url, string state)
    {
        if (method != "GET" || url is null || url.AbsolutePath != SpotifyApi.RedirectPath || state.Length == 0)
        {
            return new Ignore();
        }

        var query = HttpUtility.ParseQueryString(url.Query);
        if (query["state"] != state)
        {
            return new Ignore();
        }

        if (query["error"] is not null)
        {
            return new Denied();
        }

        return query["code"] is { Length: > 0 } code ? new Code(code) : new Ignore();
    }
}

/// <summary>
/// The one-shot loopback listener of the sign-in: an <see cref="HttpListener"/> on 127.0.0.1 and the configured port, which answers one callback
/// and is then closed by the caller. Other requests (a favicon) get 404 and are otherwise ignored.
/// </summary>
internal static class SpotifyLoopback
{
    /// <summary>What the browser shows after the code arrived.</summary>
    public const string Page = "<!doctype html><meta charset=utf-8><title>Connected</title><body style=\"font-family:sans-serif\"><p>You can close this tab and return to the launcher.</p>";

    private const string PageDenied = "<!doctype html><meta charset=utf-8><title>Cancelled</title><body style=\"font-family:sans-serif\"><p>Sign-in cancelled. You can close this tab.</p>";

    /// <summary>Waits on <paramref name="listener"/> for the callback with <paramref name="state"/> and returns its code; cancelled after <paramref name="wait"/>.</summary>
    public static async Task<string> Await(HttpListener listener, string state, TimeSpan wait, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(wait);
        try
        {
            while (true)
            {
                var context = await listener.GetContextAsync().WaitAsync(limit.Token).ConfigureAwait(false);
                switch (SpotifyCallback.Parse(context.Request.HttpMethod, context.Request.Url, state))
                {
                    case SpotifyCallback.Code(var code):
                        await Reply(context.Response, 200, Page).ConfigureAwait(false);
                        return code;
                    case SpotifyCallback.Denied:
                        await Reply(context.Response, 200, PageDenied).ConfigureAwait(false);
                        throw FeatureException.Other(SpotifyApi.Cancelled);
                    default:
                        await Reply(context.Response, 404, string.Empty).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw FeatureException.Other(SpotifyApi.Cancelled);
        }
    }

    private static async Task Reply(HttpListenerResponse response, int status, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        response.StatusCode = status;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        try
        {
            await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpListenerException or IOException or ObjectDisposedException)
        {
            // Best effort: the browser may have gone away.
        }
        finally
        {
            response.Close();
        }
    }
}

/// <summary>A Spotify device or playlist.</summary>
/// <param name="Id">Device id or playlist URI.</param>
/// <param name="Name">Display name.</param>
/// <param name="Detail">Device type, or empty.</param>
internal sealed record SpotifyEntry(string Id, string Name, string Detail);

/// <summary>
/// The optional Spotify connection (ADR-010), as <c>crates/features/src/media/spotify.rs</c>: OAuth PKCE with the user's own client id, a
/// one-shot loopback callback on the configured port, and the few Web API calls the media feature uses. The refresh token lives only in the keyring
/// (<c>integration.spotify.refresh@accounts.spotify.com</c>) and is never logged; the access token lives in memory with its expiry. It also
/// holds the optional YouTube first-result lookup. Every call runs from an action (Enter, Connect), never from a keystroke. Messages never carry a token.
/// </summary>
internal sealed class SpotifyApi : IDisposable
{
    /// <summary>The host the refresh token is bound to.</summary>
    public const string AccountsHost = "accounts.spotify.com";

    /// <summary>The host the YouTube key is bound to.</summary>
    public const string YoutubeHost = "www.googleapis.com";

    /// <summary>The path of the loopback redirect.</summary>
    public const string RedirectPath = "/callback";

    /// <summary>The redirect URI to register in the Spotify app, on the configured port as on Windows, so one Spotify app serves every OS.</summary>
    public static string Redirect(int port) => "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + RedirectPath;

    /// <summary>The sign-in was denied or never came back.</summary>
    public const string Cancelled = "Spotify sign-in was cancelled";

    /// <summary>No refresh token is stored.</summary>
    public const string NotConnected = "Spotify is not connected";

    private const string NoDevice = "No active Spotify device - start playing in Spotify once";
    private const string Premium = "Spotify Premium is required for this action";
    private const string InvalidGrant = "Spotify rejected the saved sign-in - connect again";
    private const string StoreFailed = "Could not use the secret store";
    private const string Scopes = "user-modify-playback-state user-read-playback-state user-read-currently-playing user-library-modify playlist-read-private";

    private static readonly TimeSpan ConnectWait = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan EarlyRefresh = TimeSpan.FromSeconds(30);

    private readonly ISecretStore secrets;
    private readonly ISecretVault vault;
    private readonly Func<AppConfig> config;
    private readonly HttpClient http;
    private readonly string accounts;
    private readonly string api;
    private readonly string youtube;
    private readonly SemaphoreSlim tokenGate = new(1, 1);
    private SecretString? access;
    private DateTimeOffset expires;
    private bool connected;

    /// <summary>A disconnected API until <see cref="Init"/> finds a stored token. The bases are for tests; by default Spotify's and Google's own.</summary>
    public SpotifyApi(
        ISecretStore secrets,
        ISecretVault vault,
        Func<AppConfig> config,
        HttpMessageHandler? handler = null,
        string accountsBase = "https://accounts.spotify.com",
        string apiBase = "https://api.spotify.com/v1",
        string youtubeBase = "https://www.googleapis.com")
    {
        this.secrets = secrets;
        this.vault = vault;
        this.config = config;
        http = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
            : new HttpClient(handler, false);
        accounts = accountsBase;
        api = apiBase;
        youtube = youtubeBase;
    }

    /// <summary>Where the refresh token is saved; only the connect flow writes it.</summary>
    public static SecretName RefreshSecret { get; } = SecretName.Integration("spotify.refresh", AccountsHost) ?? throw new InvalidOperationException("bad secret name");

    /// <summary>Where the YouTube key is saved.</summary>
    public static SecretName YoutubeSecret { get; } = SecretName.Integration("youtube", YoutubeHost) ?? throw new InvalidOperationException("bad secret name");

    /// <summary>Cheap flag for <c>Query</c>: a refresh token is stored.</summary>
    public bool IsConnected => Volatile.Read(ref connected);

    /// <summary>The Spotify desktop search link for <paramref name="query"/>.</summary>
    public static string SearchLink(string query) => "spotify:search:" + Uri.EscapeDataString(query);

    /// <summary>Reads whether a refresh token is stored. Blocks on the keyring: call it off the UI thread.</summary>
    public void Init() => Volatile.Write(ref connected, vault.Info(RefreshSecret).Present);

    /// <summary>The authorize URL the browser opens.</summary>
    public Uri AuthorizeUrl(string clientId, string redirect, string state, string challenge) =>
        new($"{accounts}/authorize?client_id={E(clientId)}&response_type=code&redirect_uri={E(redirect)}&state={E(state)}&scope={E(Scopes)}&code_challenge_method=S256&code_challenge={E(challenge)}");

    /// <summary>
    /// The whole sign-in: loopback listener, browser, code exchange, keyring, profile name. <paramref name="open"/> opens the authorize URL
    /// in the browser and returns null, or why it could not. Returns the Spotify display name.
    /// </summary>
    public async Task<string> Connect(Func<Uri, string?> open, CancellationToken cancellationToken)
    {
        var clientId = config().Integrations.Spotify.ClientId.Trim();
        if (clientId.Length == 0)
        {
            throw FeatureException.Other("Save your Spotify Client ID first");
        }

        var verifier = Pkce.NewVerifier();
        var state = Pkce.NewState();
        string code;
        string redirect;
        using (var listener = new HttpListener())
        {
            var port = config().Integrations.Spotify.RedirectPort;
            redirect = Redirect(port);
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
            }
            catch (HttpListenerException)
            {
                throw FeatureException.Other($"Port {port} is in use - close the app using it and retry");
            }

            if (open(AuthorizeUrl(clientId, redirect, state, Pkce.Challenge(verifier))) is not null)
            {
                throw FeatureException.Other("Could not open the browser");
            }

            code = await SpotifyLoopback.Await(listener, state, ConnectWait, cancellationToken).ConfigureAwait(false);
        }

        var root = await TokenRequest(
            [
                new("grant_type", "authorization_code"),
                new("code", code),
                new("redirect_uri", redirect),
                new("client_id", clientId),
                new("code_verifier", verifier),
            ],
            cancellationToken).ConfigureAwait(false);
        var refresh = Str(root, "refresh_token") ?? throw FeatureException.Other("Spotify sent no refresh token");
        await StoreRefresh(refresh, cancellationToken).ConfigureAwait(false);
        await tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Keep(root);
        }
        finally
        {
            tokenGate.Release();
        }

        Volatile.Write(ref connected, true);
        JsonNode? me;
        try
        {
            me = await Call(HttpMethod.Get, "/me", string.Empty, null, cancellationToken).ConfigureAwait(false);
        }
        catch (FeatureException)
        {
            me = null;
        }

        return Str(me, "display_name") ?? Str(me, "id") ?? "Spotify user";
    }

    /// <summary>Deletes the refresh token and drops the access token.</summary>
    public async Task Disconnect(CancellationToken cancellationToken)
    {
        if (!await Task.Run(() => vault.Delete(RefreshSecret), cancellationToken).ConfigureAwait(false))
        {
            throw FeatureException.Other(StoreFailed);
        }

        await tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Drop();
        }
        finally
        {
            tokenGate.Release();
        }
    }

    /// <summary>Plays the top track for <paramref name="query"/>. Null when Spotify plays it; else the link to open in the app instead (no device, no Premium, no hit).</summary>
    public async Task<string?> PlayQuery(string query, CancellationToken cancellationToken)
    {
        if (await SearchTrack(query, cancellationToken).ConfigureAwait(false) is not { } uri)
        {
            return SearchLink(query);
        }

        try
        {
            await Call(HttpMethod.Put, "/me/player/play", string.Empty, new JsonObject { ["uris"] = new JsonArray(uri) }, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (FeatureException e) when (e.Message is NoDevice or Premium)
        {
            return uri;
        }
    }

    /// <summary>Plays an album, artist or playlist URI. Premium.</summary>
    public Task PlayContext(string uri, CancellationToken cancellationToken) =>
        Call(HttpMethod.Put, "/me/player/play", string.Empty, new JsonObject { ["context_uri"] = uri }, cancellationToken);

    /// <summary>Adds the top track for <paramref name="query"/> to the queue. Premium.</summary>
    public async Task Queue(string query, CancellationToken cancellationToken)
    {
        var uri = await SearchTrack(query, cancellationToken).ConfigureAwait(false) ?? throw FeatureException.Other("No track found");
        await Call(HttpMethod.Post, "/me/player/queue", "?uri=" + E(uri), null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Saves the current track to the library.</summary>
    public async Task Like(CancellationToken cancellationToken)
    {
        var playing = await Call(HttpMethod.Get, "/me/player/currently-playing", string.Empty, null, cancellationToken).ConfigureAwait(false);
        var uri = Str(playing, "item", "uri") ?? throw FeatureException.Other("Nothing is playing on Spotify");
        await Call(HttpMethod.Put, "/me/library", "?uris=" + E(uri), null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The Connect devices.</summary>
    public async Task<List<SpotifyEntry>> Devices(CancellationToken cancellationToken)
    {
        var root = await Call(HttpMethod.Get, "/me/player/devices", string.Empty, null, cancellationToken).ConfigureAwait(false);
        List<SpotifyEntry> found = [];
        foreach (var device in At(root, "devices") as JsonArray ?? new JsonArray())
        {
            if (Str(device, "id") is { } id && Str(device, "name") is { } name)
            {
                found.Add(new SpotifyEntry(id, name, Str(device, "type") ?? string.Empty));
            }
        }

        return found;
    }

    /// <summary>Moves playback to a device and keeps playing. Premium.</summary>
    public Task Transfer(string deviceId, CancellationToken cancellationToken) =>
        Call(HttpMethod.Put, "/me/player", string.Empty, new JsonObject { ["device_ids"] = new JsonArray(deviceId), ["play"] = true }, cancellationToken);

    /// <summary>Your own playlists whose name contains <paramref name="query"/> (the first 50 are searched), up to 10.</summary>
    public async Task<List<SpotifyEntry>> Playlists(string query, CancellationToken cancellationToken)
    {
        var root = await Call(HttpMethod.Get, "/me/playlists", "?limit=50", null, cancellationToken).ConfigureAwait(false);
        List<SpotifyEntry> found = [];
        foreach (var playlist in At(root, "items") as JsonArray ?? new JsonArray())
        {
            if (found.Count < 10
                && Str(playlist, "name") is { } name
                && Str(playlist, "uri") is { } uri
                && name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(new SpotifyEntry(uri, name, string.Empty));
            }
        }

        return found;
    }

    /// <summary>
    /// The first video for <paramref name="query"/> through the YouTube Data API, when <c>use_api</c> is on and a key is stored; null on any
    /// failure, so the caller opens the search page. The key never appears in an error.
    /// </summary>
    public async Task<Uri?> YoutubeFirst(string query, CancellationToken cancellationToken)
    {
        if (!config().Integrations.Youtube.UseApi)
        {
            return null;
        }

        string key;
        using (var secret = await secrets.Read(YoutubeSecret, cancellationToken).ConfigureAwait(false))
        {
            if (secret is null)
            {
                return null;
            }

            key = secret.Reveal();
        }

        try
        {
            var url = $"{youtube}/youtube/v3/search?part=snippet&type=video&maxResults=1&q={E(query)}&key={E(key)}";
            var reply = await CaptureNet.Send(http, () => new HttpRequestMessage(HttpMethod.Get, url), null, cancellationToken).ConfigureAwait(false);
            if (reply.Status is < 200 or > 299 || Str(Parse(reply.Body), "items", "0", "id", "videoId") is not { Length: > 0 } id)
            {
                return null;
            }

            return new Uri("https://www.youtube.com/watch?v=" + E(id));
        }
        catch (FeatureException)
        {
            return null;
        }
    }

    /// <summary>Releases the HTTP client and forgets the access token.</summary>
    public void Dispose()
    {
        http.Dispose();
        access?.Dispose();
        tokenGate.Dispose();
    }

    private static string E(string text) => Uri.EscapeDataString(text);

    private static JsonNode? Parse(byte[] body) => WireCommon.Parse(Encoding.UTF8.GetString(body));

    // Walks objects by key and arrays by "0"; null wherever the reply has another shape, so an odd reply never throws.
    private static JsonNode? At(JsonNode? node, params ReadOnlySpan<string> path)
    {
        foreach (var step in path)
        {
            node = node switch
            {
                JsonObject map => map.TryGetPropertyValue(step, out var next) ? next : null,
                JsonArray { Count: > 0 } list when step == "0" => list[0],
                _ => null,
            };
        }

        return node;
    }

    private static string? Str(JsonNode? node, params ReadOnlySpan<string> path) => WireCommon.Str(At(node, path));

    private async Task<string?> SearchTrack(string query, CancellationToken cancellationToken)
    {
        var root = await Call(HttpMethod.Get, "/search", $"?q={E(query)}&type=track&limit=1", null, cancellationToken).ConfigureAwait(false);
        var track = At(root, "tracks", "items", "0");
        return Str(track, "uri") is { } uri && Str(track, "name") is not null ? uri : null;
    }

    // One API call; refreshes once on 401. Returns the JSON body (null when empty).
    private async Task<JsonNode?> Call(HttpMethod method, string path, string query, JsonNode? body, CancellationToken cancellationToken)
    {
        var bytes = body is null ? null : Encoding.UTF8.GetBytes(body.ToJsonString());
        var token = await Access(cancellationToken).ConfigureAwait(false);
        for (var attempt = 0; ; attempt++)
        {
            var bearer = token;
            var reply = await Send(() => Request(method, $"{api}{path}{query}", bearer, bytes), cancellationToken).ConfigureAwait(false);
            if (reply.Status == 401 && attempt == 0)
            {
                token = await ForceRefresh(cancellationToken).ConfigureAwait(false);
                continue;
            }

            var root = Parse(reply.Body);
            if (reply.Status is >= 200 and <= 299)
            {
                return root;
            }

            throw Str(root, "error", "reason") switch
            {
                "NO_ACTIVE_DEVICE" => FeatureException.Other(NoDevice),
                "PREMIUM_REQUIRED" => FeatureException.Other(Premium),
                _ => FeatureException.Other($"Spotify returned status {reply.Status}"),
            };
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string token, byte[]? body)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        return request;
    }

    private async Task<CaptureReply> Send(Func<HttpRequestMessage> make, CancellationToken cancellationToken)
    {
        try
        {
            return await CaptureNet.Send(http, make, null, cancellationToken).ConfigureAwait(false);
        }
        catch (FeatureException)
        {
            throw FeatureException.Other("Could not reach Spotify");
        }
    }

    private async Task<JsonNode?> TokenRequest(KeyValuePair<string?, string?>[] form, CancellationToken cancellationToken)
    {
        var reply = await Send(() => new HttpRequestMessage(HttpMethod.Post, $"{accounts}/api/token") { Content = new FormUrlEncodedContent(form) }, cancellationToken).ConfigureAwait(false);
        if (reply.Status == 400 && Encoding.UTF8.GetString(reply.Body).Contains("invalid_grant", StringComparison.Ordinal))
        {
            throw FeatureException.Other(InvalidGrant);
        }

        if (reply.Status is < 200 or > 299)
        {
            throw FeatureException.Other($"Spotify returned status {reply.Status}");
        }

        var root = Parse(reply.Body);
        return Str(root, "access_token") is null ? throw FeatureException.Other("Spotify sent a bad token response") : root;
    }

    private async Task StoreRefresh(string token, CancellationToken cancellationToken)
    {
        using var secret = new SecretString(token);
        if (await Task.Run(() => vault.Set(RefreshSecret, secret), cancellationToken).ConfigureAwait(false) != SecretSaveResult.Saved)
        {
            throw FeatureException.Other(StoreFailed);
        }
    }

    // Under tokenGate: keeps the access token of a token response.
    private string Keep(JsonNode? root)
    {
        var token = Str(root, "access_token") ?? throw FeatureException.Other("Spotify sent a bad token response");
        var seconds = At(root, "expires_in") is JsonValue value && value.TryGetValue<long>(out var given) ? given : 3600;
        access?.Dispose();
        access = new SecretString(token);
        expires = DateTimeOffset.UtcNow.AddSeconds(seconds);
        return token;
    }

    // Under tokenGate.
    private void Drop()
    {
        access?.Dispose();
        access = null;
        Volatile.Write(ref connected, false);
    }

    private async Task<string> Access(CancellationToken cancellationToken)
    {
        await tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return access is not null && expires > DateTimeOffset.UtcNow + EarlyRefresh ? access.Reveal() : await Refresh(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            tokenGate.Release();
        }
    }

    private async Task<string> ForceRefresh(CancellationToken cancellationToken)
    {
        await tokenGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Refresh(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            tokenGate.Release();
        }
    }

    // Under tokenGate. A revoked grant (or one issued for another Client ID) is forgotten and reported as not connected.
    private async Task<string> Refresh(CancellationToken cancellationToken)
    {
        JsonNode? root;
        using (var stored = await secrets.Read(RefreshSecret, cancellationToken).ConfigureAwait(false))
        {
            if (stored is null)
            {
                Drop();
                throw FeatureException.Other(NotConnected);
            }

            var clientId = config().Integrations.Spotify.ClientId.Trim();
            try
            {
                root = await TokenRequest([new("grant_type", "refresh_token"), new("refresh_token", stored.Reveal()), new("client_id", clientId)], cancellationToken).ConfigureAwait(false);
            }
            catch (FeatureException e) when (e.Message == InvalidGrant)
            {
                await Task.Run(() => vault.Delete(RefreshSecret), cancellationToken).ConfigureAwait(false);
                Drop();
                throw FeatureException.Other(NotConnected);
            }
        }

        if (Str(root, "refresh_token") is { } rotated)
        {
            await StoreRefresh(rotated, cancellationToken).ConfigureAwait(false);
        }

        return Keep(root);
    }
}
