using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Flick;

/// <summary>
/// JSON re-indenting as <c>serde_json::to_string_pretty</c> does it: strict RFC 8259 input, object keys sorted (serde's
/// <c>BTreeMap</c>; the last of duplicate keys wins), two-space indent, <c>"key": value</c>.
/// </summary>
internal static class DevJson
{
    // serde_json's recursion limit.
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 128 };

    /// <summary>The pretty text of <paramref name="text"/>; a <see cref="DevException"/> with the parser's message when it is not valid JSON.</summary>
    public static string Format(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, Options);
            var builder = new StringBuilder();
            Write(document.RootElement, 0, builder);
            return builder.ToString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new DevException(e.Message);
        }
    }

    private static void Write(JsonElement value, int indent, StringBuilder builder)
    {
        var inner = new string(' ', 2 * (indent + 1));
        var outer = new string(' ', 2 * indent);
        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                if (value.GetArrayLength() == 0)
                {
                    builder.Append("[]");
                    return;
                }

                builder.Append("[\n");
                var first = true;
                foreach (var item in value.EnumerateArray())
                {
                    builder.Append(first ? string.Empty : ",\n").Append(inner);
                    Write(item, indent + 1, builder);
                    first = false;
                }

                builder.Append('\n').Append(outer).Append(']');
                break;
            case JsonValueKind.Object:
                // ponytail: UTF-16 ordinal order; serde sorts UTF-8 bytes, which differs only for keys mixing U+E000-U+FFFF with astral characters.
                var fields = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    fields[property.Name] = property.Value;
                }

                if (fields.Count == 0)
                {
                    builder.Append("{}");
                    return;
                }

                builder.Append("{\n");
                var head = true;
                foreach (var (key, field) in fields)
                {
                    builder.Append(head ? string.Empty : ",\n").Append(inner);
                    Quote(key, builder);
                    builder.Append(": ");
                    Write(field, indent + 1, builder);
                    head = false;
                }

                builder.Append('\n').Append(outer).Append('}');
                break;
            case JsonValueKind.String:
                Quote(value.GetString() ?? string.Empty, builder);
                break;
            case JsonValueKind.Number:
                builder.Append(Number(value.GetRawText()));
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            default:
                builder.Append("null");
                break;
        }
    }

    /// <summary>A number token in serde's output form: integers as typed (when they fit 64 bits), others as a double.</summary>
    private static string Number(string token)
    {
        var integer = !token.Contains('.', StringComparison.Ordinal) && !token.Contains('e', StringComparison.OrdinalIgnoreCase);
        if (integer && long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var signed))
        {
            return signed.ToString(CultureInfo.InvariantCulture);
        }

        if (integer && ulong.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var unsigned))
        {
            return unsigned.ToString(CultureInfo.InvariantCulture);
        }

        var number = double.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(number))
        {
            throw new DevException("number out of range");
        }

        // Shortest round-trip digits as ryu prints them: lowercase e without '+' or leading exponent zeros, ".0" on whole numbers.
        // ponytail: .NET switches to exponent form from 1e15, ryu from 1e16; numbers in that band print differently.
        var text = number.ToString("R", CultureInfo.InvariantCulture)
            .Replace("E+", "e", StringComparison.Ordinal)
            .Replace("E-0", "e-", StringComparison.Ordinal)
            .Replace("E-", "e-", StringComparison.Ordinal);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('e', StringComparison.Ordinal) ? text : text + ".0";
    }

    private static void Quote(string text, StringBuilder builder)
    {
        builder.Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case < ' ':
                    builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        builder.Append('"');
    }
}
