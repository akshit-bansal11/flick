namespace Flick;

/// <summary>A change the file watcher saw since the last full scan.</summary>
internal abstract record FileChange
{
    /// <summary>A file or folder that now exists.</summary>
    public sealed record Upsert(string Where, bool IsDir) : FileChange;

    /// <summary>A path that is gone, with everything below it.</summary>
    public sealed record Remove(string Where) : FileChange;
}

/// <summary>One entry the overlay adds.</summary>
/// <param name="Where">Full path.</param>
/// <param name="Name">File name.</param>
/// <param name="IsDir">Whether it is a folder.</param>
internal sealed record OverlayEntry(string Where, string Name, bool IsDir);

/// <summary>
/// Changes layered over a store until the next scan folds them in. Added entries are always visible; removing hides the store's copy of
/// a path and of everything below it. Immutable: <see cref="Apply"/> returns the next overlay.
/// </summary>
internal sealed class FileOverlay
{
    private readonly Dictionary<string, OverlayEntry> added;
    private readonly HashSet<string> removed;

    /// <summary>An overlay with no changes.</summary>
    public FileOverlay()
        : this(new Dictionary<string, OverlayEntry>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal))
    {
    }

    private FileOverlay(Dictionary<string, OverlayEntry> added, HashSet<string> removed)
    {
        this.added = added;
        this.removed = removed;
        Entries = [.. added.Values.OrderBy(e => e.Where, StringComparer.Ordinal)];
        Names = new MatchIndex([.. Entries.Select(e => e.Name)]);
    }

    /// <summary>The added entries, in path order.</summary>
    public IReadOnlyList<OverlayEntry> Entries { get; }

    /// <summary>The names of <see cref="Entries"/>, prepared for the matcher.</summary>
    public MatchIndex Names { get; }

    /// <summary>Number of removed paths.</summary>
    public int RemovedCount => removed.Count;

    /// <summary>Number of changes held.</summary>
    public int Count => added.Count + removed.Count;

    /// <summary>This overlay with <paramref name="changes"/> applied, in order.</summary>
    public FileOverlay Apply(IEnumerable<FileChange> changes)
    {
        var nextAdded = new Dictionary<string, OverlayEntry>(added, StringComparer.Ordinal);
        var nextRemoved = new HashSet<string>(removed, StringComparer.Ordinal);
        foreach (var change in changes)
        {
            switch (change)
            {
                case FileChange.Upsert upsert:
                    nextAdded[upsert.Where] = new OverlayEntry(upsert.Where, Path.GetFileName(upsert.Where), upsert.IsDir);
                    nextRemoved.Add(upsert.Where);
                    break;
                case FileChange.Remove remove:
                    foreach (var key in nextAdded.Keys.Where(k => k == remove.Where || k.StartsWith(remove.Where + "/", StringComparison.Ordinal)).ToList())
                    {
                        nextAdded.Remove(key);
                    }

                    nextRemoved.Add(remove.Where);
                    break;
                default:
                    break;
            }
        }

        return new FileOverlay(nextAdded, nextRemoved);
    }

    /// <summary>Whether <paramref name="path"/>, or a folder above it, was removed.</summary>
    public bool Hides(string path)
    {
        if (removed.Count == 0)
        {
            return false;
        }

        var current = path;
        while (current.Length > 1)
        {
            if (removed.Contains(current))
            {
                return true;
            }

            var slash = current.LastIndexOf('/');
            if (slash <= 0)
            {
                break;
            }

            current = current[..slash];
        }

        return false;
    }
}
