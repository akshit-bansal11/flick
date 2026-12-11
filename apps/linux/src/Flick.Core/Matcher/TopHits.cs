namespace Flick;

/// <summary>
/// The best few hits of a list scanned in order, kept as it is scanned: a bounded insertion instead of sorting every hit. The order is
/// the Rust one (<c>sort_by(score desc, index asc)</c> then <c>take(limit)</c>).
/// </summary>
internal static class TopHits
{
    /// <summary>
    /// Offers hit <paramref name="index"/> with <paramref name="score"/> to <paramref name="hits"/> (best first, at most
    /// <paramref name="limit"/>). Indexes must be offered in increasing order, so an equal score goes after the ones already kept.
    /// </summary>
    public static void Offer(List<(int Index, float Score)> hits, int limit, int index, float score)
    {
        if (hits.Count == limit && score <= hits[^1].Score)
        {
            return;
        }

        var at = hits.Count;
        while (at > 0 && hits[at - 1].Score < score)
        {
            at--;
        }

        hits.Insert(at, (index, score));
        if (hits.Count > limit)
        {
            hits.RemoveAt(limit);
        }
    }
}
