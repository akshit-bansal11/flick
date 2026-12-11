using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The shared vectors of the secret check, the redactor and the provider clients, written by the Rust tests.</summary>
public sealed class ProviderVectorTests
{
    [Fact]
    public void SecretDetectionMatchesRust()
    {
        var rows = Vectors.Rows("secrets.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal("S", row[0]);
            Assert.True(row[2] == (SecretDetector.Find(row[1])?.ToString() ?? "-"), $"secrets.txt: {row[1]}");
        }
    }

    [Fact]
    public void RedactionMatchesRust()
    {
        var rows = Vectors.Rows("redact.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal("R", row[0]);
            var redactor = new Redactor();
            if (row[1] != "-")
            {
                foreach (var literal in row[1].Split(" ; "))
                {
                    redactor.Register(literal);
                }
            }

            Assert.Equal(row[3], redactor.Redact(row[2]));
        }
    }

    [Fact]
    public void SseParserMatchesRust()
    {
        var rows = Vectors.Rows("sse.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal("S", row[0]);
            var chunks = row[1].Split(' ').Select(Convert.FromHexString).ToArray();
            var parser = new SseParser();
            var events = chunks.SelectMany(chunk => parser.Push(chunk)).ToList();
            Assert.Equal(row[2], Show(events));

            // Every two-way split of the whole input gives the same events.
            var whole = chunks.SelectMany(c => c).ToArray();
            for (var at = 0; at <= whole.Length; at++)
            {
                var split = new SseParser();
                var again = split.Push(whole.AsSpan(0, at));
                again.AddRange(split.Push(whole.AsSpan(at)));
                Assert.Equal(row[2], Show(again));
            }
        }
    }

    [Fact]
    public void RequestBodiesMatchRust()
    {
        var rows = Vectors.Rows("wire.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal("W", row[0]);
            var wire = row[1] == "anthropic" ? WireKind.Anthropic : WireKind.OpenAi;
            var spec = new ProviderSpec("vector", wire, new Uri("https://example.test/v1"), row[2], null, bool.Parse(row[3]));
            var request = new ChatRequest(Messages(row[7]), row[4] == "-" ? null : row[4], int.Parse(row[5], System.Globalization.CultureInfo.InvariantCulture), row[6] == "-" ? null : row[6]);
            JsonObject? body;
            try
            {
                body = wire == WireKind.Anthropic ? AnthropicWire.Body(spec, request) : OpenAiWire.Body(spec, request);
            }
            catch (ProviderException e) when (e.Kind == ProviderErrorKind.Decode)
            {
                body = null;
            }

            if (row[8] == "-")
            {
                Assert.Null(body);
                continue;
            }

            Assert.NotNull(body);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(row[8]), JsonNode.Parse(body.ToJsonString())), $"wire.txt: {row[8]}\ngot {body.ToJsonString()}");
        }
    }

    [Fact]
    public void PresetsEffortAndVisionMatchRust()
    {
        var rows = Vectors.Rows("presets.txt");
        var presets = rows.Where(r => r[0] == "P").ToList();
        Assert.Equal(presets.Count, ProviderPresets.All.Count);
        for (var i = 0; i < presets.Count; i++)
        {
            var (row, preset) = (presets[i], ProviderPresets.All[i]);
            Assert.Equal(row[1], preset.Id);
            Assert.Equal(row[2], preset.Title);
            Assert.Equal(row[3], preset.Group.ToString());
            Assert.Equal(row[4], preset.Wire == WireKind.Anthropic ? "anthropic" : "openai");
            Assert.Equal(row[5] == "-" ? string.Empty : row[5], preset.DefaultBaseUrl);
            Assert.Equal(bool.Parse(row[6]), preset.KeyRequired);
            Assert.Equal(bool.Parse(row[7]), preset.SupportsEffort);
        }

        foreach (var row in rows.Where(r => r[0] == "V"))
        {
            var wire = row[1] == "anthropic" ? WireKind.Anthropic : WireKind.OpenAi;
            Assert.True(bool.Parse(row[3]) == ProviderRules.SupportsVision(wire, row[2]), $"presets.txt vision: {row[2]}");
        }

        foreach (var row in rows.Where(r => r[0] == "E"))
        {
            Assert.Equal(row[2] == "-" ? null : row[2], ProviderRules.ParseEffort(row[1]));
        }

        Assert.Contains(rows, r => r[0] == "V");
        Assert.Contains(rows, r => r[0] == "E");
    }

    private static string Show(List<SseEvent> events) =>
        events.Count == 0 ? "-" : string.Join(" ;; ", events.Select(e => $"{e.Event ?? "-"}>{e.Data}"));

    private static List<ChatMessage> Messages(string json)
    {
        List<ChatMessage> messages = [];
        foreach (var node in JsonNode.Parse(json)!.AsArray())
        {
            var role = node!["role"]!.GetValue<string>() switch
            {
                "system" => ChatRole.System,
                "user" => ChatRole.User,
                _ => ChatRole.Assistant,
            };
            var images = node["images"] is JsonArray list ? list.Select(i => new PngImage(i!.GetValue<string>())).ToList() : [];
            messages.Add(new ChatMessage(role, node["content"]!.GetValue<string>(), images));
        }

        return messages;
    }
}
