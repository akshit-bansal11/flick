using System.Globalization;

namespace Flick;

/// <summary>The built-in model catalog: the shared vectors of <c>catalog.rs</c>.</summary>
public sealed class CatalogTests
{
    private static Dictionary<string, string> Fields(string text) =>
        text == "-" ? [] : text.Split(',').Select(pair => pair.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

    private static double? Number(string text) => text == "-" ? null : double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void TheCatalogIsEmbeddedAndEveryRowMatchesRust()
    {
        Assert.True(ModelCatalog.Count > 0);
        var rows = Vectors.Rows("catalog.txt");
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            if (row[0] == "L")
            {
                Assert.Equal(row[2] == "none" ? null : row[2], ModelCatalog.Pattern(row[1]));
                continue;
            }

            Assert.Equal("M", row[0]);
            var api = Fields(row[2]);
            var info = new ModelInfo(
                row[1],
                api.TryGetValue("efforts", out var efforts) ? efforts.Split(';', StringSplitOptions.RemoveEmptyEntries) : null,
                api.TryGetValue("image", out var image) ? bool.Parse(image) : null,
                api.TryGetValue("video", out var video) ? bool.Parse(video) : null,
                api.TryGetValue("price_in", out var priceIn) ? Number(priceIn) : null,
                api.TryGetValue("price_out", out var priceOut) ? Number(priceOut) : null);

            var got = ModelCatalog.Merge(info, bool.Parse(row[3]));

            var want = Fields(row[4]);
            Assert.Equal(want["efforts"], string.Join(';', got.Efforts));
            Assert.Equal(bool.Parse(want["image"]), got.Image);
            Assert.Equal(bool.Parse(want["video"]), got.Video);
            Assert.Equal(Number(want["price_in"]), got.PriceIn);
            Assert.Equal(Number(want["price_out"]), got.PriceOut);
        }
    }
}
