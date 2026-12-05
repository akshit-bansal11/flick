using System.Collections;
using System.Globalization;
using Tomlyn.Model;

namespace Flick.Toml;

/// <summary>
/// The flat listing of a TOML document, one <c>a.b.c = v</c> line per value, which the shared vectors (<c>vectors/config.txt</c>) pin
/// for every file in <c>vectors/config/</c>. Strings are double-quoted with <c>\</c> and <c>"</c> escaped, integers and floats are
/// plain (invariant culture), booleans are <c>true</c> and <c>false</c>, arrays are <c>[v, v]</c>, and the tables of an array of
/// tables get an index: <c>a.b[0].c</c>.
/// </summary>
internal static class TomlFlat
{
    /// <summary>The lines of <paramref name="table"/>, in document order.</summary>
    public static List<string> List(TomlTable table)
    {
        var lines = new List<string>();
        Walk(table, string.Empty, lines);
        return lines;
    }

    /// <summary>One value as text.</summary>
    public static string Render(object? value) => value switch
    {
        null => string.Empty,
        string s => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
        bool b => b ? "true" : "false",
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        IEnumerable items and not TomlTable => "[" + string.Join(", ", items.Cast<object?>().Select(Render)) + "]",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static void Walk(TomlTable table, string prefix, List<string> lines)
    {
        foreach (var (key, value) in table)
        {
            var path = prefix.Length == 0 ? key : prefix + "." + key;
            switch (value)
            {
                case TomlTable sub:
                    Walk(sub, path, lines);
                    break;
                case IEnumerable items when value is not string && Tables(items) is { } tables:
                    for (var i = 0; i < tables.Count; i++)
                    {
                        Walk(tables[i], $"{path}[{i}]", lines);
                    }

                    break;
                default:
                    lines.Add($"{path} = {Render(value)}");
                    break;
            }
        }
    }

    /// <summary>The items as tables when every one is a table (and there is at least one), else null.</summary>
    private static List<TomlTable>? Tables(IEnumerable items)
    {
        var tables = new List<TomlTable>();
        foreach (var item in items)
        {
            if (item is not TomlTable t)
            {
                return null;
            }

            tables.Add(t);
        }

        return tables.Count == 0 ? null : tables;
    }
}
