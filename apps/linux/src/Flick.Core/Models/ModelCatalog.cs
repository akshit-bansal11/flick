using System.Reflection;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// The built-in model facts for what a provider's list does not report (<c>crates/providers/src/catalog.rs</c> and <c>catalog.json</c>,
/// which the build embeds from the Rust crate's own file so the two cannot drift). Merge order per field: the API, the catalog entry, the
/// default (no effort, text only, price unknown). Pinned by <c>vectors/catalog.txt</c>.
/// </summary>
internal static class ModelCatalog
{
    private const string Resource = "catalog/catalog.json";

    private static readonly Lazy<List<Entry>> Entries = new(Load);

    /// <summary>How many entries the catalog holds.</summary>
    public static int Count => Entries.Value.Count;

    /// <summary>The pattern of the entry that matches <paramref name="id"/>, or null: a vendor prefix and a suffix after <c>:</c> are dropped, the longest pattern wins.</summary>
    public static string? Pattern(string id) => Find(id)?.Match;

    /// <summary>
    /// The capabilities of one model: the API's fields where it gave them, else the catalog's, else the default. <paramref name="local"/>
    /// fills a price of 0 on a side that neither the API nor the catalog prices.
    /// </summary>
    public static ModelCaps Merge(ModelInfo api, bool local)
    {
        var entry = Find(api.Id);
        double? Price(double? fromApi, double? fromCatalog) => fromApi ?? fromCatalog ?? (local ? 0.0 : (double?)null);
        return new ModelCaps(
            api.Efforts ?? entry?.Efforts ?? [],
            api.Image ?? entry?.Image ?? false,
            api.Video ?? entry?.Video ?? false,
            Price(api.PriceIn, entry?.PriceIn),
            Price(api.PriceOut, entry?.PriceOut));
    }

    private static Entry? Find(string id)
    {
        var tail = id[(id.LastIndexOf('/') + 1)..];
        var colon = tail.IndexOf(':', StringComparison.Ordinal);
        var name = (colon < 0 ? tail : tail[..colon]).ToLowerInvariant();
        Entry? best = null;
        foreach (var entry in Entries.Value.Where(e => e.Matches(name)))
        {
            if (best is null || entry.Match.Length >= best.Match.Length)
            {
                best = entry;
            }
        }

        return best;
    }

    private static List<Entry> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource);
        if (stream is null || JsonNode.Parse(stream) is not JsonArray array)
        {
            return [];
        }

        return [.. array.Select(node => node as JsonObject).OfType<JsonObject>().Select(Read)];
    }

    private static Entry Read(JsonObject node) => new(
        node["match"]?.GetValue<string>() ?? string.Empty,
        node["kind"]?.GetValue<string>() == "prefix",
        node["efforts"]?.AsArray().Select(e => e?.GetValue<string>() ?? string.Empty).ToList(),
        node["image"]?.GetValue<bool>(),
        node["video"]?.GetValue<bool>(),
        node["price_in"]?.GetValue<double>(),
        node["price_out"]?.GetValue<double>());

    private sealed record Entry(string Match, bool Prefix, IReadOnlyList<string>? Efforts, bool? Image, bool? Video, double? PriceIn, double? PriceOut)
    {
        // A prefix entry matches the id itself or the id plus a dated snapshot ("-" then a digit); a contains entry matches anywhere.
        public bool Matches(string name)
        {
            if (!Prefix)
            {
                return name.Contains(Match, StringComparison.Ordinal);
            }

            if (!name.StartsWith(Match, StringComparison.Ordinal))
            {
                return false;
            }

            var rest = name.Length - Match.Length;
            return rest == 0 || (rest > 1 && name[Match.Length] == '-' && char.IsAsciiDigit(name[Match.Length + 1]));
        }
    }
}
