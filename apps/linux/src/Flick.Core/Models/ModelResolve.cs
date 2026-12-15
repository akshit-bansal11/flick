namespace Flick;

/// <summary>The pick rule (<c>resolve</c> in <c>models.rs</c>), pinned by <c>vectors/models.txt</c>.</summary>
internal static class ModelResolve
{
    /// <summary>
    /// Resolves a role. <paramref name="enabled"/> is the provider order. An explicit <paramref name="pick"/> (<c>provider/model</c>, split at
    /// the first <c>/</c>) whose provider is enabled and whose model is indexed wins and is pinned. Otherwise the cheapest enabled model that
    /// meets the role's needs wins; a missing price ranks last, and ties go to provider order, then id. Null when nothing qualifies.
    /// </summary>
    public static ResolvedModel? Resolve(ModelIndex index, IReadOnlyList<string> enabled, ModelRole role, string? pick)
    {
        if (pick?.Split('/', 2) is [var provider, var model] && enabled.Contains(provider) && index.Get(provider, model) is not null)
        {
            return new ResolvedModel(provider, model, false);
        }

        (double Rank, int Position, string Provider, string Model)? best = null;
        for (var position = 0; position < enabled.Count; position++)
        {
            if (!index.Providers.TryGetValue(enabled[position], out var records))
            {
                continue;
            }

            foreach (var record in records.Where(r => role.Accepts(r.Caps)))
            {
                var rank = record.Caps.Rank ?? double.PositiveInfinity;
                if (best is not { } held || Compare(rank, position, record.Id, held.Rank, held.Position, held.Model) < 0)
                {
                    best = (rank, position, enabled[position], record.Id);
                }
            }
        }

        return best is { } found ? new ResolvedModel(found.Provider, found.Model, true) : null;
    }

    private static int Compare(double rank, int position, string id, double otherRank, int otherPosition, string otherId)
    {
        var byRank = rank.CompareTo(otherRank);
        if (byRank != 0)
        {
            return byRank;
        }

        return position != otherPosition ? position.CompareTo(otherPosition) : string.CompareOrdinal(id, otherId);
    }
}
