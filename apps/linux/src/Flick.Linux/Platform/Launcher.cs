using System.ComponentModel;
using System.Diagnostics;

namespace Flick.Platform;

/// <summary>Starts programs with an argument list. No shell is involved, so nothing in a name or path is ever interpreted.</summary>
internal sealed class Launcher : IProcessLauncher
{
    /// <inheritdoc />
    public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
    {
        if (argv.Count == 0)
        {
            return "There is nothing to run";
        }

        ProcessStartInfo info = new(argv[0]) { UseShellExecute = false };
        foreach (var argument in argv.Skip(1))
        {
            info.ArgumentList.Add(argument);
        }

        if (workingDirectory is { Length: > 0 } && Directory.Exists(workingDirectory))
        {
            info.WorkingDirectory = workingDirectory;
        }

        try
        {
            // The child is not waited for; the runtime reaps it when it ends.
            Process? started;
            lock (Fd.Spawn)
            {
                started = Process.Start(info);
            }

            using var process = started;
            return process is null ? $"{Path.GetFileName(argv[0])} did not start" : null;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Log.Write($"Launch failed for {argv[0]}: {e.Message}");
            return $"{Path.GetFileName(argv[0])} could not be started";
        }
    }
}
