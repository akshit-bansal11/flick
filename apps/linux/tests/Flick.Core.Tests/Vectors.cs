using System.Text;

namespace Flick;

/// <summary>
/// Reader for the shared fixtures in <c>vectors/</c> at the repository root, the same files the Rust and Swift tests read. Plain
/// text: <c>#</c> comments, <c>|</c> separators, <c>\n</c> and <c>\</c> escapes, and <c>{+}</c> dropped (it keeps fake keys from
/// matching secret scanners as one literal).
/// </summary>
internal static class Vectors
{
    /// <summary>The repository root: the folder above <c>apps/linux</c>. Found by walking up from the test binary.</summary>
    public static string RepoRoot { get; } = FindRoot();

    /// <summary>The path of a file under the repository root.</summary>
    public static string Path(params string[] parts) => System.IO.Path.Combine([RepoRoot, .. parts]);

    /// <summary>
    /// The rows of <c>vectors/<paramref name="file"/></c>: each non-blank, non-comment line split on <c>|</c> and unescaped. Fails the
    /// test, saying why, when the file is not there.
    /// </summary>
    public static IReadOnlyList<string[]> Rows(string file)
    {
        var path = Path("vectors", file);
        if (!File.Exists(path))
        {
            Assert.Fail($"vectors/{file} is missing from this checkout ({path}). The shared vectors come from PLAN-macos step 1.1.");
        }

        return [.. File.ReadAllLines(path)
            .Where(line => line.Trim().Length > 0 && !line.TrimStart().StartsWith('#'))
            .Select(line => line.Split('|').Select(field => Unescape(field.Trim())).ToArray())];
    }

    /// <summary>Resolves <c>\n</c> and <c>\</c>, and drops <c>{+}</c>.</summary>
    public static string Unescape(string text)
    {
        var plain = text.Replace("{+}", string.Empty, StringComparison.Ordinal);
        var result = new StringBuilder(plain.Length);
        for (var i = 0; i < plain.Length; i++)
        {
            if (plain[i] == '\\' && i + 1 < plain.Length && plain[i + 1] is 'n' or '\\')
            {
                result.Append(plain[i + 1] == 'n' ? '\n' : '\\');
                i++;
            }
            else
            {
                result.Append(plain[i]);
            }
        }

        return result.ToString();
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "apps", "linux", "Flick.Linux.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (the folder holding apps/linux/Flick.Linux.slnx) was not found above " + AppContext.BaseDirectory);
    }
}
