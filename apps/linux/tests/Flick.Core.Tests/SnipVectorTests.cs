using System.Globalization;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// <c>vectors/snip.txt</c>: defaults, select options, option reads, bound hotkeys, prompts, colour text, file names, valid values,
/// extensions and recording sound. U is Windows paths (the POSIX rule is in
/// <see cref="SnipFilesTests"/>).
/// </summary>
public class SnipVectorTests
{
    private static readonly IReadOnlyList<string[]> Rows = Vectors.Rows("snip.txt");

    private static IEnumerable<string[]> Kind(string kind) => Rows.Where(r => r[0] == kind);

    private static string Dash(string text) => text.Length == 0 ? "-" : text;

    private static TomlTable Table(string inline)
    {
        Assert.True(TomlSerializer.TryDeserialize<TomlTable>("t = " + inline, out var parsed), inline);
        return (TomlTable)parsed!["t"];
    }

    private static SnipFn Fn(string key, string suffix) => SnipFns.FromId(key[..^suffix.Length]) ?? throw new InvalidOperationException(key);

    // The value SnipOptions reads for `key`, written as the vectors write it.
    private static string Read(SnipOptions o, string key) => Dash(key switch
    {
        _ when key.EndsWith("_enabled", StringComparison.Ordinal) => o.Enabled(Fn(key, "_enabled")) ? "true" : "false",
        _ when key.EndsWith("_hotkey", StringComparison.Ordinal) => o.Hotkey(Fn(key, "_hotkey")),
        "shot_area" => o.ShotArea.Id(),
        "shot_format" => o.ShotFormat,
        "shot_quality" => o.ShotQuality.ToString(CultureInfo.InvariantCulture),
        "colour_format" => o.ColourFormat,
        "record_area" => o.RecordArea.Id(),
        "record_sound" => o.RecordSound,
        "record_format" => o.RecordFormat,
        "ai_text_prompt" => o.AiTextPrompt,
        "ai_shot_prompt" => o.AiShotPrompt,
        "ai_shot_area" => o.AiShotArea.Id(),
        "ai_video_prompt" => o.AiVideoPrompt,
        "ai_video_area" => o.AiVideoArea.Id(),
        "folder" => o.Folder,
        "target_language" => o.TargetLanguage,
        _ => throw new InvalidOperationException("unknown key " + key),
    });

    private static IEnumerable<int> Taken(string text)
    {
        if (text == "-")
        {
            return [];
        }

        if (text.Split("..") is [var from, var to])
        {
            var start = int.Parse(from, CultureInfo.InvariantCulture);
            return Enumerable.Range(start, int.Parse(to, CultureInfo.InvariantCulture) - start + 1);
        }

        return text.Split(';').Select(i => int.Parse(i, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DefaultsMatchAndTheSchemaListsTheKeysInOrder()
    {
        var defaults = SnipOptions.From(new TomlTable());
        var rows = Kind("D").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Equal(row[2], Read(defaults, row[1]));
        }

        var schema = new SnipFeature(Availability.Yes, _ => null, _ => { }).SettingsSchema.Fields;
        Assert.Equal(rows.Select(r => r[1]), schema.Select(f => f.Key));
    }

    [Fact]
    public void SelectsOfferTheListedOptions()
    {
        var schema = new SnipFeature(Availability.Yes, _ => null, _ => { }).SettingsSchema.Fields;
        foreach (var row in Kind("L"))
        {
            var select = Assert.IsType<FieldKind.Select>(schema.Single(f => f.Key == row[1]).Kind);
            Assert.Equal(row[2], string.Join(';', select.Options));
        }
    }

    [Fact]
    public void OptionsReadAsListed()
    {
        foreach (var row in Kind("O"))
        {
            Assert.Equal(row[3], Read(SnipOptions.From(Table(row[1])), row[2]));
        }
    }

    [Fact]
    public void BoundHotkeysAreListed()
    {
        foreach (var row in Kind("K"))
        {
            var bound = SnipOptions.From(Table(row[1])).Hotkeys().Select(h => h.Fn.Id() + "=" + h.Accelerator);
            Assert.Equal(row[2], Dash(string.Join(';', bound)));
        }
    }

    [Fact]
    public void ColoursAreWrittenInEachFormat()
    {
        foreach (var row in Kind("C"))
        {
            var rgb = row[2].Split(' ').Select(c => byte.Parse(c, CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(row[3], new SnipColour(rgb[0], rgb[1], rgb[2]).Text(row[1]));
        }
    }

    [Fact]
    public void FileNamesTakeTheFirstFreeIndex()
    {
        foreach (var row in Kind("F"))
        {
            using var dir = new TempFolder();
            var t = row[2].Split(' ').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();
            var stem = row[1] + "-" + SnipFiles.Stamp(new DateTime(t[0], t[1], t[2], t[3], t[4], t[5], DateTimeKind.Local));
            foreach (var i in Taken(row[4]))
            {
                File.WriteAllBytes(dir.File(i == 0 ? stem + "." + row[3] : string.Create(CultureInfo.InvariantCulture, $"{stem}-{i}.{row[3]}")), []);
            }

            if (row[5] == "err")
            {
                Assert.Throws<IOException>(() => SnipFiles.UniqueFile(dir.Root, stem, row[3]));
                continue;
            }

            var (path, file) = SnipFiles.UniqueFile(dir.Root, stem, row[3]);
            file.Dispose();
            Assert.Equal(dir.File(row[5]), path);
        }
    }

    [Fact]
    public void OnlyTheListedValuesAreValid()
    {
        foreach (var row in Kind("A"))
        {
            var text = row[2] == "-" ? string.Empty : row[2];
            var ok = row[1] switch
            {
                "area" => SnipFns.AreaFromId(text) is not null,
                "shot_format" => SnipOptions.ShotFormats.Contains(text),
                "sound" => SnipOptions.RecordSounds.Contains(text),
                "record_format" => SnipOptions.RecordFormats.Contains(text),
                _ => throw new InvalidOperationException(row[1]),
            };
            Assert.Equal(row[3] == "ok", ok);
        }
    }

    [Fact]
    public void FormatsHaveTheirExtensions()
    {
        foreach (var row in Kind("E"))
        {
            Assert.Equal(row[3], SnipFiles.Extension(row[2]));
        }
    }

    [Fact]
    public void PromptsFallBackToTheDefaultAndNameTheLanguage()
    {
        var rows = Kind("P").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var fn = SnipFns.FromId(row[1]) ?? throw new InvalidOperationException(row[1]);
            var prompt = row[2] == "-" ? string.Empty : row[2];
            Assert.Equal(row[4], Dash(SnipOptions.RenderPrompt(fn, prompt, row[3])));
        }
    }

    [Fact]
    public void SoundsCaptureTheListedDevices()
    {
        var rows = Kind("S").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var sound = RecordNames.ParseSound(row[1]) ?? throw new InvalidOperationException(row[1]);
            Assert.Equal((row[2] == "true", row[3] == "true"), (sound.HasMic(), sound.HasSystem()));
        }
    }
}
