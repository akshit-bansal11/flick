using Avalonia.Input.Platform;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// Runs Snip's functions: captures the screen (X11 directly, Wayland through the portal), shows the overlay (or, for a screenshot of the
/// whole screen, takes it at once and says so in a notification) and does its jobs. Copy text reads the area with tesseract and copies
/// it; Screenshot saves the area to the capture folder and copies it; Copy colour copies a pixel's colour. Everything stays on this
/// computer: pixels live in memory, and only a screenshot is written, to the capture folder. One snip at a time.
/// </summary>
/// <param name="bar">The bar: whether Snip runs, its options, and where a failure is said when no notification can be shown.</param>
/// <param name="look">The current look, for each new overlay.</param>
/// <param name="toast">Shows a desktop notification with this text; false when no notification server took it. Any thread.</param>
internal sealed class SnipJobs(BarController bar, Func<Look> look, Func<string, bool> toast) : IDisposable
{
    // A Commands row hides the bar first; waiting this long keeps the bar out of the capture.
    private static readonly TimeSpan BarGone = TimeSpan.FromMilliseconds(180);

    private readonly ISnipCapture capture = Session.Current == SessionKind.Wayland ? new PortalScreenshot() : new X11Capture();
    private CancellationTokenSource? work;
    private Overlay? overlay;

    /// <summary>Starts <paramref name="fn"/> from a hotkey or <c>flick --snip</c>; ignored while a snip is open. Any thread.</summary>
    public void Start(SnipFn fn) => Start(fn, TimeSpan.Zero);

    /// <summary>Starts <paramref name="fn"/> from a Commands row, after the bar has hidden. Any thread.</summary>
    public void StartFromBar(SnipFn fn) => Start(fn, BarGone);

    /// <summary>Cancels the open snip.</summary>
    public void Dispose()
    {
        work?.Cancel();
        work?.Dispose();
    }

    // A job's outcome, and the text to put on the clipboard first (Copy text and Copy colour), if any.
    private static async Task<(SnipEvent Event, string? Copy)> Job(SnipJob job, SnipShot shot, SnipOptions options, CancellationToken token)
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

    private static async Task<bool> CopyText(Overlay shown, string text)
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
        var area = fn == SnipFn.Shot ? options.ShotArea : SnipArea.Rectangle;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                var shot = await capture.Capture(token).ConfigureAwait(false);
                if (area == SnipArea.Screen)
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
        if (!toast(message))
        {
            Dispatcher.UIThread.Post(() => bar.Notify(message));
        }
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

    // A card button, on the UI thread.
    private void Act(SnipCardAction action)
    {
        if (overlay is not { } shown)
        {
            return;
        }

        shown.Dispatch(action is SnipCardAction.FixIt { Fix: SnipFix.Again } ? new SnipEvent.Again() : new SnipEvent.Close());
    }
}
