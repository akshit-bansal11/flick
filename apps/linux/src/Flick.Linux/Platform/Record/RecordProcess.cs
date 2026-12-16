using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Flick.Native;

namespace Flick.Platform;

/// <summary>How an encoder is asked to finish its file.</summary>
internal enum RecordStop
{
    /// <summary>Write <c>q</c> to its standard input (ffmpeg), then SIGINT after 5 s.</summary>
    Quit,

    /// <summary>SIGINT at once (<c>gst-launch-1.0 -e</c> turns it into end-of-stream).</summary>
    Interrupt,
}

/// <summary>
/// One encoder process writing a recording. Started with an argument list, never through a shell. Its last stderr line is kept for the error.
/// A watchdog sends it SIGINT if this app dies first, so it finalizes instead of recording forever: a fixed <c>sh</c> loop (the script is a
/// constant; the two process ids are passed as its arguments) that polls both ids every second. The encoder never reads a pipe whose EOF
/// would tell it, since neither ffmpeg nor gst-launch exits when its stdin closes.
/// </summary>
internal sealed class RecordProcess : IRecording
{
    // $1 is this app, $2 the encoder. Ends when either is gone; sends SIGINT only when this app went first.
    private const string WatchdogScript = "while kill -0 \"$1\" 2>/dev/null; do kill -0 \"$2\" 2>/dev/null || exit 0; sleep 1; done; kill -INT \"$2\" 2>/dev/null";

    private const int SigInt = 2;

    private static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(5);

    // ponytail: after SIGINT an encoder gets 10 s to write its last fragment; past that it is hung and is killed (whole fragments stay playable).
    private static readonly TimeSpan InterruptWait = TimeSpan.FromSeconds(10);

    private readonly Process process;
    private readonly RecordStop stop;
    private readonly IDisposable? keepAlive;
    private readonly Lock gate = new();
    private string? lastError;
    private volatile bool stopRequested;

    private RecordProcess(Process process, string path, RecordStop stop, IDisposable? keepAlive)
    {
        this.process = process;
        this.stop = stop;
        this.keepAlive = keepAlive;
        Path = path;
        Id = process.Id;
    }

    /// <inheritdoc />
    public string Path { get; }

    /// <inheritdoc />
    public Task<RecordError?> Finished { get; private set; } = Task.FromResult<RecordError?>(null);

    /// <summary>The encoder's process id.</summary>
    public int Id { get; }

    /// <summary>
    /// Starts <paramref name="file"/> with <paramref name="arguments"/> writing <paramref name="path"/>. <paramref name="keepAlive"/> (a portal
    /// session) is disposed once the encoder exits. The watchdog is not started here: call <see cref="Guard"/> once no descriptor is being
    /// handed over (the watchdog would inherit it). Throws <see cref="RecordStartException"/> when the tool cannot be started.
    /// </summary>
    public static RecordProcess Start(string file, IReadOnlyList<string> arguments, string path, RecordStop stop, IDisposable? keepAlive = null)
    {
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

        // Errors are read by program, so they must not be translated.
        info.Environment["LC_ALL"] = "C";
        Process process;
        try
        {
            // Reentrant: GstRecorder already holds it around the fd hand-over.
            lock (Fd.Spawn)
            {
                process = Process.Start(info) ?? throw new InvalidOperationException(file + " did not start");
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            keepAlive?.Dispose();
            Log.Write($"{file} could not be started: {e.Message}");
            throw new RecordStartException(RecordError.NotAvailable("Install " + file + " to record the screen."));
        }

        var recording = new RecordProcess(process, path, stop, keepAlive);
        process.ErrorDataReceived += (_, e) => recording.Remember(e.Data);
        process.OutputDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        recording.Finished = recording.Watch();
        return recording;
    }

    /// <summary>Starts the watchdog that interrupts the encoder when <paramref name="parentPid"/> (this app by default; a stand-in in tests) dies.</summary>
    public RecordProcess Guard(int? parentPid = null)
    {
        StartWatchdog(parentPid ?? Environment.ProcessId, Id);
        return this;
    }

    /// <inheritdoc />
    public async Task<RecordError?> Stop()
    {
        stopRequested = true;
        if (Finished.IsCompleted)
        {
            return await Finished.ConfigureAwait(false);
        }

        if (stop == RecordStop.Quit)
        {
            try
            {
                await process.StandardInput.WriteAsync('q').ConfigureAwait(false);
                await process.StandardInput.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // The encoder is already gone; Finished has the result.
            }

            if (await Ended(QuitWait).ConfigureAwait(false))
            {
                return await Finished.ConfigureAwait(false);
            }
        }

        if (!Finished.IsCompleted)
        {
            _ = Libc.Kill(Id, SigInt);
        }

        if (!await Ended(InterruptWait).ConfigureAwait(false))
        {
            Log.Write("The recording encoder did not finish after SIGINT and was stopped");
            try
            {
                process.Kill();
            }
            catch (InvalidOperationException)
            {
                // Exited just now.
            }
        }

        return await Finished.ConfigureAwait(false);
    }

    private static void StartWatchdog(int parent, int child)
    {
        ProcessStartInfo info = new("sh") { UseShellExecute = false, CreateNoWindow = true };
        string[] arguments = ["-c", WatchdogScript, "flick-record-watchdog", parent.ToString(CultureInfo.InvariantCulture), child.ToString(CultureInfo.InvariantCulture)];
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        try
        {
            // Not awaited: it ends by itself within a second of the encoder, and .NET reaps it.
            lock (Fd.Spawn)
            {
                Process.Start(info)?.Dispose();
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            Log.Write($"The recording watchdog could not be started: {e.Message}");
        }
    }

    private void Remember(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            lock (gate)
            {
                lastError = line.Trim();
            }
        }
    }

    private async Task<bool> Ended(TimeSpan limit)
    {
        try
        {
            await Finished.WaitAsync(limit).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task<RecordError?> Watch()
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            string? last;
            lock (gate)
            {
                last = lastError;
            }

            var error = RecordError.FromExit(process.ExitCode, last, stopRequested);
            if (error is not null)
            {
                Log.Write($"The recording ended: {error.Code}");
            }

            return error;
        }
        finally
        {
            keepAlive?.Dispose();
            process.Dispose();
        }
    }
}
