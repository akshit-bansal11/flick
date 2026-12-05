using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Where a secret lives: the desktop keyring (Secret Service). Secrets are bound to one host and never touch config, SQLite or logs (ADR-011).</summary>
internal interface ISecretStore
{
    /// <summary>The secret saved under <paramref name="id"/> for <paramref name="host"/>; null when none is saved for that host.</summary>
    Task<string?> Get(string id, string host, CancellationToken cancellationToken);
}

/// <summary>A finished HTTP exchange: the status and the capped body.</summary>
internal sealed record CaptureReply(int Status, byte[] Body, int? RetryAfterSeconds);

/// <summary>The HTTP side of capture: webhook and Notion, as <c>webhook.rs</c>, <c>notion.rs</c> and <c>send</c> in <c>capture/mod.rs</c>.</summary>
internal static class CaptureNet
{
    /// <summary>The webhook retry delays after a network error or a 5xx.</summary>
    public static readonly TimeSpan[] WebhookDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>The host Notion's token is bound to.</summary>
    public const string NotionHost = "api.notion.com";

    /// <summary>The production Notion base URL.</summary>
    public const string NotionBase = "https://api.notion.com";

    private const int MaxBody = 1 << 20;
    private const int MaxRetryAfterSeconds = 5;
    private const string NotionVersion = "2026-03-11";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Sends the request <paramref name="make"/> builds. With <paramref name="delays"/> null it retries once on a 429 after Retry-After; otherwise after each delay on a network error or a 5xx. Never follows up on a 4xx.</summary>
    public static async Task<CaptureReply> Send(HttpClient http, Func<HttpRequestMessage> make, IReadOnlyList<TimeSpan>? delays, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            CaptureReply? reply = null;
            try
            {
                reply = await Once(http, make(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                if (delays is null || attempt >= delays.Count)
                {
                    throw FeatureException.Other("Could not reach the service");
                }
            }

            TimeSpan? wait = null;
            if (delays is null)
            {
                if (reply is { Status: 429 } && attempt == 0)
                {
                    wait = TimeSpan.FromSeconds(Math.Min(reply.RetryAfterSeconds ?? 1, MaxRetryAfterSeconds));
                }
            }
            else if ((reply is null || reply.Status >= 500) && attempt < delays.Count)
            {
                wait = delays[attempt];
            }

            if (wait is not { } pause)
            {
                return reply ?? throw FeatureException.Other("Could not reach the service");
            }

            await Task.Delay(pause, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Posts <paramref name="body"/> to the webhook <paramref name="url"/>. The URL must be on <paramref name="boundHost"/> (https; http only for loopback), so a changed host never receives the secret.</summary>
    public static async Task PostWebhook(HttpClient http, string url, string boundHost, JsonNode body, IReadOnlyList<TimeSpan> delays, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw FeatureException.Other("The webhook URL is not a valid URL");
        }

        CheckUrl(uri, boundHost);
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        var reply = await Send(http, () => Json(HttpMethod.Post, uri, bytes), delays, cancellationToken).ConfigureAwait(false);
        if (reply.Status is < 200 or > 299)
        {
            throw FeatureException.Other($"The service returned status {reply.Status}");
        }
    }

    /// <summary>Allows only <paramref name="boundHost"/>, over https (http only for loopback).</summary>
    public static void CheckUrl(Uri uri, string boundHost)
    {
        if (!string.Equals(uri.Host, boundHost, StringComparison.OrdinalIgnoreCase))
        {
            throw FeatureException.Other("The webhook URL's host does not match the saved host");
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw FeatureException.Other("The webhook URL must use https");
        }
    }

    /// <summary>Reads the database once: its first data source, then the properties. Returns the property names and types in order.</summary>
    public static async Task<NotionSchema> LoadSchema(HttpClient http, string baseUrl, string token, string databaseId, CancellationToken cancellationToken)
    {
        var database = await Send(http, () => Notion(HttpMethod.Get, $"{baseUrl}/v1/databases/{Uri.EscapeDataString(databaseId)}", token), null, cancellationToken).ConfigureAwait(false);

        // Not a database (or no data_sources field): treat the id as a data source id.
        var dataSource = database.Status == 200 && Parse(database.Body)?["data_sources"] is JsonArray { Count: > 0 } sources && sources[0]?["id"] is JsonValue id && id.TryGetValue<string>(out var found)
            ? found
            : databaseId;
        var reply = await Send(http, () => Notion(HttpMethod.Get, $"{baseUrl}/v1/data_sources/{Uri.EscapeDataString(dataSource)}", token), null, cancellationToken).ConfigureAwait(false);
        if (reply.Status != 200)
        {
            throw NotionError(reply.Status);
        }

        var root = Parse(reply.Body) ?? throw FeatureException.Other("Notion sent an unreadable reply");
        List<(string Name, string Type)> properties = [];
        if (root["properties"] is JsonObject map)
        {
            foreach (var (name, property) in map)
            {
                if (property?["type"] is JsonValue type && type.TryGetValue<string>(out var kind))
                {
                    properties.Add((name, kind));
                }
            }
        }

        return new NotionSchema(dataSource, properties);
    }

    /// <summary>Creates the page. One retry on a 429, waiting Retry-After (at most 5 s).</summary>
    public static async Task CreatePage(HttpClient http, string baseUrl, string token, JsonNode body, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        var reply = await Send(
            http,
            () =>
            {
                var request = Notion(HttpMethod.Post, $"{baseUrl}/v1/pages", token);
                request.Content = new ByteArrayContent(bytes);
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                return request;
            },
            null,
            cancellationToken).ConfigureAwait(false);
        if (reply.Status is < 200 or > 299)
        {
            throw NotionError(reply.Status);
        }
    }

    private static HttpRequestMessage Json(HttpMethod method, Uri uri, byte[] bytes)
    {
        var request = new HttpRequestMessage(method, uri) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return request;
    }

    private static HttpRequestMessage Notion(HttpMethod method, string url, string token)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Notion-Version", NotionVersion);
        return request;
    }

    private static FeatureException NotionError(int status) => status switch
    {
        401 or 403 => FeatureException.Other("Notion refused the token - share the database with your integration"),
        404 => FeatureException.Other("Notion database not found - check the database ID"),
        400 => FeatureException.Other("Notion rejected the entry - check the property types"),
        _ => FeatureException.Other($"The service returned status {status}"),
    };

    private static JsonNode? Parse(byte[] body)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<CaptureReply> Once(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using (request)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var retryAfter = response.Headers.RetryAfter?.Delta is { } delta ? (int?)Math.Ceiling(delta.TotalSeconds) : null;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
            {
                memory.Write(buffer, 0, read);
                if (memory.Length > MaxBody)
                {
                    throw FeatureException.Other("The reply was too large");
                }
            }

            return new CaptureReply((int)response.StatusCode, memory.ToArray(), retryAfter);
        }
    }
}

/// <summary>Property names and types of the Notion data source, as <c>Schema</c> in <c>notion.rs</c>.</summary>
internal sealed class NotionSchema(string dataSourceId, IReadOnlyList<(string Name, string Type)> properties)
{
    /// <summary>Number of properties read from the data source.</summary>
    public int PropertyCount => properties.Count;

    /// <summary>The <c>POST /v1/pages</c> body: title from the text, number from the amount, date from the date (default today), multi_select from the tags. Properties the database lacks are skipped.</summary>
    public JsonNode Page(Captured captured, DateOnly today)
    {
        var title = First("title") ?? throw FeatureException.Other("The Notion database has no title property");
        var map = new JsonObject
        {
            [title] = new JsonObject { ["title"] = new JsonArray(new JsonObject { ["text"] = new JsonObject { ["content"] = captured.Text } }) },
        };
        if (captured.Amount is { } amount && First("number") is { } number)
        {
            map[number] = new JsonObject { ["number"] = amount };
        }

        if (First("date") is { } date)
        {
            map[date] = new JsonObject { ["date"] = new JsonObject { ["start"] = (captured.Date ?? today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } };
        }

        if (captured.Tags.Count > 0 && First("multi_select") is { } select)
        {
            map[select] = new JsonObject { ["multi_select"] = new JsonArray([.. captured.Tags.Select(tag => (JsonNode?)new JsonObject { ["name"] = tag })]) };
        }

        return new JsonObject
        {
            ["parent"] = new JsonObject { ["type"] = "data_source_id", ["data_source_id"] = dataSourceId },
            ["properties"] = map,
        };
    }

    private string? First(string type)
    {
        foreach (var (name, kind) in properties)
        {
            if (kind == type)
            {
                return name;
            }
        }

        return null;
    }
}
