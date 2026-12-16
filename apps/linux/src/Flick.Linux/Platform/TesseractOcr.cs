using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Flick.Platform;

/// <summary>What one run of a tool over standard input gave: its output, or why there is none.</summary>
/// <param name="Output">Standard output, cut at the size cap; empty on failure.</param>
/// <param name="Error">Null on success; else <c>missing</c>, <c>timeout</c> or <c>failed</c>.</param>
internal sealed record ToolRun(string Output, string? Error);

/// <summary>
/// Copy text through <c>tesseract</c>, a run-time tool the user installs; nothing is bundled. The PNG goes to <c>tesseract stdin stdout</c>
/// over a pipe, never through a shell or a file; the tool is found by searching <c>PATH</c> (never a user-typed path), has 10 seconds,
/// and its output is capped. The text stays on this computer.
/// </summary>
internal static class TesseractOcr
{
    private const string Tool = "tesseract";

    // A screen of text is a few kilobytes; anything past this is cut.
    private const int MaxOutput = 1 << 20;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly Lazy<string?> Located = new(() => Find(Environment.GetEnvironmentVariable("PATH")));
    private static readonly Lazy<string?> Langs = new(ReadLanguages);

    /// <summary>Whether <c>tesseract</c> is on <c>PATH</c>; looked up once a run.</summary>
    public static bool Installed => Located.Value is not null;

    /// <summary>The text in <paramref name="png"/>, cleaned (<see cref="TextOcr.Clean"/>), or why it could not be read.</summary>
    public static async Task<(string Text, SnipError? Error)> Read(byte[] png, CancellationToken cancellationToken)
    {
        if (Located.Value is not { } tool)
        {
            return (string.Empty, SnipError.NotAvailable(TextOcr.Missing));
        }

        List<string> arguments = ["stdin", "stdout"];
        if (Langs.Value is { } languages)
        {
            arguments.AddRange(["-l", languages]);
        }

        var run = await Run(tool, arguments, png, Limit, cancellationToken).ConfigureAwait(false);
        return run.Error switch
        {
            null => TextOcr.Clean(run.Output) is { Length: > 0 } text ? (text, null) : (string.Empty, SnipError.NoText),
            "missing" => (string.Empty, SnipError.NotAvailable(TextOcr.Missing)),
            "timeout" => (string.Empty, SnipError.Ocr("tesseract took longer than 10 seconds")),
            _ => (string.Empty, SnipError.Ocr("tesseract failed")),
        };
    }

    /// <summary>The first executable file named <c>tesseract</c> in the folders of <paramref name="path"/>, or null.</summary>
    internal static string? Find(string? path)
    {
        foreach (var dir in (path ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, Tool);
            try
            {
                if (Path.IsPathRooted(dir) && File.Exists(candidate) && (File.GetUnixFileMode(candidate) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0)
                {
                    return candidate;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // An unreadable folder on PATH: look in the next.
            }
        }

        return null;
    }

    /// <summary>
    /// Runs <paramref name="file"/> with <paramref name="arguments"/> (no shell), writes <paramref name="input"/> to its standard input and
    /// reads at most 1 MB of its standard output. A tool that overruns <paramref name="limit"/> is killed and reaped; none is left behind.
    /// </summary>
    internal static async Task<ToolRun> Run(string file, IReadOnlyList<string> arguments, byte[] input, TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        Process? process;
        try
        {
            lock (Fd.Spawn)
            {
                process = Process.Start(start);
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return new ToolRun(string.Empty, "missing");
        }

        if (process is null)
        {
            return new ToolRun(string.Empty, "missing");
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(limit);
            try
            {
                // Read while writing, so a tool that answers before it has read everything never blocks on a full pipe.
                var output = ReadCapped(process.StandardOutput.BaseStream, timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.StandardInput.BaseStream.WriteAsync(input, timeout.Token).ConfigureAwait(false);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // The tool closed its input early; its exit code says how it went.
                }

                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                var text = await output.ConfigureAwait(false);
                _ = await errors.ConfigureAwait(false);
                return process.ExitCode == 0 ? new ToolRun(text, null) : new ToolRun(string.Empty, "failed");
            }
            catch (OperationCanceledException)
            {
                Stop(process);
                cancellationToken.ThrowIfCancellationRequested();
                return new ToolRun(string.Empty, "timeout");
            }
        }
    }

    private static async Task<string> ReadCapped(Stream stream, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            kept.Write(buffer, 0, (int)Math.Min(read, Math.Max(0, MaxOutput - kept.Length)));
        }

        return Encoding.UTF8.GetString(kept.GetBuffer(), 0, (int)kept.Length);
    }

    private static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        catch (InvalidOperationException)
        {
            // Exited between the timeout and the kill: nothing left to stop.
        }
    }

    // The installed languages, English first, for -l; null when the tool lists none.
    private static string? ReadLanguages() =>
        Located.Value is { } tool && Exec.Run(tool, ["--list-langs"]) is { ExitCode: 0 } listed ? TextOcr.LanguageArgument(TextOcr.Languages(listed.Output)) : null;
}
