using System.Text;

namespace Flick;

/// <summary>An application read from a <c>.desktop</c> file.</summary>
/// <param name="Id">The desktop file id: the file name, with <c>-</c> for each folder level below <c>applications</c>.</param>
/// <param name="Name">The name, in the user's language when the file has one.</param>
/// <param name="Exec">The <c>Exec</c> value, string escapes undone, quoting and field codes not yet processed.</param>
/// <param name="FilePath">Where the file was read.</param>
internal sealed record DesktopApp(string Id, string Name, string Exec, string FilePath)
{
    /// <summary>The <c>GenericName</c>, shown under the name; empty when absent.</summary>
    public string GenericName { get; init; } = string.Empty;

    /// <summary>The <c>Icon</c> value: an absolute path or a theme icon name.</summary>
    public string? Icon { get; init; }

    /// <summary>The <c>Path</c> value: the working directory.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>The <c>TryExec</c> value: the program that must exist for the entry to count.</summary>
    public string? TryExec { get; init; }

    /// <summary>True when the program wants a terminal window.</summary>
    public bool Terminal { get; init; }
}

/// <summary>Reading <c>.desktop</c> files, as the Desktop Entry Specification lays them out.</summary>
internal static class DesktopEntry
{
    private static readonly char[] ListSeparator = [';'];

    /// <summary>
    /// The locale names to try for localized keys, best first, for a value like <c>de_AT.UTF-8@euro</c>:
    /// <c>de_AT@euro</c>, <c>de_AT</c>, <c>de@euro</c>, <c>de</c>. Empty for <c>C</c>, <c>POSIX</c> and an empty value.
    /// </summary>
    public static IReadOnlyList<string> Locales(string? lang)
    {
        var text = lang ?? string.Empty;
        var at = text.IndexOf('@', StringComparison.Ordinal);
        var modifier = at < 0 ? string.Empty : text[(at + 1)..];
        var rest = at < 0 ? text : text[..at];
        var dot = rest.IndexOf('.', StringComparison.Ordinal);
        rest = dot < 0 ? rest : rest[..dot];
        if (rest.Length == 0 || rest is "C" or "POSIX")
        {
            return [];
        }

        var underscore = rest.IndexOf('_', StringComparison.Ordinal);
        var language = underscore < 0 ? rest : rest[..underscore];
        List<string> found = [];
        if (underscore >= 0 && modifier.Length > 0)
        {
            found.Add($"{rest}@{modifier}");
        }

        if (underscore >= 0)
        {
            found.Add(rest);
        }

        if (modifier.Length > 0)
        {
            found.Add($"{language}@{modifier}");
        }

        found.Add(language);
        return found;
    }

    /// <summary>
    /// The application in <paramref name="lines"/>, or null when it is not one to list: not <c>Type=Application</c>, <c>Hidden</c>,
    /// <c>NoDisplay</c>, nameless, without <c>Exec</c>, or hidden for this desktop by <c>OnlyShowIn</c> or <c>NotShowIn</c>.
    /// </summary>
    /// <param name="lines">The file's lines.</param>
    /// <param name="id">The desktop file id.</param>
    /// <param name="filePath">Where the file is.</param>
    /// <param name="locales">From <see cref="Locales"/>.</param>
    /// <param name="desktops">The names in <c>$XDG_CURRENT_DESKTOP</c>.</param>
    public static DesktopApp? Parse(IEnumerable<string> lines, string id, string filePath, IReadOnlyList<string> locales, IReadOnlyList<string> desktops)
    {
        Dictionary<string, string> keys = new(StringComparer.Ordinal);
        foreach (var (key, value) in MainGroup(lines))
        {
            keys.TryAdd(key, value);
        }

        if (Get(keys, "Type") != "Application" || Get(keys, "Hidden") == "true" || Get(keys, "NoDisplay") == "true")
        {
            return null;
        }

        var only = Items(Get(keys, "OnlyShowIn"));
        var not = Items(Get(keys, "NotShowIn"));
        if ((only.Count > 0 && !only.Intersect(desktops, StringComparer.Ordinal).Any()) || not.Intersect(desktops, StringComparer.Ordinal).Any())
        {
            return null;
        }

        var name = Localized(keys, "Name", locales);
        var exec = Get(keys, "Exec");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(exec))
        {
            return null;
        }

        return new DesktopApp(id, name, exec, filePath)
        {
            GenericName = Localized(keys, "GenericName", locales) ?? string.Empty,
            Icon = Get(keys, "Icon") is { Length: > 0 } icon ? icon : null,
            WorkingDirectory = Get(keys, "Path") is { Length: > 0 } dir ? dir : null,
            TryExec = Get(keys, "TryExec") is { Length: > 0 } tryExec ? tryExec : null,
            Terminal = Get(keys, "Terminal") == "true",
        };
    }

    /// <summary>
    /// The <c>key=value</c> pairs of the <c>[Desktop Entry]</c> group, in file order. Comments, blank lines and lines without a key are
    /// skipped, and reading stops at the next group (<c>[Desktop Action ...]</c> carries its own keys). Values are returned unescaped.
    /// </summary>
    public static IEnumerable<(string Key, string Value)> MainGroup(IEnumerable<string> lines)
    {
        var inEntry = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line[0] == '[')
            {
                if (inEntry)
                {
                    yield break;
                }

                inEntry = line == "[Desktop Entry]";
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (inEntry && equals > 0)
            {
                yield return (line[..equals].TrimEnd(), Unescape(line[(equals + 1)..].TrimStart()));
            }
        }
    }

    /// <summary>The escapes the spec defines for strings: <c>\s</c> space, <c>\n</c>, <c>\t</c>, <c>\r</c> and <c>\\</c>. A list's <c>\;</c> is kept for <see cref="Items"/>.</summary>
    public static string Unescape(string value)
    {
        if (!value.Contains('\\', StringComparison.Ordinal))
        {
            return value;
        }

        StringBuilder result = new();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || i + 1 >= value.Length)
            {
                result.Append(value[i]);
                continue;
            }

            i++;
            result.Append(value[i] switch
            {
                's' => " ",
                'n' => "\n",
                't' => "\t",
                'r' => "\r",
                '\\' => "\\",
                ';' => "\\;",
                _ => "\\" + value[i],
            });
        }

        return result.ToString();
    }

    /// <summary>A semicolon separated list; <c>\;</c> is a semicolon inside an item. Empty items are dropped.</summary>
    public static List<string> Items(string? value) =>
        value is null
            ? []
            : [.. value.Replace("\\;", "\u0001", StringComparison.Ordinal).Split(ListSeparator).Where(item => item.Length > 0).Select(item => item.Replace("\u0001", ";", StringComparison.Ordinal))];

    private static string? Get(Dictionary<string, string> keys, string key) => keys.GetValueOrDefault(key);

    private static string? Localized(Dictionary<string, string> keys, string key, IReadOnlyList<string> locales)
    {
        foreach (var locale in locales)
        {
            if (keys.TryGetValue($"{key}[{locale}]", out var value) && value.Length > 0)
            {
                return value;
            }
        }

        return Get(keys, key);
    }
}
