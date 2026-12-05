namespace Flick;

/// <summary>A folder under the system temp path, short enough for a Unix socket path, removed on dispose.</summary>
internal sealed class TempFolder : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory("flk").FullName;

    /// <summary>A path inside the folder.</summary>
    public string File(string name) => Path.Combine(path, name);

    /// <summary>Deletes the folder and what is in it.</summary>
    public void Dispose() => Directory.Delete(path, recursive: true);
}
