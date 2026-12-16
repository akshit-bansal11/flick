using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// The options form of one feature, built from its <see cref="SettingsSchema"/> as <c>SchemaForm.tsx</c> builds it: a draft of every
/// field's value (the stored option, else the field's default), edited per field kind, checked, then saved whole through
/// <see cref="FeatureRegistry.SetOptions"/>. Secret fields show a note and never take part in the draft.
/// </summary>
internal sealed class SchemaForm
{
    /// <summary>Shown under a field whose change restarts the feature.</summary>
    public const string RestartNote = "Applies after restart of this feature.";

    /// <summary>Shown in place of a secret field's control.</summary>
    public const string SecretNote = "Set in Providers; never stored in config.";

    private readonly TomlTable draft = new();

    /// <summary>A form over <paramref name="schema"/>, starting from the stored <paramref name="options"/>.</summary>
    public SchemaForm(SettingsSchema schema, TomlTable options)
    {
        Fields = schema.Fields;
        foreach (var field in Fields.Where(field => field.Kind is not FieldKind.Secret))
        {
            var value = options.TryGetValue(field.Key, out var stored) && stored is not null ? stored : FromJson(field.Default, field.Kind);
            if (value is not null)
            {
                draft[field.Key] = value;
            }
        }
    }

    /// <summary>The fields, in display order.</summary>
    public IReadOnlyList<Field> Fields { get; }

    /// <summary>The options to save.</summary>
    public TomlTable Draft => draft;

    /// <summary>The switch value of a bool field.</summary>
    public bool Bool(string key) => draft.TryGetValue(key, out var value) && value is true;

    /// <summary>The text of a text, path or select field, or a number field's text.</summary>
    public string Text(string key) => Value(key) switch
    {
        string text => text,
        long whole => whole.ToString(CultureInfo.InvariantCulture),
        double real => real.ToString(CultureInfo.InvariantCulture),
        _ => string.Empty,
    };

    /// <summary>The items of a string list field.</summary>
    public IReadOnlyList<string> List(string key) => [.. Items(key).OfType<string>()];

    /// <summary>The rows of a keyed list field; a missing cell reads as empty.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Rows(string key) => RowList(key);

    /// <summary>Sets a bool field.</summary>
    public void SetBool(string key, bool on) => draft[key] = on;

    /// <summary>Sets a text, path or select field.</summary>
    public void SetText(string key, string text) => draft[key] = text;

    /// <summary>Sets a number field from what was typed. Text that is not a number is kept as it is, and <see cref="Validate"/> reports it.</summary>
    public void SetNumber(string key, string text)
    {
        var trimmed = text.Trim();
        if (Kind(key) is FieldKind.Number number && double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
        {
            draft[key] = Number(value, number);
        }
        else
        {
            draft[key] = trimmed;
        }
    }

    /// <summary>Adds <paramref name="text"/> (trimmed) to a string list. False when it is empty or already listed.</summary>
    public bool AddItem(string key, string text)
    {
        var item = text.Trim();
        var items = List(key);
        if (item.Length == 0 || items.Contains(item))
        {
            return false;
        }

        draft[key] = TomlWrite.Strings([.. items, item]);
        return true;
    }

    /// <summary>Removes the item at <paramref name="index"/> from a string list.</summary>
    public void RemoveItem(string key, int index)
    {
        List<string> items = [.. List(key)];
        if (index >= 0 && index < items.Count)
        {
            items.RemoveAt(index);
            draft[key] = TomlWrite.Strings(items);
        }
    }

    /// <summary>Appends a row of empty cells to a keyed list.</summary>
    public void AddRow(string key)
    {
        if (Kind(key) is FieldKind.KeyedList list)
        {
            var rows = RowList(key);
            rows.Add(list.Columns.ToDictionary(column => column.Key, _ => string.Empty, StringComparer.Ordinal));
            SetRows(key, rows);
        }
    }

    /// <summary>Sets one cell of a keyed list.</summary>
    public void EditRow(string key, int index, string column, string value)
    {
        var rows = RowList(key);
        if (index >= 0 && index < rows.Count)
        {
            rows[index][column] = value;
            SetRows(key, rows);
        }
    }

    /// <summary>Moves a keyed list row from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public void MoveRow(string key, int from, int to)
    {
        var rows = RowList(key);
        if (from >= 0 && from < rows.Count && to >= 0 && to < rows.Count)
        {
            var row = rows[from];
            rows.RemoveAt(from);
            rows.Insert(to, row);
            SetRows(key, rows);
        }
    }

    /// <summary>Removes a keyed list row.</summary>
    public void RemoveRow(string key, int index)
    {
        var rows = RowList(key);
        if (index >= 0 && index < rows.Count)
        {
            rows.RemoveAt(index);
            SetRows(key, rows);
        }
    }

    /// <summary>
    /// The first problem with the draft, worded as Windows words it; null when it can be saved. Only numbers and long text are checked here;
    /// <see cref="FeatureRegistry.SetOptions"/> runs the full schema check.
    /// </summary>
    public string? Validate()
    {
        foreach (var field in Fields)
        {
            if (field.Kind is FieldKind.LongText && Text(field.Key).EnumerateRunes().Count() > FieldKind.LongText.MaxLength)
            {
                return $"{field.Label}: at most {FieldKind.LongText.MaxLength} characters";
            }

            if (field.Kind is not FieldKind.Number(var min, var max, _))
            {
                continue;
            }

            double? value = Value(field.Key) switch
            {
                long whole => whole,
                double real => real,
                _ => null,
            };
            if (value is not { } number)
            {
                return $"{field.Label}: enter a number";
            }

            if (number < min || number > max)
            {
                return $"{field.Label}: must be between {Plain(min)} and {Plain(max)}";
            }
        }

        return null;
    }

    private static string Plain(double number) =>
        number == Math.Floor(number) ? ((long)number).ToString(CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture);

    // A whole number stays an integer when the field steps by whole numbers, as the Rust side reads it.
    private static object Number(double value, FieldKind.Number kind)
    {
        // Boxed through object locals: CA1859 looks through the conversions and reads long and double as double.
        object boxed = value;
        if (kind.Step == Math.Floor(kind.Step) && value == Math.Floor(value) && Math.Abs(value) < 1e15)
        {
            boxed = (long)value;
        }

        return boxed;
    }

    // A schema default as a TOML value; null for no default.
    private static object? FromJson(JsonNode? node, FieldKind kind)
    {
        switch (node)
        {
            case JsonArray array when kind is FieldKind.KeyedList:
                var rows = new TomlTableArray();
                foreach (var row in array.OfType<JsonObject>())
                {
                    var table = new TomlTable();
                    foreach (var (column, cell) in row)
                    {
                        table[column] = cell is JsonValue text && text.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : string.Empty;
                    }

                    rows.Add(table);
                }

                return rows;
            case JsonArray array:
                return TomlWrite.Strings(array.OfType<JsonValue>().Where(item => item.GetValueKind() == JsonValueKind.String).Select(item => item.GetValue<string>()));
            case JsonValue value:
                return value.GetValueKind() switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => value.GetValue<string>(),
                    JsonValueKind.Number => kind is FieldKind.Number number
                        ? Number(double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture), number)
                        : double.Parse(value.ToJsonString(), CultureInfo.InvariantCulture),
                    _ => null,
                };
            default:
                return null;
        }
    }

    private FieldKind? Kind(string key) => Fields.FirstOrDefault(field => field.Key == key)?.Kind;

    private object? Value(string key) => draft.TryGetValue(key, out var value) ? value : null;

    private IEnumerable<object?> Items(string key) =>
        Value(key) is IEnumerable items and not string and not TomlTable ? items.Cast<object?>() : [];

    private List<Dictionary<string, string>> RowList(string key) =>
        [.. Items(key).OfType<TomlTable>().Select(table => table.ToDictionary(pair => pair.Key, pair => pair.Value as string ?? string.Empty, StringComparer.Ordinal))];

    private void SetRows(string key, List<Dictionary<string, string>> rows)
    {
        var array = new TomlTableArray();
        foreach (var row in rows)
        {
            var table = new TomlTable();
            foreach (var (column, value) in row)
            {
                table[column] = value;
            }

            array.Add(table);
        }

        draft[key] = array;
    }
}
