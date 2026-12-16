using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// The model-list parsers (<c>crates/providers/src/lists/*.rs</c>, <c>anthropic.rs</c>): each reads an already fetched body and reports only
/// what the API said, so a missing field stays null for the catalog to fill. Pure; a body of the wrong shape gives an empty list.
/// </summary>
internal static class ModelLists
{
    /// <summary>Most models kept from one list.</summary>
    public const int MaxFetched = 2000;

    // Effort levels offered for an OpenRouter model that lists `reasoning`: the docs name more values but not which model takes which.
    private static readonly string[] ReasoningEfforts = ["low", "medium", "high"];

    /// <summary>The models of an OpenAI-wire <c>GET /models</c> body for preset <paramref name="presetId"/>; presets without a richer list report ids only.</summary>
    public static IReadOnlyList<ModelInfo> Parse(string presetId, JsonNode? body) => presetId switch
    {
        "openrouter" => OpenRouter(body),
        "gemini" => Gemini(body),
        "llamacpp" => LlamaCpp(body),
        _ => Ids(body),
    };

    /// <summary>The active models of an Anthropic <c>GET /v1/models</c> body, each with the effort levels and image input its capabilities mark supported.</summary>
    public static IReadOnlyList<ModelInfo> Anthropic(JsonNode? body)
    {
        List<ModelInfo> models = [];
        foreach (var model in Items(body.Field("data")))
        {
            if (WireCommon.Str(model["lifecycle"]) is { } lifecycle && lifecycle != "active")
            {
                continue;
            }

            if (WireCommon.Str(model["id"]) is not { } id)
            {
                continue;
            }

            var effort = model.Field("capabilities").Field("effort");
            var efforts = ProviderRules.EffortLevels.Where(level => Flag(effort.Field("supported")) == true && Flag(effort.Field(level).Field("supported")) == true).ToList();
            models.Add(new ModelInfo(id, efforts, Flag(model.Field("capabilities").Field("image_input").Field("supported"))));
        }

        return [.. models.Take(MaxFetched)];
    }

    /// <summary>The language models of an LM Studio <c>GET /api/v1/models</c> body: vision and the reasoning options it allows.</summary>
    public static IReadOnlyList<ModelInfo> LmStudio(JsonNode? body)
    {
        List<ModelInfo> models = [];
        foreach (var model in Items(body.Field("models")))
        {
            if (WireCommon.Str(model["type"]) is { } type && type != "llm")
            {
                continue;
            }

            if (WireCommon.Str(model["key"]) is not { } key)
            {
                continue;
            }

            var capabilities = model.Field("capabilities");
            var allowed = capabilities.Field("reasoning").Field("allowed_options") as JsonArray;
            var efforts = capabilities is JsonObject ? ProviderRules.EffortLevels.Where(level => allowed?.Any(x => WireCommon.Str(x) == level) == true).ToList() : null;
            models.Add(new ModelInfo(key, efforts, Flag(capabilities.Field("vision"))));
        }

        return [.. models.Take(MaxFetched)];
    }

    /// <summary>The model names of an Ollama <c>GET /api/tags</c> body.</summary>
    public static IReadOnlyList<string> OllamaTags(JsonNode? body) =>
        [.. Items(body.Field("models")).Select(m => WireCommon.Str(m["name"])).OfType<string>().Take(MaxFetched)];

    /// <summary>
    /// What one Ollama model's <c>/api/show</c> body says, or null to drop a model that cannot complete text (an embedding model must never
    /// win "cheapest"). A null <paramref name="show"/> is a call that failed: the model is kept with nothing known.
    /// </summary>
    public static ModelInfo? OllamaModel(string name, JsonNode? show)
    {
        if (show.Field("capabilities") is not JsonArray capabilities)
        {
            return new ModelInfo(name);
        }

        bool Has(string what) => capabilities.Any(x => WireCommon.Str(x) == what);
        return Has("completion") ? new ModelInfo(name, Image: Has("vision")) : null;
    }

    private static List<ModelInfo> Ids(JsonNode? body) =>
        [.. Items(body.Field("data")).Select(m => WireCommon.Str(m["id"])).OfType<string>().Take(MaxFetched).Select(id => new ModelInfo(id))];

    // Gemini lists ids as `models/<id>`; nothing else is reported.
    private static List<ModelInfo> Gemini(JsonNode? body) =>
        [.. Ids(body).Select(m => m with { Id = m.Id.StartsWith("models/", StringComparison.Ordinal) ? m.Id["models/".Length..] : m.Id })];

    private static List<ModelInfo> LlamaCpp(JsonNode? body)
    {
        List<ModelInfo> models = [];
        foreach (var model in Items(body.Field("data")))
        {
            if (WireCommon.Str(model["id"]) is { } id)
            {
                var input = model.Field("architecture").Field("input_modalities");
                models.Add(new ModelInfo(id, null, Modality(input, "image"), Modality(input, "video")));
            }
        }

        return [.. models.Take(MaxFetched)];
    }

    private static List<ModelInfo> OpenRouter(JsonNode? body)
    {
        List<ModelInfo> models = [];
        foreach (var model in Items(body.Field("data")))
        {
            if (WireCommon.Str(model["id"]) is not { } id)
            {
                continue;
            }

            var input = model.Field("architecture").Field("input_modalities");
            string[]? efforts = null;
            if (model.Field("supported_parameters") is JsonArray parameters)
            {
                efforts = parameters.Any(x => WireCommon.Str(x) == "reasoning") ? ReasoningEfforts : [];
            }

            var pricing = model.Field("pricing");
            models.Add(new ModelInfo(id, efforts, Modality(input, "image"), Modality(input, "video"), PerMillion(pricing.Field("prompt")), PerMillion(pricing.Field("completion"))));
        }

        return [.. models.Take(MaxFetched)];
    }

    // USD per token (a string or a number) as USD per 1M tokens. A negative price (a dynamic router) is unknown.
    private static double? PerMillion(JsonNode? node)
    {
        double? price = null;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text) && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                price = parsed;
            }
            else if (value.TryGetValue<double>(out var number))
            {
                price = number;
            }
        }

        return price is { } p && double.IsFinite(p) && p >= 0 ? p * 1e6 : null;
    }

    // Whether the string array lists `what`; null when there is no array.
    private static bool? Modality(JsonNode? node, string what) => node is JsonArray array ? array.Any(x => WireCommon.Str(x) == what) : null;

    private static bool? Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    // The member `key` when the node is an object; null for anything else, where JsonNode's own indexer would throw.
    private static JsonNode? Field(this JsonNode? node, string key) => node is JsonObject obj ? obj[key] : null;

    // The object entries of a JSON array; anything else gives none.
    private static IEnumerable<JsonObject> Items(JsonNode? node) => node is JsonArray array ? array.OfType<JsonObject>() : [];
}
