namespace Flick;

/// <summary>
/// The live model index and the file it is cached in (<c>models.json</c>). The file is read once; a replacement swaps the whole index, so a
/// reader never sees half of one, then writes the file. A file that cannot be written leaves the index in memory only.
/// </summary>
/// <param name="read">Reads the cache file's text; null when there is none.</param>
/// <param name="write">Writes the cache file's text; may throw <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</param>
internal sealed class ModelStore(Func<string?> read, Action<string> write)
{
    private readonly Lock gate = new();
    private ModelIndex current = ModelIndex.FromJson(read() ?? string.Empty);

    /// <summary>The index now.</summary>
    public ModelIndex Current => Volatile.Read(ref current);

    /// <summary>Replaces one provider's records, stamps the fetch time and saves the file. Returns false when only the file could not be saved.</summary>
    public bool Replace(string provider, IReadOnlyList<ModelRecord> records, string fetched)
    {
        lock (gate)
        {
            var next = current.With(provider, records, fetched);
            Volatile.Write(ref current, next);
            try
            {
                write(next.ToJson());
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
