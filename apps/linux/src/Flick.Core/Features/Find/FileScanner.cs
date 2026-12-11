using System.IO.Enumeration;

namespace Flick;

/// <summary>Walks the roots into a <see cref="FileStore"/>.</summary>
internal static class FileScanner
{
    // The enumeration lists the entries of one folder; the transform reads what it needs from the directory entry, so no file is
    // opened or stat-ed on its own.
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    /// <summary>
    /// Scans <paramref name="roots"/>, leaving out hidden names (a dot first) and every folder <paramref name="skip"/> excludes with its
    /// subtree. A link is listed as a file and not followed, so a loop cannot trap the walk. <paramref name="isCancelled"/> is asked every few
    /// hundred entries; a cancelled scan returns null. Stops at <see cref="FileStoreBuilder.MaxFiles"/> entries.
    /// </summary>
    public static FileStore? Scan(IReadOnlyList<FileRoot> roots, SkipMatcher skip, Func<bool> isCancelled)
    {
        FileStoreBuilder builder = new();
        foreach (var root in roots)
        {
            if (isCancelled())
            {
                return null;
            }

            var top = builder.Push(root.Path, FileStore.NoParent, true);
            if (top < 0)
            {
                break;
            }

            // The folders still to list, each with its path and its index in the store.
            Stack<(string Folder, int At)> pending = new();
            pending.Push((root.Path, top));
            while (pending.Count > 0)
            {
                var (folder, parent) = pending.Pop();
                foreach (var (name, isDir) in Children(folder))
                {
                    if (builder.Count % 256 == 0 && isCancelled())
                    {
                        return null;
                    }

                    var full = folder + "/" + name;
                    if (name.StartsWith('.') || (isDir && skip.ExcludesDir(full)))
                    {
                        continue;
                    }

                    var at = builder.Push(name, parent, isDir);
                    if (at < 0)
                    {
                        return builder.Finish(roots);
                    }

                    if (isDir)
                    {
                        pending.Push((full, at));
                    }
                }
            }
        }

        return builder.Finish(roots);
    }

    // The entries of one folder: name and whether it is a real folder (a link to one is not). Empty when it cannot be read.
    private static List<(string Name, bool IsDir)> Children(string folder)
    {
        try
        {
            return [.. new FileSystemEnumerable<(string Name, bool IsDir)>(
                folder,
                (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.IsDirectory && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint)),
                Options)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
