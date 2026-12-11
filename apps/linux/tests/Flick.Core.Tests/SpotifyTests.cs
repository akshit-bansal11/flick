using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

namespace Flick;

// The cases come from crates/features/src/media/{spotify,links,mod}.rs. Token values are short made-up words.
public class SpotifyTests
{
    private const string Base = "https://sp.test";
    private const string Refresh = "integration.spotify.refresh@accounts.spotify.com";
    private const string Youtube = "integration.youtube@www.googleapis.com";

    private sealed class Keyring : ISecretStore, ISecretVault
    {
        public Dictionary<string, string> Values { get; } = [];

        public List<string> Deleted { get; } = [];

        public KeyringState State => KeyringState.Ready;

        public SecretSaveResult Set(SecretName name, SecretString value)
        {
            Values[name.Full] = value.Reveal();
            return SecretSaveResult.Saved;
        }

        public bool Delete(SecretName name)
        {
            Deleted.Add(name.Full);
            Values.Remove(name.Full);
            return true;
        }

        public SecretInfo Info(SecretName name) => new(name.Full, Values.ContainsKey(name.Full), null, name.Host, null, null);

        public IReadOnlyList<SecretInfo> List() => [];

        public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken) =>
            Task.FromResult(Values.TryGetValue(name.Full, out var value) ? new SecretString(value) : null);
    }

    // Answers each request from (method, path and query, body, bearer token) and records "METHOD /path?query".
    private sealed class Server(Func<string, string, string, string?, (int Status, string Json)> answer) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var target = request.RequestUri!.PathAndQuery;
            lock (Seen)
            {
                Seen.Add($"{request.Method.Method} {target}");
            }

            var (status, json) = answer(request.Method.Method, target, body, request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeBackend : IMediaBackend
    {
        public Task<bool> Control(MediaCmd command, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<NowPlaying?> Current(CancellationToken cancellationToken) => Task.FromResult<NowPlaying?>(null);
    }

    private sealed class FakeLauncher : IProcessLauncher
    {
        public List<string> Started { get; } = [];

        public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
        {
            Started.Add(string.Join(' ', argv));
            return null;
        }
    }

    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A port on 127.0.0.1 that was free a moment ago, chosen by the system, so the listener test needs no fixed port.
    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static string Tok(string access, string? refresh = null)
    {
        var json = new JsonObject { ["access_token"] = access, ["expires_in"] = 3600, ["token_type"] = "Bearer" };
        if (refresh is not null)
        {
            json["refresh_token"] = refresh;
        }

        return json.ToJsonString();
    }

    private static AppConfig Config()
    {
        var config = new AppConfig();
        config.Integrations.Spotify.ClientId = "cid";

        // The connect tests listen on the configured port; a free one keeps them off a port the runner may use.
        config.Integrations.Spotify.RedirectPort = (ushort)FreePort();
        return config;
    }

    private static SpotifyApi Api(Keyring keys, Server server, AppConfig? config = null)
    {
        var current = config ?? Config();
        return new SpotifyApi(keys, keys, () => current, server, Base, Base, "https://yt.test");
    }

    private static Keyring Connected(string refresh = "old")
    {
        var keys = new Keyring();
        keys.Values[Refresh] = refresh;
        return keys;
    }

    [Fact]
    public void PkceMatchesTheRfc7636Vector()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        var verifier = Pkce.NewVerifier();
        Assert.InRange(verifier.Length, 43, 128);
        Assert.NotEqual(verifier, Pkce.NewVerifier());
        Assert.DoesNotContain("=", verifier, StringComparison.Ordinal);
        Assert.NotEqual(Pkce.NewState(), Pkce.NewState());
    }

    [Theory]
    [InlineData("GET", "/callback?code=abc&state=st", "st", "code:abc")]
    [InlineData("GET", "/callback?code=abc&state=st", "other", "ignore")]
    [InlineData("GET", "/callback?code=abc", "st", "ignore")]
    [InlineData("GET", "/callback?error=access_denied&state=st", "st", "denied")]
    [InlineData("GET", "/favicon.ico", "st", "ignore")]
    [InlineData("POST", "/callback?code=a&state=st", "st", "ignore")]
    [InlineData("GET", "/callback?state=st", "st", "ignore")]
    public void TheCallbackIsReadAgainstTheState(string method, string target, string state, string expected)
    {
        var got = SpotifyCallback.Parse(method, new Uri("http://127.0.0.1:5" + target), state) switch
        {
            SpotifyCallback.Code(var code) => "code:" + code,
            SpotifyCallback.Denied => "denied",
            _ => "ignore",
        };
        Assert.Equal(expected, got);
    }

    [Fact]
    public async Task TheListenerAnswersOneCallbackAndTimesOut()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var waiting = SpotifyLoopback.Await(listener, "s1", TimeSpan.FromSeconds(20), Ct);
        using var browser = new HttpClient();

        using (var stray = await browser.GetAsync(new Uri($"http://127.0.0.1:{port}/favicon.ico"), Ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, stray.StatusCode);
        }

        using (var hit = await browser.GetAsync(new Uri($"http://127.0.0.1:{port}/callback?code=zz&state=s1"), Ct))
        {
            Assert.Contains("You can close this tab", await hit.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal("zz", await waiting);
        var error = await Assert.ThrowsAsync<FeatureException>(() => SpotifyLoopback.Await(listener, "s1", TimeSpan.FromMilliseconds(50), Ct));
        Assert.Equal(SpotifyApi.Cancelled, error.Message);
    }

    [Fact]
    public void TheAuthorizeUrlCarriesThePkceChallengeAndState()
    {
        using var server = new Server((_, _, _, _) => (404, "{}"));
        using var api = Api(new Keyring(), server);

        var url = api.AuthorizeUrl("cid", "http://127.0.0.1:5/callback", "st", Pkce.Challenge("v"));
        var query = HttpUtility.ParseQueryString(url.Query);

        Assert.Equal("/authorize", url.AbsolutePath);
        Assert.Equal("cid", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.Equal("http://127.0.0.1:5/callback", query["redirect_uri"]);
        Assert.Equal("st", query["state"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(Pkce.Challenge("v"), query["code_challenge"]);
        Assert.Contains("user-library-modify", query["scope"], StringComparison.Ordinal);
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task ConnectExchangesTheCodeAndStoresTheRefreshToken()
    {
        string? form = null;
        using var server = new Server((_, target, body, bearer) =>
        {
            if (target == "/api/token")
            {
                form = body;
                return (200, Tok("acc", "ref"));
            }

            return target == "/me" && bearer == "acc" ? (200, """{"display_name":"Ann"}""") : (401, "{}");
        });
        var keys = new Keyring();
        using var api = Api(keys, server);
        using var browser = new HttpClient();
        Task? visit = null;

        var name = await api.Connect(
            authorize =>
            {
                var query = HttpUtility.ParseQueryString(authorize.Query);
                var back = new Uri($"{query["redirect_uri"]}?code=c1&state={Uri.EscapeDataString(query["state"]!)}");
                visit = Task.Run(async () => (await browser.GetAsync(back, Ct)).Dispose(), Ct);
                return null;
            },
            Ct);
        await visit!;

        Assert.Equal("Ann", name);
        Assert.True(api.IsConnected);
        Assert.Equal("ref", keys.Values[Refresh]);
        var sent = HttpUtility.ParseQueryString(form!);
        Assert.Equal("authorization_code", sent["grant_type"]);
        Assert.Equal("c1", sent["code"]);
        Assert.Equal("cid", sent["client_id"]);
        Assert.InRange(sent["code_verifier"]!.Length, 43, 128);
        Assert.StartsWith("http://127.0.0.1:", sent["redirect_uri"], StringComparison.Ordinal);
        Assert.EndsWith("/callback", sent["redirect_uri"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConnectNeedsAClientIdAndSendsNothingWithout()
    {
        using var server = new Server((_, _, _, _) => (200, "{}"));
        var opened = false;
        using var api = Api(new Keyring(), server, new AppConfig());

        var error = await Assert.ThrowsAsync<FeatureException>(() => api.Connect(
            _ =>
            {
                opened = true;
                return null;
            },
            Ct));

        Assert.Equal("Save your Spotify Client ID first", error.Message);
        Assert.False(opened);
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task ADeniedSignInIsCancelled()
    {
        using var server = new Server((_, _, _, _) => (200, "{}"));
        using var api = Api(new Keyring(), server);
        using var browser = new HttpClient();
        Task? visit = null;

        var error = await Assert.ThrowsAsync<FeatureException>(() => api.Connect(
            authorize =>
            {
                var query = HttpUtility.ParseQueryString(authorize.Query);
                var back = new Uri($"{query["redirect_uri"]}?error=access_denied&state={Uri.EscapeDataString(query["state"]!)}");
                visit = Task.Run(async () => (await browser.GetAsync(back, Ct)).Dispose(), Ct);
                return null;
            },
            Ct));
        await visit!;

        Assert.Equal(SpotifyApi.Cancelled, error.Message);
        Assert.False(api.IsConnected);
        Assert.Empty(server.Seen);
    }

    [Fact]
    public async Task A401RefreshesOnceAndTheRotatedTokenIsStored()
    {
        var grants = 0;
        using var server = new Server((_, target, body, bearer) => target switch
        {
            "/api/token" => body.Contains("refresh_token=old", StringComparison.Ordinal)
                ? (200, ++grants == 1 ? Tok("stale") : Tok("fresh", "new"))
                : (400, "{}"),
            "/me/player/devices" => bearer == "fresh"
                ? (200, """{"devices":[{"id":"d1","name":"PC","type":"Computer"}]}""")
                : (401, "{}"),
            _ => (404, "{}"),
        });
        var keys = Connected();
        using var api = Api(keys, server);

        var devices = await api.Devices(Ct);

        Assert.Equal(new SpotifyEntry("d1", "PC", "Computer"), Assert.Single(devices));
        Assert.Equal(2, grants);
        Assert.Equal("new", keys.Values[Refresh]);
    }

    [Fact]
    public async Task APersistent401StopsAfterOneRefresh()
    {
        using var server = new Server((_, target, _, _) => target == "/api/token" ? (200, Tok("a")) : (401, "{}"));
        using var api = Api(Connected(), server);

        var error = await Assert.ThrowsAsync<FeatureException>(() => api.Devices(Ct));

        Assert.Equal("Spotify returned status 401", error.Message);
        Assert.Equal(2, server.Seen.Count(seen => seen == "POST /api/token"));
        Assert.Equal(2, server.Seen.Count(seen => seen == "GET /me/player/devices"));
    }

    [Fact]
    public async Task AnInvalidGrantForgetsTheConnection()
    {
        using var server = new Server((_, _, _, _) => (400, """{"error":"invalid_grant"}"""));
        var keys = Connected();
        using var api = Api(keys, server);
        api.Init();
        Assert.True(api.IsConnected);

        var error = await Assert.ThrowsAsync<FeatureException>(() => api.Devices(Ct));

        Assert.Equal(SpotifyApi.NotConnected, error.Message);
        Assert.False(api.IsConnected);
        Assert.Equal(Refresh, Assert.Single(keys.Deleted));
        Assert.False(keys.Values.ContainsKey(Refresh));
    }

    [Fact]
    public async Task NoActiveDeviceFallsBackToTheTrackLink()
    {
        using var server = new Server((method, target, _, _) => (method, target) switch
        {
            ("POST", "/api/token") => (200, Tok("a")),
            ("GET", "/search?q=song&type=track&limit=1") => (200, """{"tracks":{"items":[{"uri":"spotify:track:t1","name":"Song"}]}}"""),
            ("PUT", "/me/player/play") => (404, """{"error":{"status":404,"reason":"NO_ACTIVE_DEVICE"}}"""),
            _ => (500, "{}"),
        });
        using var api = Api(Connected(), server);

        Assert.Equal("spotify:track:t1", await api.PlayQuery("song", Ct));
    }

    [Fact]
    public async Task PlaylistsAreFilteredByName()
    {
        using var server = new Server((_, target, _, _) => target switch
        {
            "/api/token" => (200, Tok("a")),
            "/me/playlists?limit=50" => (200, """{"items":[{"name":"Gym Mix","uri":"spotify:playlist:p1"},{"name":"Focus","uri":"spotify:playlist:p2"}]}"""),
            _ => (500, "{}"),
        });
        using var api = Api(Connected(), server);

        Assert.Equal(new SpotifyEntry("spotify:playlist:p1", "Gym Mix", string.Empty), Assert.Single(await api.Playlists("gym", Ct)));
    }

    [Fact]
    public async Task YoutubeFirstMapsTheVideoAndFallsBack()
    {
        using var server = new Server((_, target, _, _) => target.StartsWith("/youtube/v3/search?", StringComparison.Ordinal) && target.Contains("maxResults=1", StringComparison.Ordinal) && target.EndsWith("&key=k", StringComparison.Ordinal)
            ? (200, """{"items":[{"id":{"kind":"youtube#video","videoId":"abc123"}}]}""")
            : (400, "{}"));
        var keys = new Keyring();
        keys.Values[Youtube] = "k";
        var config = Config();
        using var api = Api(keys, server, config);

        Assert.Null(await api.YoutubeFirst("lofi", Ct));
        Assert.Empty(server.Seen);

        config.Integrations.Youtube.UseApi = true;
        Assert.Equal("https://www.youtube.com/watch?v=abc123", (await api.YoutubeFirst("lofi", Ct))?.AbsoluteUri);

        keys.Values[Youtube] = "nope";
        Assert.Null(await api.YoutubeFirst("lofi", Ct));
    }

    [Fact]
    public void TheClientIdIsUpTo64LettersAndDigits()
    {
        var config = new AppConfig();
        IntegrationSettings.Set(IntegrationField.SpotifyClientId, " abc123 ", config, _ => true);
        Assert.Equal("abc123", config.Integrations.Spotify.ClientId);

        Assert.Throws<FeatureException>(() => IntegrationSettings.Set(IntegrationField.SpotifyClientId, "abc-123", config, _ => true));
        Assert.Throws<FeatureException>(() => IntegrationSettings.Set(IntegrationField.SpotifyClientId, new string('a', 65), config, _ => true));
        Assert.Equal("abc123", config.Integrations.Spotify.ClientId);

        IntegrationSettings.Set(IntegrationField.SpotifyClientId, string.Empty, config, _ => true);
        Assert.Empty(config.Integrations.Spotify.ClientId);
    }

    [Fact]
    public void TheYoutubeKeyIsBoundToGoogleAndNoBoxCanWriteTheSpotifySignIn()
    {
        Assert.Equal("www.googleapis.com", IntegrationSettings.BoundHost(new AppConfig(), "youtube"));
        Assert.Null(IntegrationSettings.BoundHost(new AppConfig(), "spotify.refresh"));
        Assert.Throws<FeatureException>(() => SecretSettings.Validate(new AppConfig(), SpotifyApi.RefreshSecret, true));
    }

    [Fact]
    public void TheApiAsksAreParsedAndShownOnlyWhenConnected()
    {
        Assert.IsType<MediaAsk.Like>(MediaFeature.Parse("like"));
        Assert.IsType<MediaAsk.Devices>(MediaFeature.Parse("devcies"));
        Assert.Equal(new MediaAsk.Enqueue("Song x"), MediaFeature.Parse("Queue  Song x"));
        Assert.Equal(new MediaAsk.Playlist("gym"), MediaFeature.Parse("playlist gym"));
        Assert.Null(MediaFeature.Parse("queue "));

        Assert.Empty(MediaFeature.Rows(new MediaAsk.Like(), false));
        Assert.Single(MediaFeature.Rows(new MediaAsk.OnSpotify("x"), false));
        var on = MediaFeature.Rows(new MediaAsk.OnSpotify("x"), true);
        Assert.Equal(2, on.Count);
        Assert.Contains("Premium", on[0].Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlayOnSpotifyCallsTheApiOnlyOnEnterAndOpensTheFallback()
    {
        // MediaFeature builds the client on Spotify's own bases, so API paths carry the /v1 prefix.
        using var server = new Server((method, target, _, _) => (method, target) switch
        {
            ("POST", "/api/token") => (200, Tok("a")),
            ("GET", "/v1/search?q=x&type=track&limit=1") => (200, """{"tracks":{"items":[{"uri":"spotify:track:t1","name":"X"}]}}"""),
            ("PUT", "/v1/me/player/play") => (403, """{"error":{"status":403,"reason":"PREMIUM_REQUIRED"}}"""),
            _ => (500, "{}"),
        });
        var keys = Connected();
        var launcher = new FakeLauncher();
        var feature = new MediaFeature(new FakeBackend(), launcher, keys, keys, server);
        using var scope = new TaskScope();
        feature.Start(new FeatureCtx(new ConfigBox(Config()), null, new NullSink(), scope));
        await scope.ShutdownAsync();

        var rows = feature.Query(new Input("play x on spotify", "play x on spotify", SearchMode.Command, 1));
        Assert.Equal("Play x on Spotify", rows[0].Title);
        Assert.Empty(server.Seen);

        Assert.IsType<Outcome.HideLauncher>(await feature.Execute(rows[0], new FeatureAction(ActionKind.Primary), Ct));
        Assert.Equal("xdg-open spotify:track:t1", Assert.Single(launcher.Started));

        feature.Stop();
        Assert.Null(feature.Spotify);
        Assert.Single(feature.Query(new Input("play x on spotify", "play x on spotify", SearchMode.Command, 2)));
    }
}
