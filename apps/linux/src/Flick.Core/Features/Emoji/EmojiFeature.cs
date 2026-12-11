using System.Reflection;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>
/// Emoji and symbols after <c>:</c>, as <c>crates/features/src/emoji/mod.rs</c>. Enter pastes the glyph into the window behind the bar;
/// Ctrl+Shift+C copies it. The vendored data (<c>crates/features/data</c>, embedded as is) is parsed in <c>Start</c> and dropped in
/// <c>Stop</c>. Row ids are the code points (<c>emoji:1F600</c>), never user text; recently used glyphs live in memory only.
/// </summary>
internal sealed class EmojiFeature : IFeature
{
    private const int Limit = 16;
    private const int Recents = 8;

    private readonly Lock gate = new();
    private readonly Func<string[]> sources;
    private readonly List<string> recents = [];
    private EmojiIndex? index;

    /// <summary>A feature reading the embedded data, or <paramref name="data"/> (TSV texts) in tests.</summary>
    public EmojiFeature(Func<string[]>? data = null) => sources = data ?? ReadData;

    /// <summary>The embedded data files: <c>crates/features/data</c> linked into the assembly, so they are the Windows files byte for byte.</summary>
    public static IReadOnlyList<string> DataFiles { get; } = ["data/emoji.tsv", "data/symbols.tsv"];

    /// <inheritdoc />
    public string Id => "emoji";

    /// <inheritdoc />
    public string Title => "Emoji and symbols";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "After `:`: find emojis and symbols by name, paste them, or look up Alt codes.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Emoji];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <summary>The index while running, for tests; null when stopped.</summary>
    internal EmojiIndex? Index => Volatile.Read(ref index);

    /// <summary>The bytes of an embedded data file.</summary>
    public static byte[] DataBytes(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw FeatureException.Other($"missing embedded data file {name}");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>The Alt code typed as <c>alt 169</c>, <c>alt+0169</c> or a bare four-digit <c>0169</c>; null for anything else.</summary>
    public static string? AltQuery(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        string digits;
        if (t.StartsWith("alt", StringComparison.Ordinal))
        {
            digits = t[3..].TrimStart(' ', '+');
        }
        else if (t.Length == 4 && t[0] == '0')
        {
            digits = t;
        }
        else
        {
            return null;
        }

        return digits.Length > 0 && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var loaded = EmojiIndex.Parse(sources());
        Volatile.Write(ref index, loaded);
    }

    /// <inheritdoc />
    public void Stop()
    {
        Volatile.Write(ref index, null);
        lock (gate)
        {
            recents.Clear();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (Volatile.Read(ref index) is not { } idx)
        {
            return [];
        }

        if (input.Text.Trim().Length == 0)
        {
            List<EmojiRow> rows;
            lock (gate)
            {
                rows = [.. recents.Select(idx.ByHex).OfType<EmojiRow>()];
            }

            foreach (var row in idx.Smileys(Limit))
            {
                if (rows.Count >= Limit)
                {
                    break;
                }

                if (!rows.Exists(seen => seen.Hex == row.Hex))
                {
                    rows.Add(row);
                }
            }

            return Ranked(idx, rows);
        }

        return Ranked(idx, AltQuery(input.Text) is { } code ? idx.ByAlt(code) : idx.Search(input.Text, Limit));
    }

    /// <inheritdoc />
    public void OnChosen(Input input, Item item)
    {
        if (!item.Id.StartsWith("emoji:", StringComparison.Ordinal))
        {
            return;
        }

        var hex = item.Id["emoji:".Length..];
        lock (gate)
        {
            recents.Remove(hex);
            recents.Insert(0, hex);
            if (recents.Count > Recents)
            {
                recents.RemoveRange(Recents, recents.Count - Recents);
            }
        }
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (action.Kind == ActionKind.CopyResult)
        {
            return Task.FromResult<Outcome>(new Outcome.Copied());
        }

        if (action.Kind != ActionKind.Primary)
        {
            throw FeatureException.Other("unsupported action");
        }

        return item.Payload?["value"] is JsonValue value && value.TryGetValue<string>(out var glyph)
            ? Task.FromResult<Outcome>(new Outcome.Paste(glyph, 0))
            : throw FeatureException.Other("no glyph");
    }

    private static string[] ReadData() => [.. DataFiles.Select(name => System.Text.Encoding.UTF8.GetString(DataBytes(name)))];

    private static Item[] Ranked(EmojiIndex idx, List<EmojiRow> rows)
    {
        var items = new Item[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var group = idx.GroupLabel(row);
            items[i] = new Item("emoji:" + row.Hex, ItemKind.Symbol, row.Glyph + " " + row.Name, "emoji")
            {
                Subtitle = row.Alt.Length == 0 ? group : group + ", " + row.Alt,
                Score = 1000 - i,
                Actions = [ActionKind.Primary, ActionKind.CopyResult],
                Payload = new JsonObject { ["value"] = row.Glyph },
            };
        }

        return items;
    }
}
