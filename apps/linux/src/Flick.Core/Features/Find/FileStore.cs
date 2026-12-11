namespace Flick;

/// <summary>Collects entries during a scan. A folder is pushed before what it holds.</summary>
internal sealed class FileStoreBuilder
{
    /// <summary>Most entries a store holds, so a scan of a huge tree cannot use all memory.</summary>
    public const int MaxFiles = 1_000_000;

    private readonly List<string> names = [];
    private readonly List<int> parents = [];
    private readonly List<bool> isDir = [];

    /// <summary>Entries so far.</summary>
    public int Count => names.Count;

    /// <summary>Appends an entry and returns its index; -1 once the store is full.</summary>
    public int Push(string name, int parent, bool directory)
    {
        if (names.Count >= MaxFiles)
        {
            return -1;
        }

        names.Add(name);
        parents.Add(parent);
        isDir.Add(directory);
        return names.Count - 1;
    }

    /// <summary>The store of what was pushed.</summary>
    public FileStore Finish(IReadOnlyList<FileRoot> roots) => new(roots, [.. names], [.. parents], [.. isDir]);
}

/// <summary>
/// An immutable set of indexed files and folders as parallel arrays, plus what Find needs to match fast: the names converted once for
/// the matcher, in chunks, and one 64-bit letter set per name that rules most names out with one AND.
/// </summary>
internal sealed class FileStore
{
    /// <summary>Names per matcher chunk; a query matches the chunks on every core.</summary>
    public const int ChunkSize = 16 * 1024;

    /// <summary>Parent index of a root.</summary>
    public const int NoParent = -1;

    private readonly string[] names;
    private readonly int[] parents;
    private readonly bool[] isDir;
    private readonly ulong[] letters;
    private readonly MatchIndex[] chunks;

    /// <summary>A store of these parallel arrays. A root's name is its own path.</summary>
    public FileStore(IReadOnlyList<FileRoot> roots, string[] names, int[] parents, bool[] isDir)
    {
        Roots = roots;
        this.names = names;
        this.parents = parents;
        this.isDir = isDir;
        letters = new ulong[names.Length];
        chunks = new MatchIndex[(names.Length + ChunkSize - 1) / ChunkSize];
        Parallel.For(0, chunks.Length, chunk =>
        {
            var start = chunk * ChunkSize;
            var length = Math.Min(ChunkSize, names.Length - start);
            chunks[chunk] = new MatchIndex(new ArraySegment<string>(names, start, length));
            for (var i = start; i < start + length; i++)
            {
                letters[i] = LetterSet(names[i]);
            }
        });
    }

    /// <summary>An empty store.</summary>
    public static FileStore Empty { get; } = new([], [], [], []);

    /// <summary>The scan roots.</summary>
    public IReadOnlyList<FileRoot> Roots { get; }

    /// <summary>Number of entries.</summary>
    public int Count => names.Length;

    /// <summary>Number of matcher chunks.</summary>
    public int ChunkCount => chunks.Length;

    /// <summary>The name of entry <paramref name="index"/>.</summary>
    public string Name(int index) => names[index];

    /// <summary>Whether entry <paramref name="index"/> is a folder.</summary>
    public bool IsDir(int index) => isDir[index];

    /// <summary>The letter set of entry <paramref name="index"/>.</summary>
    public ulong Letters(int index) => letters[index];

    /// <summary>The matcher's view of chunk <paramref name="chunk"/>: the names from <c>chunk * ChunkSize</c> on.</summary>
    public MatchIndex Chunk(int chunk) => chunks[chunk];

    /// <summary>The index of the parent of entry <paramref name="index"/>; null for a root.</summary>
    public int? Parent(int index) => parents[index] == NoParent ? null : parents[index];

    /// <summary>The full path of entry <paramref name="index"/>, from its parents.</summary>
    public string PathOf(int index)
    {
        List<string> chain = [];
        int? current = index;
        while (current is { } at && chain.Count < 4096)
        {
            chain.Add(names[at]);
            current = Parent(at);
        }

        chain.Reverse();
        return string.Join('/', chain);
    }

    /// <summary>The path of the folder holding entry <paramref name="index"/>.</summary>
    public string ParentPathOf(int index) => Parent(index) is { } parent ? PathOf(parent) : Path.GetDirectoryName(names[index]) ?? string.Empty;

    /// <summary>The letters and digits of <paramref name="name"/> as bits (a to z, 0 to 9, ignoring case). A name with a non-ASCII character gets every bit, because case folding can make it match any letter.</summary>
    public static ulong LetterSet(string name)
    {
        ulong set = 0;
        foreach (var c in name)
        {
            if (c > 127)
            {
                return ulong.MaxValue;
            }

            set |= LetterBit(c);
        }

        return set;
    }

    /// <summary>The bit of one character in a letter set; 0 for anything but an ASCII letter or digit.</summary>
    public static ulong LetterBit(int c) => c switch
    {
        >= 'a' and <= 'z' => 1UL << (c - 'a'),
        >= 'A' and <= 'Z' => 1UL << (c - 'A'),
        >= '0' and <= '9' => 1UL << (26 + c - '0'),
        _ => 0,
    };
}
