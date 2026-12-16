using System.Diagnostics;

namespace Flick.Platform;

/// <summary>Whether the desktop animates: GNOME's <c>enable-animations</c>. The bar's reveal is skipped when it says no, as the CSS does under reduced motion.</summary>
internal static class Motion
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(1);
    private static readonly string[] Arguments = ["get", "org.gnome.desktop.interface", "enable-animations"];

    /// <summary>The setting reader's answer (<c>true</c> or <c>false</c>) as a flag; anything else, or no answer, animates.</summary>
    public static bool EnabledFrom(string? answer) => answer?.Trim() != "false";

    /// <summary>Reads the desktop's setting once. Animating when it cannot be read (not GNOME, no gsettings).</summary>
    public static bool ReadEnabled()
    {
        try
        {
            var start = new ProcessStartInfo("gsettings") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var argument in Arguments)
            {
                start.ArgumentList.Add(argument);
            }

            Process? started;
            lock (Fd.Spawn)
            {
                started = Process.Start(start);
            }

            using var process = started;
            if (process is null)
            {
                return true;
            }

            var answer = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(Deadline))
            {
                process.Kill();
                return true;
            }

            return EnabledFrom(process.ExitCode == 0 ? answer.GetAwaiter().GetResult() : null);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return true;
        }
    }
}
