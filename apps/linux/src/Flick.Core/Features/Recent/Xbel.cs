using System.Globalization;
using System.Xml;

namespace Flick;

/// <summary>One recently used local file from <c>recently-used.xbel</c>.</summary>
/// <param name="Path">Absolute local path.</param>
/// <param name="Used">The newest of the entry's <c>added</c>, <c>modified</c> and <c>visited</c> times.</param>
internal sealed record XbelEntry(string Path, DateTimeOffset Used);

/// <summary>
/// Reads the freedesktop recent-files list (<c>$XDG_DATA_HOME/recently-used.xbel</c>, the XBEL file GTK and KDE write): each
/// <c>bookmark</c> element's <c>href</c> and times. Only <c>file://</c> links to this machine are kept. Pure: takes the text.
/// </summary>
internal static class Xbel
{
    /// <summary>
    /// The local files of <paramref name="text"/>, newest first, at most <paramref name="keep"/>. An entry without a readable time sorts
    /// last; a file listed twice keeps its newest entry. Text that is not XML gives the entries read before the fault.
    /// </summary>
    public static List<XbelEntry> Parse(string text, int keep)
    {
        var newest = new Dictionary<string, XbelEntry>(StringComparer.Ordinal);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), settings);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "bookmark" || LocalPath(reader.GetAttribute("href")) is not { } path)
                {
                    continue;
                }

                var used = Newest(reader.GetAttribute("added"), reader.GetAttribute("modified"), reader.GetAttribute("visited"));
                if (!newest.TryGetValue(path, out var seen) || seen.Used < used)
                {
                    newest[path] = new XbelEntry(path, used);
                }
            }
        }
        catch (XmlException)
        {
            // A half-written or broken file: keep what was read.
        }

        return [.. newest.Values.OrderByDescending(entry => entry.Used).ThenBy(entry => entry.Path, StringComparer.Ordinal).Take(keep)];
    }

    /// <summary>The absolute local path of a <c>file:</c> link with no host, unescaped; null for anything else.</summary>
    public static string? LocalPath(string? href) =>
        Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.IsFile && uri.Host.Length == 0 && uri.LocalPath.StartsWith('/') ? uri.LocalPath : null;

    private static DateTimeOffset Newest(params string?[] stamps)
    {
        var newest = DateTimeOffset.MinValue;
        foreach (var stamp in stamps)
        {
            if (DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at > newest)
            {
                newest = at;
            }
        }

        return newest;
    }
}
