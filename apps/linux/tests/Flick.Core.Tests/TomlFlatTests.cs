using Flick.Toml;
using Tomlyn;
using Tomlyn.Model;

namespace Flick;

public class TomlFlatTests
{
    private static List<string> Flat(string toml) => TomlFlat.List(TomlSerializer.Deserialize<TomlTable>(toml)!);

    [Fact]
    public void ScalarsAndTablesGetDottedPaths()
    {
        var lines = Flat("""
            top = 1
            [a]
            s = "x"
            f = 0.5
            on = true
            [a.b]
            deep = false
            """);

        Assert.Equal(["top = 1", "a.s = \"x\"", "a.f = 0.5", "a.on = true", "a.b.deep = false"], lines);
    }

    [Fact]
    public void StringsEscapeBackslashAndQuote() =>
        Assert.Equal(["p = \"C:\\\\x\\\"y\""], Flat("p = 'C:\\x\"y'"));

    [Fact]
    public void ArraysAreBracketed()
    {
        Assert.Equal(["xs = [1, 2]", "ys = [\"a\", \"b\"]", "none = []"], Flat("xs = [1, 2]\nys = [\"a\", \"b\"]\nnone = []"));
    }

    [Fact]
    public void ArraysOfTablesGetAnIndex()
    {
        var lines = Flat("""
            [[w]]
            name = "a"
            [[w]]
            name = "b"
            [w.extra]
            on = true
            """);

        Assert.Equal(["w[0].name = \"a\"", "w[1].name = \"b\"", "w[1].extra.on = true"], lines);
    }
}
