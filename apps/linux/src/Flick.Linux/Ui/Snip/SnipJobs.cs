using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// Runs Snip's functions: captures the screen (X11 directly, Wayland through the portal), shows the overlay (or, for the whole screen,
/// acts at once and says so in a notification) and does its jobs. Copy text reads the area with tesseract and copies it; Screenshot saves
/// the area to the capture folder and copies it; Copy colour copies a pixel's colour; Record records the area to the capture folder until
/// it is stopped (<see cref="Recording"/>). Pixels live in memory; only screenshots and recordings are written, to the capture folder. One
/// snip at a time.
/// </summary>
/// <param name="bar">The bar: whether Snip runs, its options, and where a failure is said when no notification can be shown.</param>
/// <param name="look">The current look, for each new overlay.</param>
/// <param name="toast">Shows a desktop notification with this text; false when no notification server took it. Any thread.</param>
/// <param name="trayTip">Shows the tray's recording state (<see cref="Tray.Recording"/>). Any thread.</param>
internal sealed class SnipJobs(BarController bar, Func<Look> look, Func<string, bool> toast, Action<string?> trayTip) : IDisposable
{
    // A Commands row hides the bar first; waiting this long keeps the bar out of the capture.
    private static readonly TimeSpan BarGone = TimeSpan.FromMilliseconds(180);

    // Time for the hidden overlay to leave the screen before the first frame is recorded.
    private static readonly TimeSpan HideSettle = TimeSpan.FromMilliseconds(120);

    private readonly ISnipCapture capture = Session.Current == SessionKind.Wayland ? new PortalScreenshot() : new X11Capture();
    private readonly Recording recording = new(Recorders.Current, HoldEsc, message => Say(bar, toast, message), trayTip);
    private CancellationTokenSource? work;
    private Overlay? overlay;
    private VideoCard? video;

    /// <summary>Starts <paramref name="fn"/> from a hotkey or <c>flick --snip</c>; ignored while a snip is open. Any thread.</summary>
    public void Start(SnipFn fn) => Start(fn, TimeSpan.Zero);

    /// <summary>Starts <paramref name="fn"/> from a Commands row, after the bar has hidden. Any thread.</summary>
    public void StartFromBar(SnipFn fn) => Start(fn, BarGone);

    /// <summary>The tray's Stop recording. Any thread.</summary>
    public void StopRecording() => _ = recording.Stop(StopCause.User);

    /// <summary>Stops the recording, keeping the file, once Snip or its function is switched off. Any thread.</summary>
    public void SyncRecording()
    {
        if (recording.Kind is { } kind && (!bar.SnipOn || !bar.SnipOptions.Enabled(kind)))
        {
            _ = recording.Stop(StopCause.Off);
        }
    }

    /// <summary>Cancels the open snip and finalizes a running recording.</summary>
    public void Dispose()
    {
        work?.Cancel();
        work?.Dispose();
        recording.Dispose();
    }

    // Says `message` in a notification, else in the bar.
    private static void Say(BarController bar, Func<string, bool> toast, string message)
    {
        if (!toast(message))
        {
            Dispatcher.UIThread.Post(() => bar.Notify(message));
        }
    }

    // Esc as a global key while recording (X11 only); null when it cannot be held, and then the hotkey and the tray still stop.
    private static HotkeyService? HoldEsc(Action stop)
    {
        if (!Session.Hotkey(Session.Current).IsAvailable)
        {
            return null;
        }

        var held = HotkeyService.Start(new Chord(Modifiers.None, "ESCAPE"), stop, out var error);
        if (held is null)
        {
            Log.Write("Esc is not held while recording: " + error);
        }

        return held;
    }

    // A job's outcome, and the text to put on the clipboard first (Copy text and Copy colour), if any.
    private async Task<(SnipEvent Event, string? Copy)> Job(SnipJob job, SnipShot shot, SnipOptions options, CancellationToken token)
    {
        if (job.Fn == SnipFn.Colour)
        {
            return job.Point is { } point && shot.ColourAt(point) is { } colour
                ? (new SnipEvent.Done(job.Id, new SnipResult.Colour(colour.Hex, colour.Text(job.ColourFormat))), colour.Text(job.ColourFormat))
                : (new SnipEvent.Fail(SnipError.NoSelection, job.Id), null);
        }

        if (job.Rect is not { } rect || SnipGeometry.SelectionToPixels(rect, shot.Scale, shot.Width, shot.Height) is not { } px)
        {
            return (new SnipEvent.Fail(SnipError.NoSelection, job.Id), null);
        }

        var crop = shot.Crop(px);
        var png = SnipPng.Encode(crop, px.W, px.H);
        if (job.Fn is SnipFn.AiText or SnipFn.AiShot)
        {
            return (await Ask(job, shot, px, crop, png, options, token).ConfigureAwait(false), null);
        }

        if (job.Fn == SnipFn.Text)
        {
            var (text, error) = await TesseractOcr.Read(png, token).ConfigureAwait(false);
            return error is null ? (new SnipEvent.Done(job.Id, new SnipResult.Text(TextOcr.Lines(text))), text) : (new SnipEvent.Fail(error, job.Id), null);
        }

        string path;
        try
        {
            var format = SnipFiles.Writable(options.ShotFormat);
            path = Save(UserDirs.CaptureFolder(options), format, format == "png" ? png : SnipFiles.Encode(format, crop, px.W, px.H));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (new SnipEvent.Fail(SnipError.Save(e.Message), job.Id), null);
        }

        // The clipboard always gets the image itself, as PNG. A missing xclip or wl-copy leaves the file saved and says so.
        var clipboard = await ImageClipboard.Copy(png, Session.Current, token).ConfigureAwait(false);
        return (new SnipEvent.Done(job.Id, new SnipResult.Shot(path, clipboard)), null);
    }

    // Text to AI and Screenshot to AI: the checks run on this computer first, so text that looks like a secret is never sent; then the
    // request goes to the function's model and the answer comes back with the original for the card.
    private async Task<SnipEvent> Ask(SnipJob job, SnipShot shot, SnipPixelRect px, byte[] crop, byte[] png, SnipOptions options, CancellationToken token)
    {
        SnipEvent Fail(SnipError error) => new SnipEvent.Fail(error, job.Id);
        var prompt = options.Prompt(job.Fn);
        if (job.Fn == SnipFn.AiText)
        {
            var (text, error) = await TesseractOcr.Read(png, token).ConfigureAwait(false);
            if (error is not null)
            {
                return Fail(error);
            }

            if (SnipAi.CheckText(text, out var clean) is { } stop)
            {
                return Fail(stop);
            }

            return await Send(job, ModelRole.SnipText, SnipAi.Request(prompt, clean), new SnipAiResult(clean, null, string.Empty, string.Empty, string.Empty, true), token)
                .ConfigureAwait(false);
        }

        if (!job.Force && SnipPixels.IsMostlyBlack(shot.Sample(px)))
        {
            return Fail(SnipError.ProtectedVideo);
        }

        // No text is nothing to hide; a missing or failing tesseract leaves the image unchecked, which Send anyway gets past.
        var (read, readError) = await TesseractOcr.Read(png, token).ConfigureAwait(false);
        var checkedText = readError is null || readError.Code == SnipError.NoText.Code ? read : null;
        if (SnipAi.ImageGate(job.Force, checkedText) is { } blocked)
        {
            return Fail(blocked);
        }

        var (small, w, h) = SnipPng.FitLongEdge(crop, px.W, px.H, SnipAi.ThumbEdge);
        var seed = new SnipAiResult(string.Empty, SnipPng.Encode(small, w, h), string.Empty, string.Empty, string.Empty, true);
        return await Send(job, ModelRole.SnipImage, SnipAi.Request(prompt, null, new PngImage(Convert.ToBase64String(png))), seed, token).ConfigureAwait(false);
    }

    private async Task<SnipEvent> Send(SnipJob job, ModelRole role, ChatRequest request, SnipAiResult seed, CancellationToken token)
    {
        var (answer, error) = await Answer(role, request, seed, token).ConfigureAwait(false);
        return answer is not null ? new SnipEvent.Done(job.Id, new SnipResult.Ai(answer)) : new SnipEvent.Fail(error ?? SnipError.Unknown, job.Id);
    }

    // The model's answer to `request` on `role`, built on `seed`, or why there is none.
    private async Task<(SnipAiResult? Answer, SnipError? Error)> Answer(ModelRole role, ChatRequest request, SnipAiResult seed, CancellationToken token)
    {
        var events = new List<HubEvent>();
        var (refused, auto) = await bar.AskSnip(role, request, events.Add, token).ConfigureAwait(false);
        if (refused is not null)
        {
            return (null, refused);
        }

        var error = SnipAi.Collect(events, seed with { Auto = auto }, out var answer);
        return (answer, error);
    }

    // Recording to AI, once the user stopped the recording: its card shows the file being read, then sent, then the answer. Nothing is
    // sent when Snip or Recording to AI was switched off, checked again right before the request; closing the card cancels it. The file
    // stays saved either way.
    private void SendVideo(RecordedFile file) => Dispatcher.UIThread.Post(() =>
    {
        if (!SnipAi.VideoAllowed(bar.SnipOn, bar.SnipOptions))
        {
            Log.Write("Recording to AI skipped: the function is off.");
            return;
        }

        video?.Close();
        var cancel = new CancellationTokenSource();
        var card = new VideoCard(look(), ActVideo);
        card.Closed += (_, _) =>
        {
            cancel.Cancel();
            cancel.Dispose();
            video = video == card ? null : video;
        };
        video = card;
        card.Dispatch(new SnipEvent.Video(file, VideoStage.Reading));
        card.Show();
        var token = cancel.Token;
        _ = Task.Run(
            async () =>
            {
                try
                {
                    var (data, error) = SnipAi.ReadVideo(file.Path);
                    SnipAiResult? answer = null;
                    if (data is not null)
                    {
                        Dispatcher.UIThread.Post(() => card.Dispatch(new SnipEvent.Video(file, VideoStage.Sending)));
                        var options = bar.SnipOptions;
                        if (token.IsCancellationRequested || !SnipAi.VideoAllowed(bar.SnipOn, options))
                        {
                            Dispatcher.UIThread.Post(() => card.Close());
                            return;
                        }

                        var request = SnipAi.Request(options.Prompt(SnipFn.AiVideo), null, video: new VideoClip(data));
                        var seed = new SnipAiResult(string.Empty, null, string.Empty, string.Empty, string.Empty, true);
                        (answer, error) = await Answer(ModelRole.SnipVideo, request, seed, token).ConfigureAwait(false);
                    }

                    // Closed by the user: nothing more to show.
                    if (error?.Code == SnipError.Cancelled.Code)
                    {
                        return;
                    }

                    Dispatcher.UIThread.Post(() => card.Dispatch(new SnipEvent.VideoDone(file, answer, error)));
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // The type only.
                    Log.Write("A recording to AI failed: " + e.GetType().Name);
                    Dispatcher.UIThread.Post(() => card.Dispatch(new SnipEvent.VideoDone(file, null, SnipError.Unknown)));
                }
            },
            CancellationToken.None);
    });

    // Writes a screenshot as shot-YYYYMMDD-HHMMSS[-N].<ext>, never over an older file; a write that fails leaves no partial file.
    private static string Save(string folder, string format, byte[] bytes)
    {
        Directory.CreateDirectory(folder);
        var (path, file) = SnipFiles.UniqueFile(folder, "shot-" + SnipFiles.Stamp(DateTime.Now), SnipFiles.Extension(format));
        try
        {
            using (file)
            {
                file.Write(bytes);
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
            {
                Log.Write("A partial screenshot could not be removed: " + gone.GetType().Name);
            }

            throw;
        }
    }

    private static async Task<bool> CopyText(TopLevel shown, string text)
    {
        if (shown.Clipboard is not { } clipboard)
        {
            return false;
        }

        try
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write("A snip copy failed: " + e.GetType().Name);
            return false;
        }
    }

    private void Start(SnipFn fn, TimeSpan delay) => Dispatcher.UIThread.Post(() =>
    {
        var records = fn is SnipFn.Record or SnipFn.AiVideo;
        if (records)
        {
            // The same key stops a recording; a second press while the overlay chooses an area does nothing.
            switch (RecordFlow.Press(recording.Kind is not null, overlay?.State.Fn is SnipFn.Record or SnipFn.AiVideo))
            {
                case RecordPress.Stop:
                    _ = recording.Stop(StopCause.User);
                    return;
                case RecordPress.Ignore:
                    return;
                default:
                    break;
            }
        }

        var options = bar.SnipOptions;
        if (overlay is not null || !bar.SnipOn || !options.Enabled(fn))
        {
            return;
        }

        if (Session.SnipUnavailable(fn) is { } why)
        {
            bar.Notify(why);
            return;
        }

        work?.Dispose();
        work = new CancellationTokenSource();
        var token = work.Token;
        var area = fn switch
        {
            SnipFn.Shot => options.ShotArea,
            SnipFn.Record => options.RecordArea,
            SnipFn.AiVideo => options.AiVideoArea,
            SnipFn.AiShot => options.AiShotArea,
            _ => SnipArea.Rectangle,
        };
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (records && area == SnipArea.Screen)
                {
                    await RecordScreen(fn, token).ConfigureAwait(false);
                    return;
                }

                var shot = await capture.Capture(token).ConfigureAwait(false);
                if (area == SnipArea.Screen && fn != SnipFn.AiShot)
                {
                    await Whole(fn, shot, options, token).ConfigureAwait(false);
                    return;
                }

                // Only X11 lists windows; Copy colour has no areas.
                IReadOnlyList<SnipPixelRect> frames = fn != SnipFn.Colour && Session.SnipWindowArea(Session.Current).IsAvailable ? X11Windows.Frames() : [];
                Dispatcher.UIThread.Post(() => Show(shot, fn, area, options.ColourFormat, frames));
            }
            catch (SnipCaptureException e)
            {
                Dispatcher.UIThread.Post(() => bar.Notify(e.Error.Message));
            }
            catch (OperationCanceledException)
            {
                // Quit while capturing.
            }
        });
    });

    // Records the whole screen at once, without the overlay: on X11 the monitor under the pointer (the capture finds it), on Wayland the
    // screen or window picked in the share dialog. A failure is said in a notification.
    private async Task RecordScreen(SnipFn fn, CancellationToken token)
    {
        var monitor = default(SnipPixelRect);
        if (Session.Current == SessionKind.X11)
        {
            var whole = await capture.Capture(token).ConfigureAwait(false);
            monitor = new SnipPixelRect(whole.Origin.X, whole.Origin.Y, whole.Width, whole.Height);
        }

        if (await Record(fn, new RecordArea.Screen(), monitor, token).ConfigureAwait(false) is { } failed)
        {
            Say(bar, toast, failed.Message);
        }
    }

    // Starts recording `area` of `monitor` with the saved Record options (always mp4 for Recording to AI); why it did not start, or null.
    private async Task<RecordError?> Record(SnipFn fn, RecordArea area, SnipPixelRect monitor, CancellationToken token)
    {
        var options = bar.SnipOptions;
        var ai = fn == SnipFn.AiVideo;
        try
        {
            var path = Recording.NewFile(UserDirs.CaptureFolder(options));
            var sound = RecordNames.ParseSound(options.RecordSound) ?? RecordSound.None;
            var config = new RecordConfig(monitor, area, sound, RecordFlow.Format(options, ai), path);
            var hotkey = Session.Hotkey(Session.Current).IsAvailable ? options.Hotkey(fn) : string.Empty;
            recording.Upload ??= SendVideo;
            recording.EscTaken ??= CloseTopmost;
            await recording.Begin(config, ai, hotkey, token).ConfigureAwait(false);
            return null;
        }
        catch (RecordStartException e)
        {
            return e.Error;
        }
        catch (OperationCanceledException)
        {
            return RecordError.Failed("the start was cancelled.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The type only: a message could carry a path or a device name.
            Log.Write("The recording could not start: " + e.GetType().Name);
            return RecordError.Failed("it could not start.");
        }
    }

    // Esc while recording goes to the topmost open overlay (a snip, or the Recording to AI card) and only stops the recording when none is
    // open. Any thread; true when an overlay took it.
    private bool CloseTopmost()
    {
        if (overlay is null && video is null)
        {
            return false;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (overlay is { } shown)
            {
                shown.Dispatch(new SnipEvent.Close());
            }
            else
            {
                video?.Dispatch(new SnipEvent.Close());
            }
        });
        return true;
    }

    // The screen area: no overlay; the whole monitor is taken at once and a notification says what happened.
    private async Task Whole(SnipFn fn, SnipShot shot, SnipOptions options, CancellationToken token)
    {
        var job = new SnipJob(1, fn, new SnipRect(0, 0, shot.Logical.W, shot.Logical.H), null, options.ColourFormat);
        var (ev, _) = await Job(job, shot, options, token).ConfigureAwait(false);
        var message = ev switch
        {
            SnipEvent.Done done => SnipCard.Toast(done.Result),
            SnipEvent.Fail fail => fail.Error.Message,
            _ => SnipError.Unknown.Message,
        };
        Say(bar, toast, message);
    }

    private void Show(SnipShot shot, SnipFn fn, SnipArea area, string colourFormat, IReadOnlyList<SnipPixelRect> frames)
    {
        if (overlay is not null)
        {
            return;
        }

        var shown = new Overlay(look(), shot, new SnipStart(fn, area, colourFormat, frames), Run, Act);
        shown.Closed += (_, _) =>
        {
            overlay = null;
            work?.Cancel();
        };
        overlay = shown;
        shown.Show();
    }

    // A job the reducer started; its result comes back as Done or Fail with the job's id.
    private void Run(SnipJob job)
    {
        if (overlay is not { } shown || work is null)
        {
            return;
        }

        var shot = shown.Shot;
        var options = bar.SnipOptions;
        var token = work.Token;
        if (job.Fn is SnipFn.Record or SnipFn.AiVideo)
        {
            RunRecord(shown, job, token);
            return;
        }

        _ = Task.Run(async () =>
        {
            (SnipEvent Event, string? Copy) result;
            try
            {
                result = await Job(job, shot, options, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The type only: a message could carry captured text.
                Log.Write("A snip failed: " + e.GetType().Name);
                result = (new SnipEvent.Fail(SnipError.Unknown, job.Id), null);
            }

            Dispatcher.UIThread.Post(() => Finish(shown, job, result.Event, result.Copy));
        });
    }

    // A recording of the chosen area: the overlay hides first so it is not recorded, then closes once the recording runs; when it cannot
    // start, the overlay comes back with the reason. A window is recorded as its frame where it was when chosen.
    private void RunRecord(Overlay shown, SnipJob job, CancellationToken token)
    {
        var shot = shown.Shot;
        if (job.Rect is not { } rect || SnipGeometry.SelectionToPixels(rect, shot.Scale, shot.Width, shot.Height) is not { } px)
        {
            shown.Dispatch(new SnipEvent.Fail(SnipError.NoSelection, job.Id));
            return;
        }

        var monitor = new SnipPixelRect(shot.Origin.X, shot.Origin.Y, shot.Width, shot.Height);
        shown.Hide();
        _ = Task.Run(async () =>
        {
            await Task.Delay(HideSettle, CancellationToken.None).ConfigureAwait(false);
            var failed = await Record(job.Fn, new RecordArea.Rect(px), monitor, token).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                if (overlay != shown)
                {
                    return;
                }

                if (failed is null)
                {
                    shown.Dispatch(new SnipEvent.Done(job.Id, new SnipResult.Record()));
                    return;
                }

                shown.Show();
                shown.Dispatch(new SnipEvent.Fail(new SnipError(failed.Code, failed.Message), job.Id));
            });
        }, CancellationToken.None);
    }

    // A job's result, on the UI thread; dropped when its overlay has closed. Text to copy goes to the clipboard first.
    private async void Finish(Overlay shown, SnipJob job, SnipEvent result, string? copy)
    {
        if (overlay != shown)
        {
            return;
        }

        if (copy is not null && !await CopyText(shown, copy).ConfigureAwait(true))
        {
            result = new SnipEvent.Fail(SnipError.Copy("the clipboard did not take it"), job.Id);
        }

        shown.Dispatch(result);
    }

    // On the UI thread, where the clipboard lives.
    // A refusal is said apart; the answer stays on its card.
    private async Task CopyAnswer(TopLevel shown, string text)
    {
        if (!await CopyText(shown, text).ConfigureAwait(true))
        {
            Say(bar, toast, SnipError.Copy("the clipboard did not take it").Message);
        }
    }

    // A card button, on the UI thread: Snip again picks a new area, Send anyway and Try again run the job again, the settings fixes open
    // their page and close the card.
    private void Act(SnipCardAction action)
    {
        if (overlay is not { } shown)
        {
            return;
        }

        // The answer goes to the clipboard as text and the card stays; a clipboard that refuses it says so in a notification, not on the card.
        if (action is SnipCardAction.CopyResult)
        {
            if (shown.State is { Result: SnipResult.Ai { Answer: var answer } })
            {
                _ = CopyAnswer(shown, answer.Result);
            }

            return;
        }

        var fix = (action as SnipCardAction.FixIt)?.Fix;
        OpenSettings(fix);
        shown.Dispatch(fix switch
        {
            SnipFix.Again => new SnipEvent.Again(),
            SnipFix.Force => new SnipEvent.Rerun(Force: true),
            SnipFix.Retry => new SnipEvent.Rerun(Force: false),
            _ => new SnipEvent.Close(),
        });
    }

    // A Recording to AI card's button: Copy result copies the answer and keeps the card; every other button closes it (and cancels).
    private void ActVideo(SnipCardAction action)
    {
        if (video is not { } card)
        {
            return;
        }

        if (action is SnipCardAction.CopyResult)
        {
            if (card.State is { Result: SnipResult.Ai { Answer: var answer } })
            {
                _ = CopyAnswer(card, answer.Result);
            }

            return;
        }

        OpenSettings((action as SnipCardAction.FixIt)?.Fix);
        card.Dispatch(new SnipEvent.Close());
    }

    // Open Providers and Open Models open their Settings page.
    private void OpenSettings(SnipFix? fix)
    {
        if (fix is SnipFix.Provider or SnipFix.Providers or SnipFix.Models)
        {
            bar.OpenSettings?.Invoke((fix == SnipFix.Models ? SettingsPage.Models : SettingsPage.Providers).Id());
        }
    }
}
