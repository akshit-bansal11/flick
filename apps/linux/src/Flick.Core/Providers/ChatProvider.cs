using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;

namespace Flick;

/// <summary>A streaming chat backend (the <c>Provider</c> trait of <c>crates/providers/src/lib.rs</c>).</summary>
internal interface IChatProvider
{
    /// <summary>What this provider was built from.</summary>
    ProviderSpec Spec { get; }

    /// <summary>A streamed completion. Failures throw <see cref="ProviderException"/>; cancelling <paramref name="cancellationToken"/> drops the connection.</summary>
    IAsyncEnumerable<ProviderDelta> Stream(ChatRequest request, CancellationToken cancellationToken);
}

/// <summary>The HTTP clients providers use (ADR-011 rule 6).</summary>
internal static class ProviderHttp
{
    /// <summary>Connect timeout of every provider call.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>The handler for provider calls, which carry keys: it never follows a redirect, so a key cannot be sent on to another host.</summary>
    public static SocketsHttpHandler KeyedHandler() => new() { AllowAutoRedirect = false, ConnectTimeout = ConnectTimeout };

    /// <summary>The handler for calls without a key (local detection): at most five redirects.</summary>
    public static SocketsHttpHandler PlainHandler() => new() { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, ConnectTimeout = ConnectTimeout };
}

/// <summary>
/// One provider over HTTP, either wire: the body from <see cref="AnthropicWire"/> or <see cref="OpenAiWire"/>, the key read from
/// <see cref="ISecretStore"/> only now and only for the bound host over https (http only to this machine), the reply read as it
/// streams (<see cref="HttpCompletionOption.ResponseHeadersRead"/>) through <see cref="SseParser"/>. Build <paramref name="http"/> on
/// <see cref="ProviderHttp.KeyedHandler"/>.
/// </summary>
internal sealed class HttpChatProvider(ProviderSpec spec, ISecretStore keys, HttpClient http) : IChatProvider
{
    /// <inheritdoc />
    public ProviderSpec Spec => spec;

    /// <inheritdoc />
    public async IAsyncEnumerable<ProviderDelta> Stream(ChatRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var anthropic = spec.Wire == WireKind.Anthropic;
        IWireStream wire = anthropic ? new AnthropicWire() : new OpenAiWire();
        var body = anthropic ? AnthropicWire.Body(spec, request) : OpenAiWire.Body(spec, request);
        using var message = new HttpRequestMessage(HttpMethod.Post, WireCommon.Join(spec.BaseUrl, anthropic ? "v1/messages" : "chat/completions"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (anthropic)
        {
            message.Headers.Add("anthropic-version", AnthropicWire.Version);
        }

        await Authorize(message, cancellationToken).ConfigureAwait(false);
        using var response = await Open(message, cancellationToken).ConfigureAwait(false);
        var stream = await Read(() => response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var parser = new SseParser();
            var buffer = new byte[8192];
            while (true)
            {
                var read = await Read(() => stream.ReadAsync(buffer, cancellationToken).AsTask(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw ProviderException.Decode(wire.EndedEarly);
                }

                var events = parser.Push(buffer.AsSpan(0, read));
                foreach (var sse in events)
                {
                    foreach (var delta in wire.Handle(sse))
                    {
                        yield return delta;
                        if (delta is ProviderDelta.Done)
                        {
                            yield break;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Sets the key header when the provider has a key: bound to <see cref="ProviderSpec.KeyHost"/>, which must be the base URL's host,
    /// sent only over https (http only to this machine). Mirrors <c>VaultKeys::key_for</c> and <c>http::authorize</c>.
    /// </summary>
    private async Task Authorize(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        if (spec.KeyHost is not { } bound)
        {
            return;
        }

        var actual = spec.BaseUrl.Host;
        if (!string.Equals(bound, actual, StringComparison.OrdinalIgnoreCase))
        {
            throw ProviderException.HostMismatch(bound, actual);
        }

        var name = SecretName.Provider(spec.Id, bound) ?? throw ProviderException.Decode("secret store unavailable");
        HostBinding.Check(spec.BaseUrl, bound);
        using var key = await keys.Read(name, cancellationToken).ConfigureAwait(false) ?? throw ProviderException.NoKey(bound);
        try
        {
            if (spec.Wire == WireKind.Anthropic)
            {
                message.Headers.Add("x-api-key", key.Reveal());
            }
            else
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Reveal());
            }
        }
        catch (FormatException)
        {
            throw ProviderException.Decode("key not header-safe");
        }
    }

    /// <summary>Sends and requires a 2xx status; the body of any other answer is discarded.</summary>
    private async Task<HttpResponseMessage> Open(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        var response = await Read(() => http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            response.Dispose();
            throw ProviderException.Status(code);
        }

        return response;
    }

    /// <summary>Runs one transport step, naming a failure by kind only (never the URL or the body). Cancellation by the caller passes through.</summary>
    private static async Task<T> Read<T>(Func<Task<T>> step, CancellationToken cancellationToken)
    {
        try
        {
            return await step().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw ProviderException.Timeout("response");
        }
        catch (HttpRequestException e)
        {
            throw ProviderException.Network(e.HttpRequestError == HttpRequestError.ConnectionError ? "connect failed" : "request failed");
        }
        catch (IOException)
        {
            throw ProviderException.Network("request failed");
        }
    }
}
