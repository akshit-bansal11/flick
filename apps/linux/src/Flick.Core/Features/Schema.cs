using System.Collections;
using System.Globalization;
using System.Text.Json.Nodes;
using Tomlyn.Model;

namespace Flick;

/// <summary>A column of a keyed list.</summary>
internal sealed record Column(string Key, string Label);

/// <summary>The control type of a field.</summary>
internal abstract record FieldKind
{
    /// <summary>Toggle.</summary>
    public sealed record Bool : FieldKind;

    /// <summary>Number with bounds.</summary>
    public sealed record Number(double Min, double Max, double Step) : FieldKind;

    /// <summary>Free text.</summary>
    public sealed record Text(string Placeholder) : FieldKind;

    /// <summary>Multi-line text, such as a prompt; at most <see cref="MaxLength"/> characters.</summary>
    public sealed record LongText(string Placeholder) : FieldKind
    {
        /// <summary>The longest value, in characters (<c>MAX_LONG_TEXT</c> of schema.rs).</summary>
        public const int MaxLength = 4000;
    }

    /// <summary>One of a fixed set of strings.</summary>
    public sealed record Select(IReadOnlyList<string> Options) : FieldKind;

    /// <summary>List of strings.</summary>
    public sealed record StringList : FieldKind;

    /// <summary>List of rows with string columns (for example web shortcuts).</summary>
    public sealed record KeyedList(IReadOnlyList<Column> Columns) : FieldKind;

    /// <summary>Folder or file path.</summary>
    public sealed record Path : FieldKind;

    /// <summary>A secret entered through the Add-key flow; never stored in config.</summary>
    public sealed record Secret(string NameTemplate) : FieldKind;
}

/// <summary>One option of a feature.</summary>
/// <param name="Key">Key inside <c>[features.id]</c>.</param>
/// <param name="Label">Label shown in the UI.</param>
/// <param name="Kind">Control type.</param>
internal sealed record Field(string Key, string Label, FieldKind Kind)
{
    /// <summary>Help text under the label.</summary>
    public string Help { get; init; } = string.Empty;

    /// <summary>Default value.</summary>
    public JsonNode? Default { get; init; }

    /// <summary>True when changing it needs a stop then start.</summary>
    public bool Restart { get; init; }
}

/// <summary>All options of one feature, in display order.</summary>
internal sealed record SettingsSchema(IReadOnlyList<Field> Fields)
{
    /// <summary>A schema with no options.</summary>
    public static SettingsSchema Empty { get; } = new([]);
}

/// <summary>Checks <c>[features.id]</c> tables against a schema, as <c>crates/features/src/schema.rs</c> does.</summary>
internal static class SchemaCheck
{
    /// <summary>Checks every key of <paramref name="table"/> that the schema knows; unknown keys (such as <c>enabled</c>) pass.</summary>
    public static void Validate(SettingsSchema schema, TomlTable table)
    {
        foreach (var field in schema.Fields)
        {
            if (table.TryGetValue(field.Key, out var value) && value is not null)
            {
                Check(field, value);
            }
        }
    }

    private static FeatureException Bad(string key, string why) => FeatureException.Options($"{key}: {why}");

    private static bool IsList(object value) => value is IEnumerable and not string and not TomlTable;

    private static void Check(Field field, object value)
    {
        var key = field.Key;
        switch (field.Kind)
        {
            case FieldKind.Bool when value is not bool:
                throw Bad(key, "expected true or false");
            case FieldKind.Number(var min, var max, _):
                var number = value switch
                {
                    long whole => whole,
                    double real => real,
                    _ => throw Bad(key, "expected a number"),
                };
                if (number < min || number > max)
                {
                    throw Bad(key, $"must be between {Format(min)} and {Format(max)}");
                }

                break;
            case FieldKind.Text or FieldKind.Path or FieldKind.LongText when value is not string:
                throw Bad(key, "expected text");
            case FieldKind.LongText when ((string)value).EnumerateRunes().Count() > FieldKind.LongText.MaxLength:
                throw Bad(key, $"at most {FieldKind.LongText.MaxLength} characters");
            case FieldKind.Select(var options) when value is not string text || !options.Contains(text):
                throw Bad(key, "not one of the allowed values");
            case FieldKind.StringList when !IsList(value) || ((IEnumerable)value).Cast<object?>().Any(item => item is not string):
                throw Bad(key, "expected a list of text");
            case FieldKind.KeyedList(var columns):
                if (!IsList(value))
                {
                    throw Bad(key, "expected a list of rows");
                }

                foreach (var row in (IEnumerable)value)
                {
                    if (row is not TomlTable table)
                    {
                        throw Bad(key, "each row must be a table");
                    }

                    if (columns.Any(column => table.TryGetValue(column.Key, out var cell) && cell is not string))
                    {
                        throw Bad(key, "row values must be text");
                    }
                }

                break;
            case FieldKind.Secret:
                throw Bad(key, "secrets are never stored in config");
            default:
                break;
        }
    }

    private static string Format(double number) =>
        number == Math.Floor(number) ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture);
}
