using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// The cached models of every provider (<c>ModelIndex</c> in <c>models.rs</c>), immutable: a change makes a new index, so a reader never
/// sees half of one. The file is <c>{"version":1,"providers":{id:[record]},"fetched":{id:RFC 3339}}</c>; garbage or another version
/// reads as an empty index, never an error.
/// </summary>
internal sealed class ModelIndex
{
    /// <summary>The index file's schema version.</summary>
    public const int Version = 1;

    private ModelIndex(IReadOnlyDictionary<string, IReadOnlyList<ModelRecord>> providers, IReadOnlyDictionary<string, string> fetched)
    {
        Providers = providers;
        Fetched = fetched;
    }

    /// <summary>The index with no provider.</summary>
    public static ModelIndex Empty { get; } = new(new Dictionary<string, IReadOnlyList<ModelRecord>>(), new Dictionary<string, string>());

    /// <summary>The records of each provider, by provider id.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ModelRecord>> Providers { get; }

    /// <summary>When each provider's list was fetched (RFC 3339 text), by provider id.</summary>
    public IReadOnlyDictionary<string, string> Fetched { get; }

    /// <summary>The index in <paramref name="text"/>; garbage, a wrong version or a field of the wrong type gives <see cref="Empty"/>.</summary>
    public static ModelIndex FromJson(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root || root["version"]?.GetValue<int>() != Version)
            {
                return Empty;
            }

            var providers = new Dictionary<string, IReadOnlyList<ModelRecord>>(StringComparer.Ordinal);
            if (root["providers"] is { } listed)
            {
                foreach (var (id, records) in listed.AsObject())
                {
                    providers[id] = [.. (records?.AsArray() ?? throw new JsonException("providers")).Select(Read)];
                }
            }

            var fetched = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root["fetched"] is { } stamps)
            {
                foreach (var (id, when) in stamps.AsObject())
                {
                    fetched[id] = when?.GetValue<string>() ?? throw new JsonException("fetched");
                }
            }

            return new ModelIndex(providers, fetched);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return Empty;
        }
    }

    /// <summary>The index as file text.</summary>
    public string ToJson()
    {
        var providers = new JsonObject();
        foreach (var (id, records) in Providers.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var array = new JsonArray();
            foreach (var record in records)
            {
                array.Add(Write(record));
            }

            providers[id] = array;
        }

        var fetched = new JsonObject();
        foreach (var (id, when) in Fetched.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            fetched[id] = when;
        }

        return new JsonObject { ["version"] = Version, ["providers"] = providers, ["fetched"] = fetched }.ToJsonString();
    }

    /// <summary>The capabilities of <paramref name="model"/> under <paramref name="provider"/>; null when it is not indexed.</summary>
    public ModelCaps? Get(string provider, string model) =>
        Providers.TryGetValue(provider, out var records) ? records.FirstOrDefault(r => r.Id == model)?.Caps : null;

    /// <summary>This index with one provider's records replaced and its fetch time stamped.</summary>
    public ModelIndex With(string provider, IReadOnlyList<ModelRecord> records, string fetched)
    {
        var providers = new Dictionary<string, IReadOnlyList<ModelRecord>>(Providers, StringComparer.Ordinal) { [provider] = records };
        var stamps = new Dictionary<string, string>(Fetched, StringComparer.Ordinal) { [provider] = fetched };
        return new ModelIndex(providers, stamps);
    }

    /// <summary>This index without <paramref name="provider"/>.</summary>
    public ModelIndex Without(string provider)
    {
        var providers = new Dictionary<string, IReadOnlyList<ModelRecord>>(Providers, StringComparer.Ordinal);
        var stamps = new Dictionary<string, string>(Fetched, StringComparer.Ordinal);
        providers.Remove(provider);
        stamps.Remove(provider);
        return new ModelIndex(providers, stamps);
    }

    private static ModelRecord Read(JsonNode? node)
    {
        var record = node?.AsObject() ?? throw new JsonException("record");
        var efforts = record["efforts"]?.AsArray().Select(e => e?.GetValue<string>() ?? throw new JsonException("effort")).ToList() ?? [];
        var caps = new ModelCaps(
            efforts,
            record["image"]?.GetValue<bool>() ?? false,
            record["video"]?.GetValue<bool>() ?? false,
            record["price_in"]?.GetValue<double>(),
            record["price_out"]?.GetValue<double>());
        return new ModelRecord(record["id"]?.GetValue<string>() ?? string.Empty, caps);
    }

    private static JsonObject Write(ModelRecord record)
    {
        var efforts = new JsonArray();
        foreach (var effort in record.Caps.Efforts)
        {
            efforts.Add(effort);
        }

        return new JsonObject
        {
            ["id"] = record.Id,
            ["efforts"] = efforts,
            ["image"] = record.Caps.Image,
            ["video"] = record.Caps.Video,
            ["price_in"] = record.Caps.PriceIn,
            ["price_out"] = record.Caps.PriceOut,
        };
    }
}
