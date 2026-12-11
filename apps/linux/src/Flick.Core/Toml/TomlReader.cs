using System.Collections;
using Tomlyn.Model;

namespace Flick.Toml;

/// <summary>
/// Typed, path-aware reads from one TOML table. A missing key gives the caller's fallback; a key of the wrong type throws
/// <see cref="InvalidDataException"/> naming the key's path and never its value. Mirrors what serde does for the Rust config: wrong type
/// is an error, missing is a default. An integer is accepted where a float is expected.
/// </summary>
internal readonly struct TomlReader
{
    private readonly TomlTable? table;

    /// <summary>Reads from <paramref name="table"/> (null reads as an empty table), reporting keys under <paramref name="path"/>.</summary>
    public TomlReader(TomlTable? table, string path)
    {
        this.table = table;
        Path = path;
    }

    /// <summary>The dotted path of this table, for messages.</summary>
    public string Path { get; }

    /// <summary>The table this reads, or a new empty one when the file had none: the base a model writes its values back into, so keys it does not know survive.</summary>
    public TomlTable Source => table ?? new TomlTable();

    /// <summary>True when <paramref name="key"/> is present.</summary>
    public bool Has(string key) => table is not null && table.ContainsKey(key);

    /// <summary>A string value, or <paramref name="fallback"/> when absent.</summary>
    public string String(string key, string fallback) => OptionalString(key) ?? fallback;

    /// <summary>A string value, or null when absent.</summary>
    public string? OptionalString(string key) => TryGet(key, out var value) ? value as string ?? throw Wrong(key, "a string") : null;

    /// <summary>A boolean value, or <paramref name="fallback"/> when absent.</summary>
    public bool Bool(string key, bool fallback) => TryGet(key, out var value) ? value is bool flag ? flag : throw Wrong(key, "true or false") : fallback;

    /// <summary>An unsigned 32-bit integer, or <paramref name="fallback"/> when absent. A negative or too large value is an error.</summary>
    public uint UInt32(string key, uint fallback) => RangeChecked(key, uint.MinValue, uint.MaxValue) is { } value ? (uint)value : fallback;

    /// <summary>An unsigned 16-bit integer, or <paramref name="fallback"/> when absent. A negative or too large value is an error.</summary>
    public ushort UInt16(string key, ushort fallback) => RangeChecked(key, ushort.MinValue, ushort.MaxValue) is { } value ? (ushort)value : fallback;

    /// <summary>A non-negative integer, or null when absent. A negative value is an error.</summary>
    public long? OptionalInt64(string key) => RangeChecked(key, 0, long.MaxValue);

    /// <summary>A float (an integer is widened), or <paramref name="fallback"/> when absent.</summary>
    public double Double(string key, double fallback)
    {
        if (!TryGet(key, out var value))
        {
            return fallback;
        }

        return value switch
        {
            double d => d,
            long l => l,
            _ => throw Wrong(key, "a number"),
        };
    }

    /// <summary>An array of strings, or null when absent.</summary>
    public List<string>? Strings(string key)
    {
        if (!TryGet(key, out var value))
        {
            return null;
        }

        var list = new List<string>();
        foreach (var item in Items(value, key))
        {
            list.Add(item as string ?? throw Wrong(key, "an array of strings"));
        }

        return list;
    }

    /// <summary>A sub-table reader; an absent key reads as an empty table.</summary>
    public TomlReader Sub(string key)
    {
        if (!TryGet(key, out var value))
        {
            return new TomlReader(null, Join(key));
        }

        return value is TomlTable sub ? new TomlReader(sub, Join(key)) : throw Wrong(key, "a table");
    }

    /// <summary>The tables of an array of tables (<c>[[key]]</c>); null when absent.</summary>
    public List<TomlReader>? Tables(string key)
    {
        if (!TryGet(key, out var value))
        {
            return null;
        }

        var list = new List<TomlReader>();
        var index = 0;
        foreach (var item in Items(value, key))
        {
            list.Add(item is TomlTable t ? new TomlReader(t, $"{Join(key)}[{index}]") : throw Wrong(key, "an array of tables"));
            index++;
        }

        return list;
    }

    /// <summary>
    /// Every key but <paramref name="named"/>, in file order: what a <c>#[serde(flatten)]</c> map collects. Serde requires each to be a
    /// table, which <see cref="Sub"/> checks.
    /// </summary>
    public List<string> KeysExcept(params string[] named) => table is null ? [] : [.. table.Keys.Where(k => !named.Contains(k))];

    /// <summary>Throws naming the key when <paramref name="key"/> is absent: a field serde requires.</summary>
    public void Require(string key)
    {
        if (!Has(key))
        {
            throw new InvalidDataException($"`{Join(key)}` is missing");
        }
    }

    private IEnumerable<object?> Items(object? value, string key)
    {
        if (value is TomlTable or string || value is not IEnumerable items)
        {
            throw Wrong(key, "an array");
        }

        return items.Cast<object?>();
    }

    private string Join(string key) => Path.Length == 0 ? key : $"{Path}.{key}";

    private InvalidDataException Wrong(string key, string wanted) => new($"`{Join(key)}` must be {wanted}");

    private bool TryGet(string key, out object? value)
    {
        value = null;
        return table is not null && table.TryGetValue(key, out value);
    }

    private long? RangeChecked(string key, long min, long max)
    {
        if (!TryGet(key, out var value))
        {
            return null;
        }

        return value is long l && l >= min && l <= max ? l : throw Wrong(key, $"an integer from {min} to {max}");
    }
}
