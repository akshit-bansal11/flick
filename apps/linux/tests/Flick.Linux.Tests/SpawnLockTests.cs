namespace Flick;

/// <summary>
/// Every child process the app starts takes <c>Fd.Spawn</c>, so the portal's screen-capture fd, inheritable for one start while a
/// Wayland recording begins, can leak into no other child. A source scan: a <c>Process.Start</c> with no <c>lock (Fd.Spawn)</c> on one
/// of the four lines above it fails.
/// </summary>
public class SpawnLockTests
{
    [Fact]
    public void EveryProcessStartHoldsTheSpawnLock()
    {
        var src = Path.Combine(Root(), "apps", "linux", "src");
        var starts = 0;
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("Process.Start(", StringComparison.Ordinal) || lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                starts++;
                var above = lines[Math.Max(0, i - 4)..i];
                Assert.True(above.Any(line => line.Contains("lock (Fd.Spawn)", StringComparison.Ordinal)), $"{Path.GetFileName(file)}:{i + 1} starts a process outside lock (Fd.Spawn)");
            }
        }

        Assert.True(starts >= 7, "the scan found too few process starts; did the source move?");
    }

    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "apps", "linux", "Flick.Linux.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found above " + AppContext.BaseDirectory);
    }
}
