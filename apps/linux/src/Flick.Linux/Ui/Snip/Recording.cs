using System.Diagnostics;
using Flick.Platform;

namespace Flick.Ui.Snip;

/// <summary>
/// The recording in progress (recording.rs): one at a time, written to the capture folder while it runs. While it records, Esc is held as a
/// global key (X11; it takes Esc from every app for that time) and the tray says how to stop. The same hotkey, Esc, the tray, switching Snip
/// or the function off, quitting or a recorder error stops it and keeps the file; a notification names it. Only a Recording to AI that the
/// user stopped goes on to <see cref="Upload"/> (<see cref="RecordFlow.Uploads"/>). Any thread.
/// </summary>
/// <param name="recorder">The session's recorder; null with no display.</param>
/// <param name="holdEsc">Holds Esc globally and calls the action on each press; the result releases it. Null when Esc cannot be held.</param>
/// <param name="notify">Says something to the user (a notification).</param>
/// <param name="tray">Shows the tray's recording state: the tooltip while recording, null once it ended.</param>
internal sealed class Recording(IRecorder? recorder, Func<Action, IDisposable?> holdEsc, Action<string> notify, Action<string?> tray) : IDisposable
{
    // How long quitting waits for the encoder to finalize the file.
    private static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(10);

    private readonly Lock gate = new();
    private Active? active;
    private bool starting;

    /// <summary>Gets the function of the recording in progress: Record or Recording to AI; null when none runs.</summary>
    public SnipFn? Kind
    {
        get
        {
            lock (gate)
            {
                return active is null ? null : active.Ai ? SnipFn.AiVideo : SnipFn.Record;
            }
        }
    }

    /// <summary>Gets or sets what a Recording to AI the user stopped is handed to, once its file is saved.</summary>
    public Action<RecordedFile>? Upload { get; set; }

    /// <summary>Gets or sets what Esc tries first while recording: true when an open overlay took it, and then the recording goes on.</summary>
    public Func<bool>? EscTaken { get; set; }

    /// <summary>
    /// A new empty file <c>rec-YYYYMMDD-HHMMSS[-N].mp4</c> in <paramref name="folder"/> (created if missing), never over an older file.
    /// Throws <see cref="RecordStartException"/> when it cannot be made.
    /// </summary>
    public static string NewFile(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var (path, file) = SnipFiles.UniqueFile(folder, RecordFlow.Stem(DateTime.Now), SnipFiles.Extension("mp4"));
            file.Dispose();
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RecordStartException(RecordError.Failed("the recording file could not be created (" + e.GetType().Name + ")"));
        }
    }

    /// <summary>
    /// Starts recording <paramref name="config"/>; <paramref name="ai"/> is Recording to AI and <paramref name="hotkey"/> the key that stops
    /// it, for the tooltip. Throws when it cannot start (<see cref="RecordStartException"/> for a known reason), and then removes the unused file.
    /// </summary>
    public async Task Begin(RecordConfig config, bool ai, string hotkey, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (active is not null || starting)
            {
                throw new RecordStartException(RecordFlow.Running);
            }

            starting = true;
        }

        try
        {
            if (recorder is null)
            {
                throw new RecordStartException(RecordError.NotAvailable(Session.HotkeyNoDisplay));
            }

            IRecording running;
            try
            {
                running = await recorder.Start(config, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Remove(config.Path);
                throw;
            }

            // Off the hotkey thread: stopping releases Esc, which waits for that thread. An overlay opened while recording gets Esc first.
            IDisposable? esc;
            try
            {
                esc = holdEsc(() =>
                {
                    if (EscTaken?.Invoke() != true)
                    {
                        _ = Task.Run(() => Stop(StopCause.User));
                    }
                });
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The encoder already runs and nothing tracks it: end it before the failure goes up.
                await running.Stop().ConfigureAwait(false);
                Remove(config.Path);
                throw;
            }

            var now = new Active(running, ai, esc, Stopwatch.StartNew());
            lock (gate)
            {
                active = now;
            }

            Log.Write("Recording started");
            tray(RecordFlow.Tip(hotkey, esc is not null));

            // It may end by itself (a full disk, a closed window, a stopped share): stop and report it then.
            _ = running.Finished.ContinueWith(_ => Stop(StopCause.Ended, now), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        finally
        {
            lock (gate)
            {
                starting = false;
            }
        }
    }

    /// <summary>Stops the recording, if any, and finalizes it; completes once the file is reported (and, per the rules, handed on).</summary>
    public Task Stop(StopCause cause) => Stop(cause, null);

    /// <summary>Finalizes a running recording before the app quits; nothing is sent.</summary>
    public void Dispose()
    {
        if (!Stop(StopCause.Off).Wait(QuitWait))
        {
            Log.Write("The recording did not finish in time on quit; the file keeps every whole fragment.");
        }
    }

    // A file the recorder never wrote to is removed; one it wrote to is kept.
    private static void Remove(string path)
    {
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: 0 })
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("The unused recording file could not be removed: " + e.GetType().Name);
        }
    }

    // Stops `only` (or whatever runs, when null), so a late end of an old recording never stops a new one.
    private async Task Stop(StopCause cause, Active? only)
    {
        Active ending;
        lock (gate)
        {
            if (active is null || (only is not null && !ReferenceEquals(active, only)))
            {
                return;
            }

            ending = active;
            active = null;
        }

        ending.Esc?.Dispose();
        tray(null);
        var error = await ending.Recording.Stop().ConfigureAwait(false);

        // A recorder error means it ended by itself, whatever stopped it.
        var stopped = error is null ? cause : StopCause.Ended;
        var file = new FileInfo(ending.Recording.Path);
        if (!file.Exists)
        {
            notify(error?.Message ?? "The recording could not be finished.");
            return;
        }

        Log.Write("Recording saved" + (error is null ? string.Empty : " (" + error.Code + ")"));
        var saved = new RecordedFile(file.Name, file.FullName, file.Length, (long)ending.Clock.Elapsed.TotalMilliseconds);
        notify(RecordFlow.Saved(saved.Name, file.DirectoryName ?? string.Empty, error?.Message));
        if (RecordFlow.Uploads(stopped, ending.Ai))
        {
            Upload?.Invoke(saved);
        }
    }

    private sealed record Active(IRecording Recording, bool Ai, IDisposable? Esc, Stopwatch Clock);
}
