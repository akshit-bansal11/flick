using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// The shared config vectors: every <c>vectors/config/*.toml</c> parses to the flat listing <c>vectors/config.txt</c> holds for it.
/// Row format read here: <c>file.toml | a.b.c = v</c>, one row per value (see <see cref="TomlFlat"/> for how values are written), the
/// rows of a file in any order. Until the Mac plan's step 2.1 lands the files, these tests fail naming the missing file.
/// </summary>
public class ConfigVectorTests
{
    private static Dictionary<string, List<string>> Listings()
    {
        var listings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var row in Vectors.Rows("config.txt"))
        {
            Assert.True(row.Length >= 2, $"vectors/config.txt: a row needs `file.toml | a.b.c = v`, got {string.Join('|', row)}");
            if (!listings.TryGetValue(row[0], out var lines))
            {
                lines = [];
                listings[row[0]] = lines;
            }

            lines.Add(string.Join('|', row.Skip(1)));
        }

        return listings;
    }

    private static string ConfigFolder => Vectors.Path("vectors", "config");

    [Fact]
    public void EveryTomlFileMatchesItsListing()
    {
        var listings = Listings();
        Assert.True(Directory.Exists(ConfigFolder), $"vectors/config/ is missing from this checkout ({ConfigFolder}). The shared vectors come from the Mac plan's step 2.1.");
        var files = Directory.GetFiles(ConfigFolder, "*.toml").Select(f => new FileInfo(f).Name).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            Assert.True(listings.ContainsKey(file), $"vectors/config.txt has no rows for vectors/config/{file}");
            var table = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(Path.Combine(ConfigFolder, file)))!;

            Assert.Equal(listings[file].Order(StringComparer.Ordinal), TomlFlat.List(table).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void EveryListingNamesAFileThatExists()
    {
        foreach (var file in Listings().Keys)
        {
            Assert.True(File.Exists(Path.Combine(ConfigFolder, file)), $"vectors/config.txt names vectors/config/{file}, which is not there");
        }
    }
}
