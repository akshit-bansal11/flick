using System.Runtime.CompilerServices;

namespace Flick;

/// <summary>One Find result.</summary>
/// <param name="Where">Full path.</param>
/// <param name="Name">File name.</param>
/// <param name="Parent">Path of the folder holding it.</param>
/// <param name="IsDir">Whether it is a folder.</param>
/// <param name="Score">Match score of the matcher, higher is better; not on the 0 to 1 scale of an item.</param>
internal sealed record FileHit(string Where, string Name, string Parent, bool IsDir, int Score);

/// <summary>
/// The file index Find searches: the last full scan plus the changes the watcher saw since. Readable from any thread; a scan replaces the
/// store whole and clears the changes.
/// </summary>
internal sealed class FileIndex
{
    private readonly Lock gate = new();
    private FileStore store = FileStore.Empty;
    private FileOverlay overlay = new();

    /// <summary>Number of scanned entries.</summary>
    public int Count
    {
        get
        {
            lock (gate)
            {
                return store.Count;
            }
        }
    }

    /// <summary>The scan roots of the current store.</summary>
    public IReadOnlyList<FileRoot> Roots
    {
        get
        {
            lock (gate)
            {
                return store.Roots;
            }
        }
    }

    /// <summary>Changes held on top of the store.</summary>
    public int PendingChanges
    {
        get
        {
            lock (gate)
            {
                return overlay.Count;
            }
        }
    }

    /// <summary>Publishes a fresh scan and drops the changes it already covers.</summary>
    public void Replace(FileStore next)
    {
        lock (gate)
        {
            store = next;
            overlay = new FileOverlay();
        }
    }

    /// <summary>Drops everything held (the feature stopped).</summary>
    public void Clear() => Replace(FileStore.Empty);

    /// <summary>Layers watcher changes over the store.</summary>
    public void Apply(IEnumerable<FileChange> changes)
    {
        lock (gate)
        {
            overlay = overlay.Apply(changes);
        }
    }

    /// <summary>
    /// The best <paramref name="limit"/> names for <paramref name="text"/>, best first. The store is matched in chunks on every core; a name
    /// that lacks a letter the query needs is ruled out by one AND before the matcher sees it. The score of a hit is its name's score plus an
    /// eighth of its folder's name score. Blank text matches nothing.
    /// </summary>
    public List<FileHit> Find(string text, int limit, CancellationToken cancellationToken = default)
    {
        var query = text.Trim();
        FileStore current;
        FileOverlay changes;
        lock (gate)
        {
            (current, changes) = (store, overlay);
        }

        if (query.Length == 0 || limit <= 0)
        {
            return [];
        }

        var wanted = RequiredLetters(query);
        var keep = limit + Math.Min(changes.RemovedCount, 64);
        var slots = new List<Scored>[current.ChunkCount];
        Parallel.For(0, slots.Length, new ParallelOptions { CancellationToken = cancellationToken }, chunk =>
        {
            var start = chunk * FileStore.ChunkSize;
            // Optimised at once: it runs for every name, long before tiered compilation would promote it.
            slots[chunk] = new FuzzyMatcher().TopK(
                query,
                current.Chunk(chunk),
                keep,
                [MethodImpl(MethodImplOptions.AggressiveOptimization)] (i) => (current.Letters(start + i) & wanted) == wanted);
        });

        List<(int At, int Score)> found = [];
        for (var chunk = 0; chunk < slots.Length; chunk++)
        {
            found.AddRange(slots[chunk].Select(hit => (chunk * FileStore.ChunkSize + hit.Index, hit.Score)));
        }

        var matcher = new FuzzyMatcher();
        found.AddRange(matcher.TopK(query, changes.Names, keep).Select(hit => (current.Count + hit.Index, hit.Score)));

        // Best first; equal scores: the shorter name, then the alphabetical one, then the earlier entry.
        string NameOf(int at) => at < current.Count ? current.Name(at) : changes.Entries[at - current.Count].Name;
        IOrderedEnumerable<(int At, int Score)> Ranked(IEnumerable<(int At, int Score)> rows) =>
            rows.OrderByDescending(f => f.Score).ThenBy(f => NameOf(f.At).Length).ThenBy(f => NameOf(f.At), StringComparer.OrdinalIgnoreCase).ThenBy(f => f.At);

        // The folder's name counts for an eighth, but only for the names that can still make the list.
        var best = Ranked(found).Take(keep * 2).ToList();
        for (var i = 0; i < best.Count; i++)
        {
            if (best[i].At < current.Count && current.Parent(best[i].At) is { } parent)
            {
                best[i] = (best[i].At, best[i].Score + ((matcher.Score(query, current.Chunk(parent / FileStore.ChunkSize), parent % FileStore.ChunkSize) ?? 0) / 8));
            }
        }

        List<FileHit> hits = [];
        foreach (var (at, score) in Ranked(best))
        {
            if (hits.Count == limit)
            {
                break;
            }

            if (at < current.Count)
            {
                var path = current.PathOf(at);
                if (!changes.Hides(path))
                {
                    hits.Add(new FileHit(path, current.Name(at), current.ParentPathOf(at), current.IsDir(at), score));
                }
            }
            else
            {
                var entry = changes.Entries[at - current.Count];
                hits.Add(new FileHit(entry.Where, entry.Name, Path.GetDirectoryName(entry.Where) ?? string.Empty, entry.IsDir, score));
            }
        }

        return hits;
    }

    /// <summary>
    /// Up to <paramref name="limit"/> entries that <paramref name="keep"/> accepts, in index order, each with score 0: the search of the
    /// natural-language finder when a phrase holds filters but no name words. Runs on the calling thread, never on the keystroke path.
    /// </summary>
    public List<FileHit> Where(Func<FileHit, bool> keep, int limit, CancellationToken cancellationToken = default)
    {
        FileStore current;
        FileOverlay changes;
        lock (gate)
        {
            (current, changes) = (store, overlay);
        }

        List<FileHit> hits = [];
        for (var at = 0; at < current.Count && hits.Count < limit; at++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = current.PathOf(at);
            var hit = new FileHit(path, current.Name(at), current.ParentPathOf(at), current.IsDir(at), 0);
            if (!changes.Hides(path) && keep(hit))
            {
                hits.Add(hit);
            }
        }

        foreach (var entry in changes.Entries)
        {
            var hit = new FileHit(entry.Where, entry.Name, Path.GetDirectoryName(entry.Where) ?? string.Empty, entry.IsDir, 0);
            if (hits.Count < limit && keep(hit))
            {
                hits.Add(hit);
            }
        }

        return hits;
    }

    /// <summary>The letters every matching name must contain, as a bit set: the letters and digits of each word that is not an exclusion.</summary>
    internal static ulong RequiredLetters(string query)
    {
        ulong set = 0;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word[0] == '!')
            {
                continue;
            }

            foreach (var c in word)
            {
                set |= FileStore.LetterBit(c);
            }
        }

        return set;
    }
}
