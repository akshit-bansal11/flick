using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>A candidate file as an engine sees it: its name and parent folder only, never its contents (ADR-005).</summary>
/// <param name="Name">File name.</param>
/// <param name="Parent">Parent folder path.</param>
internal sealed record Candidate(string Name, string Parent);

/// <summary>One Choice question for a decision engine (<c>crates/decision/src/types.rs</c>).</summary>
/// <param name="Phrase">The user's phrase.</param>
/// <param name="Candidates">At most <see cref="DecisionEngines.MaxCandidates"/> candidates.</param>
internal sealed record ChoiceQuestion(string Phrase, IReadOnlyList<Candidate> Candidates);

/// <summary>An engine's validated answer.</summary>
/// <param name="Index">Index into the question's candidates.</param>
/// <param name="P">Confidence, 0 to 1.</param>
/// <param name="Engine">Id of the engine that answered: <c>laya</c>, <c>kev</c>, <c>jev</c>, <c>custom</c> or <c>llm</c>.</param>
internal sealed record ChoiceAnswer(int Index, double P, string Engine);

/// <summary>Which way an engine failed (<c>EngineError</c>).</summary>
internal enum EngineErrorKind
{
    /// <summary>The engine could not be reached, or the request was refused before it was sent.</summary>
    Unreachable,

    /// <summary>The engine answered with something unusable.</summary>
    BadResponse,

    /// <summary>No answer within the engine's timeout.</summary>
    Timeout,
}

/// <summary>A decision engine failure. Its message never holds a key, a URL with a key, or the reply body.</summary>
internal sealed class EngineException : Exception
{
    private EngineException(EngineErrorKind kind, string message)
        : base(message) => Kind = kind;

    /// <summary>Which failure this is.</summary>
    public EngineErrorKind Kind { get; }

    /// <summary>Not reached, or refused before sending.</summary>
    public static EngineException Unreachable(string what) => new(EngineErrorKind.Unreachable, $"engine unreachable: {what}");

    /// <summary>An unusable reply.</summary>
    public static EngineException Bad(string what) => new(EngineErrorKind.BadResponse, $"bad engine response: {what}");

    /// <summary>Timed out.</summary>
    public static EngineException TimedOut() => new(EngineErrorKind.Timeout, "engine timed out");
}

/// <summary>A decision engine that answers a Choice question (the <c>DecisionEngine</c> trait). Failures throw <see cref="EngineException"/>.</summary>
internal interface IDecisionEngine
{
    /// <summary><c>laya</c>, <c>kev</c>, <c>jev</c>, <c>custom</c> or <c>llm</c>.</summary>
    string Id { get; }

    /// <summary>Picks one candidate of <paramref name="question"/>.</summary>
    Task<ChoiceAnswer> Choose(ChoiceQuestion question, CancellationToken cancellationToken);
}

/// <summary>
/// The optional decision engines of the natural-language finder (ADR-005, <c>build_engines</c> and <c>resolve</c> in
/// <c>crates/features/src/nlfind/mod.rs</c>): which are built from <c>[decision]</c>, and the chain that asks them in order. Every engine is
/// off by default; an engine sees the phrase and candidate names and parent folders only.
/// </summary>
internal static class DecisionEngines
{
    /// <summary>Most candidates a question carries.</summary>
    public const int MaxCandidates = 8;

    /// <summary>Request timeout of an engine without <c>timeout_ms</c>.</summary>
    public const long DefaultTimeoutMs = 3000;

    /// <summary>The question for <paramref name="phrase"/>: the first <paramref name="max"/> candidates, clamped to 1 to <see cref="MaxCandidates"/>.</summary>
    public static ChoiceQuestion Question(string phrase, IEnumerable<Candidate> candidates, uint max) =>
        new(phrase, [.. candidates.Take((int)Math.Clamp(max, 1u, (uint)MaxCandidates))]);

    /// <summary>
    /// The engines enabled in <paramref name="config"/>, in its order and usable by config: a service engine needs a base URL, and the LLM
    /// picker needs <paramref name="provider"/> (the user's first provider). Keys are read from <paramref name="keys"/> only when a question is
    /// sent; build <paramref name="http"/> on <see cref="ProviderHttp.KeyedHandler"/>.
    /// </summary>
    public static List<IDecisionEngine> Build(DecisionConfig config, IChatProvider? provider, ISecretStore keys, HttpClient http)
    {
        var engines = new List<IDecisionEngine>();
        foreach (var id in config.Order)
        {
            if (!config.Engines.TryGetValue(id, out var entry) || !entry.Enabled)
            {
                continue;
            }

            var timeout = TimeSpan.FromMilliseconds(entry.TimeoutMs ?? DefaultTimeoutMs);
            if (id == "llm")
            {
                if (provider is not null)
                {
                    engines.Add(new LlmPicker(provider, timeout));
                }
            }
            else if ((id is "laya" or "kev" or "jev" or "custom") && Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out var baseUrl))
            {
                engines.Add(new SystemOneEngine(id, baseUrl, entry.KeyHost, timeout, keys, http));
            }
        }

        return engines;
    }

    /// <summary>
    /// Asks <paramref name="engines"/> in order. A failing engine is skipped; the first answer ends the chain, and it is accepted only when its
    /// confidence reaches <paramref name="threshold"/> and <paramref name="mayOpen"/> allows its candidate (the safe-open rule). Null when
    /// nothing was accepted: the finder then lists the candidates. Model output only ever selects an index here; it never runs anything.
    /// </summary>
    public static async Task<ChoiceAnswer?> Pick(
        IReadOnlyList<IDecisionEngine> engines, ChoiceQuestion question, double threshold, Func<int, bool> mayOpen, CancellationToken cancellationToken)
    {
        foreach (var engine in engines)
        {
            ChoiceAnswer answer;
            try
            {
                answer = await engine.Choose(question, cancellationToken).ConfigureAwait(false);
            }
            catch (EngineException)
            {
                continue;
            }

            return answer.P >= threshold && answer.Index >= 0 && answer.Index < question.Candidates.Count && mayOpen(answer.Index) ? answer : null;
        }

        return null;
    }
}

/// <summary>
/// A <c>/v1/systemone</c> engine: Laya, Kev, Jev or Custom (<c>crates/decision/src/systemone.rs</c>). POSTs <c>{state, model, questions}</c>
/// carrying the phrase and candidate names and parent folders only; reads <c>answers.pick</c>. Sends nothing unless the URL passes host
/// binding (https, plain http only to this machine), and a key only to its bound host. No redirects, 2 s connect, a 64 KB reply cap.
/// </summary>
internal sealed class SystemOneEngine(string id, Uri baseUrl, string? keyHost, TimeSpan timeout, ISecretStore keys, HttpClient http) : IDecisionEngine
{
    /// <summary>Reply body cap in bytes.</summary>
    public const int MaxBody = 64 * 1024;

    private const string Qid = "pick";

    /// <inheritdoc />
    public string Id => id;

    /// <summary>The request body: exactly <c>state.phrase</c>, <c>model</c> and one choice question whose criteria are <c>name in parent</c>.</summary>
    public static JsonObject Body(string id, ChoiceQuestion question)
    {
        var criteria = new JsonObject();
        for (var i = 0; i < question.Candidates.Count; i++)
        {
            var c = question.Candidates[i];
            criteria[i.ToString(CultureInfo.InvariantCulture)] = $"{c.Name} in {c.Parent}";
        }

        return new JsonObject
        {
            ["state"] = new JsonObject { ["phrase"] = question.Phrase },
            ["model"] = $"{id}-latest",
            ["questions"] = new JsonObject
            {
                [Qid] = new JsonObject
                {
                    ["type"] = "choice",
                    ["instructions"] = "Pick the file the user's phrase most likely describes.",
                    ["criteria"] = criteria,
                },
            },
        };
    }

    /// <summary>The answer in <paramref name="body"/> for a question of <paramref name="count"/> candidates; throws <see cref="EngineException"/>.</summary>
    public static ChoiceAnswer Parse(string id, int count, ReadOnlySpan<byte> body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body.ToArray());
        }
        catch (JsonException)
        {
            throw EngineException.Bad("malformed json");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("answers", out var answers) || answers.ValueKind != JsonValueKind.Object
                || !answers.TryGetProperty(Qid, out var answer) || answer.ValueKind != JsonValueKind.Object)
            {
                throw EngineException.Bad("missing answer");
            }

            if (!answer.TryGetProperty("choice", out var choiceElement) || choiceElement.ValueKind != JsonValueKind.String
                || !int.TryParse(choiceElement.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                throw EngineException.Bad("choice not an index");
            }

            if (index >= count)
            {
                throw EngineException.Bad("index out of range");
            }

            var choice = choiceElement.GetString() ?? string.Empty;
            double? p = null;
            if (answer.TryGetProperty("probabilities", out var probabilities) && probabilities.ValueKind == JsonValueKind.Object
                && probabilities.TryGetProperty(choice, out var listed) && listed.ValueKind == JsonValueKind.Number)
            {
                p = listed.GetDouble();
            }
            else if (answer.TryGetProperty("confidence", out var confidence) && confidence.ValueKind == JsonValueKind.Number)
            {
                p = confidence.GetDouble();
            }

            if (p is not { } value)
            {
                throw EngineException.Bad("no probability");
            }

            if (value is < 0 or > 1)
            {
                throw EngineException.Bad("p out of range");
            }

            return new ChoiceAnswer(index, value, id);
        }
    }

    /// <inheritdoc />
    public async Task<ChoiceAnswer> Choose(ChoiceQuestion question, CancellationToken cancellationToken)
    {
        var url = new Uri(baseUrl, "/v1/systemone");
        var bound = keyHost ?? url.Host.Trim('[', ']');
        try
        {
            // The phrase and file names must not go over plain http to a remote host either, key or not.
            HostBinding.Check(url, bound);
        }
        catch (ProviderException e)
        {
            throw EngineException.Unreachable(e.Message);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(Body(id, question).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            if (SecretName.Engine(id, bound) is { } name)
            {
                using var key = await keys.Read(name, limit.Token).ConfigureAwait(false);
                if (key is not null)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Reveal());
                }
            }

            if (id == "jev" && request.Headers.Authorization is null)
            {
                throw EngineException.Unreachable("no key stored for jev");
            }

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw EngineException.Bad($"status {(int)response.StatusCode}");
            }

            var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var body = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
                {
                    if (body.Length + read > MaxBody)
                    {
                        throw EngineException.Bad("response too large");
                    }

                    body.Write(buffer, 0, read);
                }

                return Parse(id, question.Candidates.Count, body.GetBuffer().AsSpan(0, (int)body.Length));
            }
        }
        catch (FormatException)
        {
            throw EngineException.Unreachable("key not header-safe");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw EngineException.TimedOut();
        }
        catch (HttpRequestException e)
        {
            throw EngineException.Unreachable(e.HttpRequestError == HttpRequestError.ConnectionError ? "connect failed" : "request failed");
        }
        catch (IOException)
        {
            throw EngineException.Unreachable("request failed");
        }
    }
}
