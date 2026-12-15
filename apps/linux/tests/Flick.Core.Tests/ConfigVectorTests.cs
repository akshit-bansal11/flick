using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// The shared config vectors, read as <c>vectors/README.md</c> and <c>crates/launcher-core/tests/vectors.rs</c> write them.
/// <c>config.txt</c> rows: <c>C | file | key | value</c> (the key has this value; <c>default.toml</c> lists every key, the other files only what
/// differs from it), <c>X | file | key</c> (the key is absent), <c>E | file</c> (loading fails), <c>S | entries | ok:... or err:...</c>
/// (<c>validate_skip</c>, entries separated by <c>;</c>). Values: strings quoted raw, floats as Rust <c>{:?}</c> prints them, arrays
/// <c>[a, b]</c>, tables inside arrays <c>{k = v}</c> with sorted keys. Keys this version does not know are kept by the Linux app and
/// ignored by Windows, so they are left out of the comparison. Until the controller commits <c>config.txt</c>, the tests fail naming it.
/// </summary>
public class ConfigVectorTests
{
    private const string DefaultFile = "default.toml";
    private const string HotkeyKey = "general.hotkey";
    private const string WindowsHotkey = "\"Alt+Space\"";

    // The launcher's own `hotkey = …` line; Snip keys such as `text_hotkey` do not count.
    private static readonly Regex LauncherHotkeyLine = new(@"(?m)^\s*hotkey\s*=", RegexOptions.CultureInvariant);

    private static string ConfigFolder => Vectors.Path("vectors", "config");

    private static SortedDictionary<string, string> Listing(AppConfig config)
    {
        var listing = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Add(TomlSerializer.Deserialize<TomlTable>(config.ToToml())!, string.Empty, listing);
        return listing;
    }

    private static void Add(object? value, string path, SortedDictionary<string, string> listing)
    {
        if (value is TomlTable { Count: > 0 } table)
        {
            foreach (var (key, inner) in table)
            {
                Add(inner, path.Length == 0 ? key : path + "." + key, listing);
            }

            return;
        }

        listing[path] = Render(value);
    }

    private static string Render(object? value) => value switch
    {
        string s => "\"" + s + "\"",
        bool b => b ? "true" : "false",
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => Float(d),
        TomlTable table => "{" + string.Join(", ", table.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} = {Render(p.Value)}")) + "}",
        IEnumerable items => "[" + string.Join(", ", items.Cast<object?>().Select(Render)) + "]",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    /// <summary>Rust <c>{:?}</c> of a float: shortest round-trip digits, always with a decimal point.</summary>
    private static string Float(double d)
    {
        var text = d.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? text : text + ".0";
    }

    [Fact]
    public void EveryTomlFileLoadsToItsListing()
    {
        var rows = Vectors.Rows("config.txt");
        Assert.Contains(rows, r => r[0] == "C");
        Assert.True(Directory.Exists(ConfigFolder), $"vectors/config/ is missing from this checkout ({ConfigFolder})");
        var files = Directory.GetFiles(ConfigFolder, "*.toml").Select(f => new FileInfo(f).Name).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);
        var defaults = Listing(AppConfig.Parse(string.Empty));

        // The C rows are differences from the Windows defaults, so start from those.
        defaults[HotkeyKey] = WindowsHotkey;

        foreach (var file in files)
        {
            var text = File.ReadAllText(Path.Combine(ConfigFolder, file));
            if (rows.Any(r => r[0] == "E" && r[1] == file))
            {
                Assert.Throws<InvalidDataException>(() => AppConfig.Parse(text));
                continue;
            }

            var want = file == DefaultFile ? new SortedDictionary<string, string>(StringComparer.Ordinal) : new SortedDictionary<string, string>(defaults, StringComparer.Ordinal);
            foreach (var row in rows.Where(r => r[0] is "C" or "X" && r.Length > 1 && r[1] == file))
            {
                if (row[0] == "C")
                {
                    Assert.True(row.Length >= 4, $"vectors/config.txt: a C row needs `C | file | key | value`, got {string.Join(" | ", row)}");
                    want[row[2]] = row[3];
                }
                else
                {
                    want.Remove(row[2]);
                }
            }

            // Linux keeps its own default hotkey (Alt+Space opens the window menu on most desktops), so a file that
            // does not set one lists the Linux default where the Windows reference lists its own.
            if (want.TryGetValue(HotkeyKey, out var hotkey) && hotkey == WindowsHotkey && !LauncherHotkeyLine.IsMatch(text))
            {
                want[HotkeyKey] = "\"" + Hotkeys.LinuxDefault + "\"";
            }

            var got = Listing(AppConfig.Parse(text));
            if (file != DefaultFile)
            {
                foreach (var unknown in got.Keys.Where(k => !defaults.ContainsKey(k) && !want.ContainsKey(k)).ToList())
                {
                    got.Remove(unknown);
                }
            }

            Assert.Equal(want.Select(p => $"{p.Key} = {p.Value}"), got.Select(p => $"{p.Key} = {p.Value}"));
        }
    }

    [Fact]
    public void EveryRowNamesAFileThatExists()
    {
        foreach (var row in Vectors.Rows("config.txt").Where(r => r[0] is "C" or "X" or "E"))
        {
            Assert.True(File.Exists(Path.Combine(ConfigFolder, row[1])), $"vectors/config.txt names vectors/config/{row[1]}, which is not there");
        }
    }

    [Fact]
    public void SkipRowsValidateAsRustDoes()
    {
        var rows = Vectors.Rows("config.txt").Where(r => r[0] == "S").ToList();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var entries = row[1].Split(';');
            var error = SkipRules.Validate(entries, out var list);
            var got = error is { } e ? "err:" + e : "ok:" + string.Join(';', list);
            Assert.True(string.Equals(row[2], got, StringComparison.OrdinalIgnoreCase), $"vectors/config.txt: `{string.Join(" | ", row)}` gave {got}");
        }
    }
}
