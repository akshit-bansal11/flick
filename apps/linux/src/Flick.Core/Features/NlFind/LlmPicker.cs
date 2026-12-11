using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Flick;

/// <summary>
/// The LLM picker (<c>crates/decision/src/llm.rs</c>): asks the user's own provider to choose a candidate. The prompt carries the phrase and
/// candidate names and parent folders only. Model output is untrusted: only an index and a probability that pass <see cref="ParseReply"/> leave
/// this class.
/// </summary>
internal sealed class LlmPicker(IChatProvider provider, TimeSpan timeout) : IDecisionEngine
{
    /// <summary>Longest reply read, in characters.</summary>
    public const int MaxReply = 4096;

    /// <inheritdoc />
    public string Id => "llm";

    /// <summary>The prompt, word for word as on Windows.</summary>
    public static string Prompt(ChoiceQuestion question)
    {
        var s = new StringBuilder("Choose the file that best matches the phrase. Reply with strict JSON only: {\"index\": <int>, \"p\": <0..1>}.\n");
        s.Append(CultureInfo.InvariantCulture, $"Phrase: {question.Phrase}\nCandidates:\n");
        for (var i = 0; i < question.Candidates.Count; i++)
        {
            var c = question.Candidates[i];
            s.Append(CultureInfo.InvariantCulture, $"{i}. {c.Name} (in {c.Parent})\n");
        }

        return s.ToString();
    }

    /// <summary>
    /// Strictly reads the model's reply for <paramref name="count"/> candidates: an optional <c>```json</c> fence, then exactly
    /// <c>{"index": int, "p": 0..1}</c> and nothing else. Throws <see cref="EngineException"/>.
    /// </summary>
    public static (int Index, double P) ParseReply(string raw, int count)
    {
        var s = raw.Trim();
        var fence = s.StartsWith("```json", StringComparison.Ordinal) ? 7 : s.StartsWith("```", StringComparison.Ordinal) ? 3 : 0;
        if (fence > 0)
        {
            s = s[fence..];
            if (!s.EndsWith("```", StringComparison.Ordinal))
            {
                throw EngineException.Bad("unclosed fence");
            }

            s = s[..^3].Trim();
        }

        try
        {
            using var document = JsonDocument.Parse(s);
            var root = document.RootElement;
            ulong? index = null;
            double? p = null;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in root.EnumerateObject())
                {
                    if (property.NameEquals("index") && index is null && property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetUInt64(out var i))
                    {
                        index = i;
                    }
                    else if (property.NameEquals("p") && p is null && property.Value.ValueKind == JsonValueKind.Number)
                    {
                        p = property.Value.GetDouble();
                    }
                    else
                    {
                        throw EngineException.Bad("not strict json");
                    }
                }
            }

            if (index is not { } at || p is not { } value)
            {
                throw EngineException.Bad("not strict json");
            }

            if (at >= (ulong)count)
            {
                throw EngineException.Bad("index out of range");
            }

            if (value is < 0 or > 1)
            {
                throw EngineException.Bad("p out of range");
            }

            return ((int)at, value);
        }
        catch (JsonException)
        {
            throw EngineException.Bad("not strict json");
        }
    }

    /// <inheritdoc />
    public async Task<ChoiceAnswer> Choose(ChoiceQuestion question, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var reply = new StringBuilder();
        try
        {
            await foreach (var delta in provider.Stream(new ChatRequest([ChatMessage.User(Prompt(question))], null), limit.Token).ConfigureAwait(false))
            {
                if (delta is ProviderDelta.Done)
                {
                    break;
                }

                if (delta is ProviderDelta.Text text)
                {
                    if (reply.Length + text.Value.Length > MaxReply)
                    {
                        throw EngineException.Bad("reply too long");
                    }

                    reply.Append(text.Value);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw EngineException.TimedOut();
        }
        catch (ProviderException e)
        {
            throw EngineException.Unreachable(e.Message);
        }

        var (index, p) = ParseReply(reply.ToString(), question.Candidates.Count);
        return new ChoiceAnswer(index, p, Id);
    }
}
