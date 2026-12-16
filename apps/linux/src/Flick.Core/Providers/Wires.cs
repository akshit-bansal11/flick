using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Turns the server-sent events of one wire into deltas. One instance per stream.</summary>
internal interface IWireStream
{
    /// <summary>The decode error when the body ends before the wire's final event.</summary>
    string EndedEarly { get; }

    /// <summary>The deltas of <paramref name="sse"/>. A <see cref="ProviderDelta.Done"/> ends the stream; an error event throws <see cref="ProviderException"/>.</summary>
    IReadOnlyList<ProviderDelta> Handle(SseEvent sse);
}

/// <summary>Shared pieces of the two wires.</summary>
internal static class WireCommon
{
    /// <summary>The default system prompt of both wires.</summary>
    public const string SystemPrompt = "Answer directly and briefly. Markdown is allowed.";

    /// <summary><paramref name="baseUrl"/> without its trailing slashes, then <c>/</c> and <paramref name="path"/>.</summary>
    public static Uri Join(Uri baseUrl, string path) => new($"{baseUrl.AbsoluteUri.TrimEnd('/')}/{path}");

    /// <summary>The JSON of an event's data; null when it is not JSON.</summary>
    public static JsonNode? Parse(string data)
    {
        try
        {
            return JsonNode.Parse(data);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The string at <paramref name="node"/>, or null.</summary>
    public static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The token count at <paramref name="node"/> clamped to <see cref="uint"/>, or null when it is not a whole non-negative number.</summary>
    public static uint? Count(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<ulong>(out var n) ? (uint)Math.Min(n, uint.MaxValue) : null;
}

/// <summary>
/// The Anthropic Messages wire (<c>crates/providers/src/anthropic.rs</c>): never <c>temperature</c>, <c>top_p</c>, <c>top_k</c> or an
/// assistant prefill; effort only as <c>output_config.effort</c>; <c>thinking</c> never sent.
/// </summary>
internal sealed class AnthropicWire : IWireStream
{
    /// <summary>The <c>anthropic-version</c> header value.</summary>
    public const string Version = "2023-06-01";

    private ProviderUsage usage;
    private bool thinking;

    /// <inheritdoc />
    public string EndedEarly => "stream ended without message_stop";

    /// <summary>The streamed <c>/v1/messages</c> body, pinned by <c>vectors/wire.txt</c>. Throws a decode error when the last message is not the user's.</summary>
    public static JsonObject Body(ProviderSpec spec, ChatRequest request)
    {
        if (request.Messages.Count == 0 || request.Messages[^1].Role != ChatRole.User)
        {
            throw ProviderException.Decode("last message must be from the user");
        }

        if (request.Messages.Any(m => m.Videos.Count > 0))
        {
            throw ProviderException.Decode("video input is not supported");
        }

        var messages = new JsonArray();
        foreach (var message in request.Messages)
        {
            if (message.Role == ChatRole.System)
            {
                continue;
            }

            var content = message.Role == ChatRole.User ? UserContent(message) : JsonValue.Create(message.Content);
            messages.Add(new JsonObject { ["role"] = message.Role == ChatRole.User ? "user" : "assistant", ["content"] = content });
        }

        var body = new JsonObject
        {
            ["model"] = spec.Model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System ?? WireCommon.SystemPrompt,
            ["messages"] = messages,
            ["stream"] = true,
        };
        if (spec.SupportsEffort && request.Effort is { } level)
        {
            body["output_config"] = new JsonObject { ["effort"] = level };
        }

        return body;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProviderDelta> Handle(SseEvent sse)
    {
        var root = WireCommon.Parse(sse.Data) ?? throw ProviderException.Decode("event json");
        List<ProviderDelta> output = [];
        switch (WireCommon.Str(root["type"]))
        {
            case "message_start":
                ReadUsage(root["message"]?["usage"]);
                break;
            case "content_block_start" when WireCommon.Str(root["content_block"]?["type"]) == "thinking":
                MarkThinking(output);
                break;
            case "content_block_delta":
                var delta = root["delta"];
                switch (WireCommon.Str(delta?["type"]))
                {
                    case "text_delta" when WireCommon.Str(delta?["text"]) is { Length: > 0 } text:
                        output.Add(new ProviderDelta.Text(text));
                        break;
                    case "thinking_delta":
                        MarkThinking(output);
                        break;
                }

                break;
            case "content_block_stop":
                thinking = false;
                break;
            case "message_delta":
                ReadUsage(root["usage"]);
                break;
            case "message_stop":
                output.Add(new ProviderDelta.Done(usage));
                break;
            case "error":
                // The HTTP status the same condition would carry; the message is never kept.
                throw WireCommon.Str(root["error"]?["type"]) switch
                {
                    "overloaded_error" => ProviderException.Status(529),
                    "api_error" => ProviderException.Status(500),
                    "rate_limit_error" => ProviderException.Status(429),
                    _ => ProviderException.Decode("stream error event"),
                };
        }

        return output;
    }

    // A user turn: the plain string, or image blocks then the text block.
    private static JsonNode? UserContent(ChatMessage message)
    {
        if (message.Images.Count == 0)
        {
            return JsonValue.Create(message.Content);
        }

        var blocks = new JsonArray();
        foreach (var image in message.Images)
        {
            blocks.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = image.Base64 },
            });
        }

        blocks.Add(new JsonObject { ["type"] = "text", ["text"] = message.Content });
        return blocks;
    }

    private void ReadUsage(JsonNode? node)
    {
        usage = new ProviderUsage(
            WireCommon.Count(node?["input_tokens"]) ?? usage.PromptTokens,
            WireCommon.Count(node?["output_tokens"]) ?? usage.CompletionTokens);
    }

    private void MarkThinking(List<ProviderDelta> output)
    {
        if (!thinking)
        {
            thinking = true;
            output.Add(new ProviderDelta.Thinking());
        }
    }
}

/// <summary>The OpenAI-compatible chat completions wire (<c>crates/providers/src/openai_compat.rs</c>).</summary>
internal sealed class OpenAiWire : IWireStream
{
    private ProviderUsage usage;
    private bool thinking;

    /// <inheritdoc />
    public string EndedEarly => "stream ended without [DONE]";

    /// <summary>The streamed <c>/chat/completions</c> body, pinned by <c>vectors/wire.txt</c>.</summary>
    public static JsonObject Body(ProviderSpec spec, ChatRequest request)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = request.System ?? WireCommon.SystemPrompt } };
        foreach (var message in request.Messages)
        {
            messages.Add(new JsonObject { ["role"] = RoleName(message.Role), ["content"] = Content(message) });
        }

        var body = new JsonObject
        {
            ["model"] = spec.Model,
            ["messages"] = messages,
            ["stream"] = true,
            ["max_tokens"] = request.MaxTokens,
        };
        if (spec.SupportsEffort && request.Effort is { } level)
        {
            body["reasoning_effort"] = level;
        }

        return body;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProviderDelta> Handle(SseEvent sse)
    {
        if (sse.Data.Trim() == "[DONE]")
        {
            return [new ProviderDelta.Done(usage)];
        }

        var root = WireCommon.Parse(sse.Data) ?? throw ProviderException.Decode("event json");
        List<ProviderDelta> output = [];
        if (root["usage"] is JsonObject reported)
        {
            // As serde's Usage: a missing count is 0, and a count that is not a number drops the whole object.
            var prompt = reported["prompt_tokens"];
            var completion = reported["completion_tokens"];
            if ((prompt is null || WireCommon.Count(prompt) is not null) && (completion is null || WireCommon.Count(completion) is not null))
            {
                usage = new ProviderUsage(WireCommon.Count(prompt) ?? 0, WireCommon.Count(completion) ?? 0);
            }
        }

        var delta = (root["choices"] as JsonArray) is { Count: > 0 } choices ? choices[0]?["delta"] : null;
        var reasoning = WireCommon.Str(delta?["reasoning_content"]) is { Length: > 0 } || WireCommon.Str(delta?["reasoning"]) is { Length: > 0 };
        if (reasoning && !thinking)
        {
            thinking = true;
            output.Add(new ProviderDelta.Thinking());
        }

        if (WireCommon.Str(delta?["content"]) is { Length: > 0 } text)
        {
            thinking = false;
            output.Add(new ProviderDelta.Text(text));
        }

        return output;
    }

    private static string RoleName(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.User => "user",
        _ => "assistant",
    };

    // A turn: the plain string, or the text part, then one image_url part per image, then one video_url part per clip.
    private static JsonNode? Content(ChatMessage message)
    {
        if (message.Images.Count == 0 && message.Videos.Count == 0)
        {
            return JsonValue.Create(message.Content);
        }

        var parts = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = message.Content } };
        foreach (var image in message.Images)
        {
            parts.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:image/png;base64,{image.Base64}" } });
        }

        foreach (var clip in message.Videos)
        {
            parts.Add(new JsonObject { ["type"] = "video_url", ["video_url"] = new JsonObject { ["url"] = $"data:video/mp4;base64,{clip.Base64}" } });
        }

        return parts;
    }
}
