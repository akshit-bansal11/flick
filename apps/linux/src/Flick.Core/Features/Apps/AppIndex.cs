using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>A match of the app index.</summary>
/// <param name="App">The app.</param>
/// <param name="Score">0 to 0.9, comparable with feature item scores (an exact feature keyword scores 1).</param>
internal sealed record AppHit(DesktopApp App, float Score);

/// <summary>Apps matched by name: nucleo-style fuzzy, then a one-edit typo fallback (<c>crates/features/src/search.rs</c>).</summary>
internal sealed class AppIndex
{
    /// <summary>Fuzzy scores are unbounded; apps are squashed into 0..CeilScore so an exact feature keyword (1.0) outranks a fuzzy app.</summary>
    internal const float CeilScore = 0.9f;

    private readonly Lock gate = new();
    private readonly FuzzyMatcher matcher = new();
    private readonly MatchIndex index;

    /// <summary>Indexes <paramref name="apps"/>, in name order (ties by id).</summary>
    public AppIndex(IEnumerable<DesktopApp> apps)
    {
        Apps = [.. apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Id, StringComparer.Ordinal)];
        index = new MatchIndex([.. Apps.Select(a => a.Name)]);
    }

    /// <summary>Every app.</summary>
    public IReadOnlyList<DesktopApp> Apps { get; }

    /// <summary>The app with this desktop file id, or null.</summary>
    public DesktopApp? ById(string id) => Apps.FirstOrDefault(a => a.Id == id);

    /// <summary>The best <paramref name="k"/> apps for <paramref name="text"/>, best first; shorter then alphabetical names break ties. Empty text matches nothing.</summary>
    public List<AppHit> Search(string text, int k)
    {
        var query = text.Trim();
        if (query.Length == 0 || k <= 0)
        {
            return [];
        }

        List<Scored> hits;
        int perfect;
        lock (gate)
        {
            hits = matcher.TopK(query, index, k);
            perfect = matcher.PerfectScore(query);
        }

        List<AppHit> found;
        if (hits.Count == 0)
        {
            found = OneEdit(query, k);
        }
        else
        {
            var ceiling = Math.Max(hits.Max(h => h.Score), perfect);
            found = [.. hits.Select(h => new AppHit(Apps[h.Index], ceiling > 0 ? CeilScore * h.Score / ceiling : 0f))];
        }

        return [.. found
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.App.Name.Length)
            .ThenBy(h => h.App.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .Take(k)];
    }

    /// <summary>Typo fallback: one query word of 4 or more characters within one edit of a word of the name scores 0.3 of the ceiling.</summary>
    private List<AppHit> OneEdit(string query, int k)
    {
        if (query.Length < 4 || query.Any(char.IsWhiteSpace))
        {
            return [];
        }

        return [.. Apps
            .Where(a => a.Name.Split(' ', '-', '_', '.').Any(word => word.Length > 0 && Keywords.OneEdit(query, word)))
            .Take(k)
            .Select(a => new AppHit(a, 0.3f * CeilScore))];
    }
}

/// <summary>The index cache, <c>apps.json</c>: the apps and the stamp of the folders they were read from.</summary>
internal static class AppCache
{
    /// <summary>The cache file for <paramref name="stamp"/> and <paramref name="apps"/>.</summary>
    public static string Write(string stamp, IReadOnlyList<DesktopApp> apps)
    {
        var list = new JsonArray();
        foreach (var app in apps)
        {
            list.Add(new JsonObject
            {
                ["id"] = app.Id,
                ["name"] = app.Name,
                ["exec"] = app.Exec,
                ["file"] = app.FilePath,
                ["generic"] = app.GenericName,
                ["icon"] = app.Icon,
                ["dir"] = app.WorkingDirectory,
                ["tryExec"] = app.TryExec,
                ["terminal"] = app.Terminal,
            });
        }

        return new JsonObject { ["stamp"] = stamp, ["apps"] = list }.ToJsonString();
    }

    /// <summary>The apps in <paramref name="text"/> when it is a cache written for <paramref name="stamp"/>; null for anything else, a damaged file included.</summary>
    public static List<DesktopApp>? Read(string text, string stamp)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root || (string?)root["stamp"] != stamp || root["apps"] is not JsonArray list)
            {
                return null;
            }

            List<DesktopApp> apps = [];
            foreach (var node in list)
            {
                if (node is not JsonObject o || (string?)o["id"] is not { } id || (string?)o["name"] is not { } name
                    || (string?)o["exec"] is not { } exec || (string?)o["file"] is not { } file)
                {
                    return null;
                }

                apps.Add(new DesktopApp(id, name, exec, file)
                {
                    GenericName = (string?)o["generic"] ?? string.Empty,
                    Icon = (string?)o["icon"],
                    WorkingDirectory = (string?)o["dir"],
                    TryExec = (string?)o["tryExec"],
                    Terminal = (bool?)o["terminal"] ?? false,
                });
            }

            return apps;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
