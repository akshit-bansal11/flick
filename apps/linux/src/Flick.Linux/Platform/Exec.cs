using System.ComponentModel;
using System.Diagnostics;

namespace Flick.Platform;

/// <summary>A finished child process: its exit code and what it wrote to standard output.</summary>
internal sealed record ExecResult(int ExitCode, string Output);

/// <summary>
/// Runs a command-line tool and collects its output. Never through a shell: the file and each argument go to the kernel as they are.
/// Every call has a timeout and leaves no child behind (one that overruns is killed and reaped), and a tool that is not installed
/// answers null instead of throwing. Blocking: call it from a pool thread, never the UI thread or a keystroke.
/// </summary>
internal static class Exec
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The result, or null when the tool could not be started or did not finish within <paramref name="timeout"/>. A tool that ran and failed is a result with a non-zero exit code.</summary>
    public static ExecResult? Run(string file, IReadOnlyList<string> arguments, TimeSpan? timeout = null)
    {
        var limit = timeout ?? DefaultTimeout;
        ProcessStartInfo info = new(file)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        // The output is read by program, so it must not be translated.
        info.Environment["LC_ALL"] = "C";

        Process? process;
        try
        {
            lock (Fd.Spawn)
            {
                process = Process.Start(info);
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Log.Write($"{file} could not be started: {e.Message}");
            return null;
        }

        if (process is null)
        {
            return null;
        }

        using (process)
        {
            // Both pipes are drained so a chatty tool never blocks on a full pipe; nothing is sent to it.
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(limit))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // Exited between the timeout and the kill: nothing left to stop.
                }

                process.WaitForExit();
                Log.Write($"{file} did not finish within {(int)limit.TotalSeconds} s and was stopped");
                return null;
            }

            _ = error.Wait(limit);
            return output.Wait(limit) ? new ExecResult(process.ExitCode, output.Result) : null;
        }
    }
}
