namespace Flick;

/// <summary>One path the file system reported as changed.</summary>
/// <param name="Where">The path that changed; empty for an overflow.</param>
/// <param name="Overflow">True when events were dropped, so the index must be rebuilt rather than patched.</param>
internal readonly record struct FsEvent(string Where, bool Overflow);

/// <summary>
/// Starts watching <paramref name="paths"/> and calls <paramref name="onEvents"/> with each batch, on a pool thread. Returns the running watch,
/// to dispose; null when it could not start (for example the inotify limit is reached).
/// </summary>
internal delegate IDisposable? WatchFactory(IReadOnlyList<string> paths, Action<IReadOnlyList<FsEvent>> onEvents);

/// <summary>
/// A <see cref="FileSystemWatcher"/> per root (inotify on Linux), with changes gathered for a moment and handed over in batches. It
/// watches names only (created, deleted, renamed). Disposing stops every watcher and the timer; nothing is left running.
/// </summary>
internal sealed class FsWatch : IDisposable
{
    // Changes arriving within this long of the first are one batch.
    private static readonly TimeSpan Gather = TimeSpan.FromMilliseconds(400);

    // More waiting events than this are not worth keeping: one overflow stands for them and a rescan follows.
    private const int MaxPending = 10_000;

    private readonly Lock gate = new();
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly Action<IReadOnlyList<FsEvent>> onEvents;
    private readonly Timer timer;
    private List<FsEvent> pending = [];
    private bool scheduled;
    private bool disposed;

    private FsWatch(Action<IReadOnlyList<FsEvent>> onEvents)
    {
        this.onEvents = onEvents;
        timer = new Timer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The factory the app uses: <see cref="Start"/>.</summary>
    public static WatchFactory Factory { get; } = Start;

    /// <summary>Watches each of <paramref name="paths"/> and everything below it; null when a watch could not start (a missing folder, or the inotify watch limit), in which case none is left running.</summary>
    public static IDisposable? Start(IReadOnlyList<string> paths, Action<IReadOnlyList<FsEvent>> onEvents)
    {
        var watch = new FsWatch(onEvents);
        try
        {
            foreach (var path in paths)
            {
                watch.Add(path);
            }

            return watch;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            watch.Dispose();
            return null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        FileSystemWatcher[] stopped;
        lock (gate)
        {
            disposed = true;
            pending.Clear();
            stopped = [.. watchers];
            watchers.Clear();
        }

        timer.Dispose();
        foreach (var watcher in stopped)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }

    private void Add(string path)
    {
        var watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
        };
        lock (gate)
        {
            watchers.Add(watcher);
        }

        watcher.Created += (_, e) => Push(new FsEvent(e.FullPath, false));
        watcher.Deleted += (_, e) => Push(new FsEvent(e.FullPath, false));
        watcher.Renamed += (_, e) =>
        {
            Push(new FsEvent(e.OldFullPath, false));
            Push(new FsEvent(e.FullPath, false));
        };
        watcher.Error += (_, _) => Push(new FsEvent(string.Empty, true));

        // Throws when the folder is gone or the watch limit is reached.
        watcher.EnableRaisingEvents = true;
    }

    private void Push(FsEvent change)
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            if (pending.Count >= MaxPending)
            {
                pending = [new FsEvent(string.Empty, true)];
            }
            else
            {
                pending.Add(change);
            }

            if (!scheduled)
            {
                scheduled = true;
                timer.Change(Gather, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void Flush()
    {
        List<FsEvent> batch;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            batch = pending;
            pending = [];
            scheduled = false;
        }

        try
        {
            onEvents(batch);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A handler that fails must not take the app down from a timer thread; the next batch or rescan sets the index right.
        }
    }
}
