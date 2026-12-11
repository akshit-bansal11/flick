namespace Flick;

/// <summary>An item the ranker can order: it has an id, a title and a score the ranker rewrites.</summary>
internal interface IRankItem
{
    /// <summary>The item's id, passed to the rank hooks (for example <c>app:firefox</c>).</summary>
    string Id { get; }

    /// <summary>The title shown to the user; the tie-breakers read it.</summary>
    string Title { get; }

    /// <summary>On entry the raw match score; on exit the blended score.</summary>
    float Score { get; set; }
}

/// <summary>An extra score for an item, for example from usage history. Called per item per query.</summary>
internal interface IRankHook
{
    /// <summary>The boost added to the normalised match score (0..1 scale). May be negative.</summary>
    float Boost(string query, string itemId);
}

/// <summary>Score blending and ordering, exactly <c>rank</c> in <c>crates/launcher-core/src/ranking.rs</c>.</summary>
internal static class Ranking
{
    /// <summary>
    /// Blends scores and sorts <paramref name="items"/> best first. On entry each item's score is its raw match score; it is normalised by
    /// the best score in the list (so 0..1), then every hook's boost is added. Ties: the shorter title (in characters), then the
    /// case-insensitive alphabetical one, then the earlier position.
    /// </summary>
    public static void Rank<T>(List<T> items, string query, IReadOnlyList<IRankHook> hooks)
        where T : IRankItem
    {
        var max = items.Aggregate(0f, (best, item) => Math.Max(best, item.Score));
        foreach (var item in items)
        {
            var baseScore = max > 0f ? item.Score / max : 0f;
            var boost = 0f;
            foreach (var hook in hooks)
            {
                boost += hook.Boost(query, item.Id);
            }

            item.Score = baseScore + boost;
        }

        var sorted = items
            .Select((item, position) => (Item: item, Position: position, Length: item.Title.EnumerateRunes().Count(), Lower: item.Title.ToLowerInvariant()))
            .OrderByDescending(x => x.Item.Score)
            .ThenBy(x => x.Length)
            .ThenBy(x => x.Lower, StringComparer.Ordinal)
            .ThenBy(x => x.Position)
            .Select(x => x.Item)
            .ToList();
        items.Clear();
        items.AddRange(sorted);
    }
}
