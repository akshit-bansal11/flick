using System.Collections;
using System.Globalization;
using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

/// <summary>One saved snippet (<c>Snippet</c> of <c>crates/features/src/snippets/file.rs</c>).</summary>
/// <param name="Name">Name shown in the list.</param>
/// <param name="Text">Template text; see <see cref="SnippetExpand"/>.</param>
/// <param name="Keywords">Extra search words.</param>
internal sealed record Snippet(string Name, string Text, IReadOnlyList<string> Keywords)
{
    /// <summary>Equal when the name, the text and the keywords (in order) are.</summary>
    public bool Equals(Snippet? other) =>
        other is not null && Name == other.Name && Text == other.Text && Keywords.SequenceEqual(other.Keywords, StringComparer.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Name, Text, Keywords.Count);
}

/// <summary>
/// The <c>snippets.toml</c> file beside <c>config.toml</c>: a tolerant parse, an atomic 0600 write and the first-run examples, as
/// <c>file.rs</c>. Format: <c>[[snippet]]</c> tables with <c>name</c>, <c>text</c> and optional <c>keywords</c>.
/// </summary>
internal static class SnippetFile
{
    /// <summary>Most snippets kept.</summary>
    public const int MaxSnippets = 500;

    /// <summary>Longest name, in characters.</summary>
    public const int MaxName = 100;

    /// <summary>Longest snippet text, in characters.</summary>
    public const int MaxText = 20_000;

    /// <summary>The examples written on first start.</summary>
    public static IReadOnlyList<Snippet> Examples { get; } =
    [
        new("Today's date", "{date}", ["date", "today"]),
        new("Email sign-off", "Best regards,\n{cursor}", ["signature", "regards"]),
    ];

    /// <summary>
    /// Parses file text. Entries without a name or text, or with a field of the wrong type, are skipped and counted. Only text that is not
    /// TOML at all is an error (<see cref="InvalidDataException"/>, naming no content).
    /// </summary>
    public static (List<Snippet> List, int Skipped) Parse(string text)
    {
        var table = new TomlTable();
        if (text.Trim().Length > 0)
        {
            if (!TomlSerializer.TryDeserialize<TomlTable>(text, out var parsed) || parsed is null)
            {
                throw new InvalidDataException("snippets.toml is not valid TOML");
            }

            table = parsed;
        }

        List<Snippet> list = [];
        if (!table.TryGetValue("snippet", out var value) || value is TomlTable or string || value is not IEnumerable entries)
        {
            return (list, 0);
        }

        var skipped = 0;
        foreach (var entry in entries)
        {
            if (Read(entry) is { } snippet && snippet.Name.Trim().Length > 0 && list.Count < MaxSnippets)
            {
                list.Add(snippet);
            }
            else
            {
                skipped++;
            }
        }

        return (list, skipped);
    }

    /// <summary>Checks the limits the editor enforces; throws <see cref="InvalidDataException"/> with the sentence to show.</summary>
    public static void Validate(IReadOnlyList<Snippet> list)
    {
        if (list.Count > MaxSnippets)
        {
            throw new InvalidDataException("Too many snippets (500 at most).");
        }

        foreach (var snippet in list)
        {
            if (snippet.Name.Trim().Length == 0)
            {
                throw new InvalidDataException("Every snippet needs a name.");
            }

            if (snippet.Name.EnumerateRunes().Count() > MaxName)
            {
                throw new InvalidDataException("A snippet name is longer than 100 characters.");
            }

            if (snippet.Text.EnumerateRunes().Count() > MaxText)
            {
                throw new InvalidDataException("A snippet is longer than 20,000 characters.");
            }
        }
    }

    /// <summary>The file text for <paramref name="list"/>; keywords are written only when there are some.</summary>
    public static string Serialize(IReadOnlyList<Snippet> list)
    {
        var tables = new TomlTableArray();
        foreach (var snippet in list)
        {
            var table = new TomlTable { ["name"] = snippet.Name, ["text"] = snippet.Text };
            if (snippet.Keywords.Count > 0)
            {
                table["keywords"] = TomlWrite.Strings(snippet.Keywords);
            }

            tables.Add(table);
        }

        return TomlSerializer.Serialize(new TomlTable { ["snippet"] = tables });
    }

    /// <summary>
    /// Validates, then writes <paramref name="list"/> through a temporary file and a rename (0600). Refuses (<see cref="InvalidDataException"/>)
    /// to replace a file that is not valid TOML or has entries the parse skipped, so no snippet is lost.
    /// </summary>
    public static void Write(string path, IReadOnlyList<Snippet> list)
    {
        Validate(list);
        CheckReplaceable(path);
        PrivateFile.WriteAtomic(path, Serialize(list));
    }

    // Throws when the file at path exists but does not parse fully: overwriting it would lose the snippets Flick could not read. A missing
    // file is fine.
    private static void CheckReplaceable(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return;
        }

        if (Parse(text).Skipped is var skipped and > 0)
        {
            throw new InvalidDataException(
                string.Create(CultureInfo.InvariantCulture, $"snippets.toml has {skipped} entries Flick cannot read (a missing name or text, or past 500). Fix them in the file first; saving now would delete them."));
        }
    }

    /// <summary>Reads the file; writes the examples first when it does not exist. The second value counts skipped entries.</summary>
    public static (List<Snippet> List, int Skipped) LoadOrCreate(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            Write(path, Examples);
            return ([.. Examples], 0);
        }

        return Parse(text);
    }

    // One entry as serde reads it: name and text required strings, keywords an optional array of strings; anything else fails it.
    private static Snippet? Read(object? entry)
    {
        if (entry is not TomlTable table
            || !table.TryGetValue("name", out var name) || name is not string named
            || !table.TryGetValue("text", out var text) || text is not string body)
        {
            return null;
        }

        List<string> keywords = [];
        if (table.TryGetValue("keywords", out var words))
        {
            if (words is TomlTable or string || words is not IEnumerable items)
            {
                return null;
            }

            foreach (var item in items)
            {
                if (item is not string word)
                {
                    return null;
                }

                keywords.Add(word);
            }
        }

        return new Snippet(named, body, keywords);
    }
}
