using Avalonia.Input.Platform;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// Runs snips: captures the screen (X11 directly, Wayland through the portal), shows the overlay and does its jobs and card actions.
/// Pixels stay in memory; only Translate and Ask send the cropped PNG, and only to the user's own providers, only when the user picks
/// them. Nothing is written to disk except by Save PNG. One snip at a time; closing the overlay cancels its translation.
/// </summary>
internal sealed class SnipJobs(BarController bar, Func<Look> look) : IDisposable
{
    // A Commands row hides the bar first; waiting this long keeps the bar out of the capture.
    private static readonly TimeSpan BarGone = TimeSpan.FromMilliseconds(180);

    private readonly ISnipCapture capture = Session.Current == SessionKind.Wayland ? new PortalScreenshot() : new X11Capture();
    private CancellationTokenSource? work;
    private Overlay? overlay;

    /// <summary>Starts a snip in <paramref name="mode"/> from a hotkey; ignored while one is open. Any thread.</summary>
    public void Start(SnipMode mode) => Start(mode, TimeSpan.Zero);

    /// <summary>Starts a snip from a Commands row, after the bar has hidden. Any thread.</summary>
    public void StartFromBar(SnipMode mode) => Start(mode, BarGone);

    /// <summary>Cancels the open snip.</summary>
    public void Dispose()
    {
        work?.Cancel();
        work?.Dispose();
    }

    private static PngImage Image(byte[] png) => new(Convert.ToBase64String(png));

    private static byte[] Png(SnipShot shot, SnipPixelRect px, bool fit)
    {
        var crop = shot.Crop(px);
        if (!fit)
        {
            return SnipPng.Encode(crop, px.W, px.H);
        }

        var (rgba, width, height) = SnipPng.FitLongEdge(crop, px.W, px.H, SnipPixels.ApiMaxEdge);
        return SnipPng.Encode(rgba, width, height);
    }

    private void Start(SnipMode mode, TimeSpan delay) => Dispatcher.UIThread.Post(() =>
    {
        if (overlay is not null || !bar.SnipOn)
        {
            return;
        }

        work?.Dispose();
        work = new CancellationTokenSource();
        var token = work.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                var shot = await capture.Capture(token).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() => Show(shot, mode));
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

    private void Show(SnipShot shot, SnipMode mode)
    {
        if (overlay is not null)
        {
            return;
        }

        var shown = new Overlay(look(), shot, mode, Run, Act);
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
        var token = work.Token;
        var px = job.Rect is { } rect ? SnipGeometry.SelectionToPixels(rect, shot.Scale, shot.Width, shot.Height) : null;
        _ = Task.Run(async () =>
        {
            SnipEvent result;
            try
            {
                result = await Job(job, shot, px, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // The type only: a message could carry captured text.
                Log.Write("A snip failed: " + e.GetType().Name);
                result = new SnipEvent.Fail(SnipError.Unknown, job.Id);
            }

            Dispatcher.UIThread.Post(() => Finish(shown, result));
        });
    }

    private async Task<SnipEvent> Job(SnipJob job, SnipShot shot, SnipPixelRect? px, CancellationToken token)
    {
        if (job.Mode == SnipMode.Colour)
        {
            return job.Point is { } point && shot.ColourAt(point) is { } colour
                ? new SnipEvent.Done(job.Id, new SnipResult.Picked(colour))
                : new SnipEvent.Fail(SnipError.NoSelection, job.Id);
        }

        if (px is not { } area)
        {
            return new SnipEvent.Fail(SnipError.NoSelection, job.Id);
        }

        if (job.Mode == SnipMode.Image)
        {
            return await ImageClipboard.Copy(Png(shot, area, fit: false), Session.Current, token).ConfigureAwait(false) is { } why
                ? new SnipEvent.Fail(new SnipError("copy", "Could not copy the image: " + why + "."), job.Id)
                : new SnipEvent.Done(job.Id, new SnipResult.ImageCopied());
        }

        // Only Translate and Ask send pixels. A black area is protected video: it is not sent unless the user says so.
        if (!job.Force && SnipPixels.IsMostlyBlack(shot.Sample(area)))
        {
            return new SnipEvent.Fail(SnipError.ProtectedVideo, job.Id);
        }

        var image = Image(Png(shot, area, fit: true));
        if (job.Mode == SnipMode.Ask)
        {
            if (!bar.AskOn)
            {
                return new SnipEvent.Fail(SnipError.ModeDisabled, job.Id);
            }

            return new SnipEvent.Done(job.Id, new SnipResult.Asked(image));
        }

        var language = bar.SnipOptions.TargetLanguage;
        var events = new List<HubEvent>();
        await bar.Translate(SnipTranslate.Request(image, language), ev =>
        {
            lock (events)
            {
                events.Add(ev);
            }
        }, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        lock (events)
        {
            var error = SnipTranslate.Finish(events, language, out var translated);
            return error is not null || translated is null
                ? new SnipEvent.Fail(error ?? SnipError.Unknown, job.Id)
                : new SnipEvent.Done(job.Id, new SnipResult.Translated(translated));
        }
    }

    // A job's result, on the UI thread; dropped when its overlay has closed. A picked colour's hex goes to the clipboard first.
    private async void Finish(Overlay shown, SnipEvent result)
    {
        if (overlay != shown)
        {
            return;
        }

        if (result is SnipEvent.Done { Result: SnipResult.Picked picked } && !await CopyText(shown, picked.Colour.Hex).ConfigureAwait(true))
        {
            result = new SnipEvent.Fail(CopyFailed("the clipboard did not take it"), (result as SnipEvent.Done)?.Id);
        }

        shown.Dispatch(result);

        // Ask hands the snip to the bar once the overlay is gone, so the bar keeps the focus.
        if (result is SnipEvent.Done { Result: SnipResult.Asked asked })
        {
            bar.AskAboutSnip(asked.Image);
        }
    }

    // A card button, on the UI thread.
    private async void Act(SnipCardAction action)
    {
        if (overlay is not { } shown)
        {
            return;
        }

        var job = shown.State.Job;
        switch (action)
        {
            case SnipCardAction.Copy copy:
                if (await CopyText(shown, copy.Text).ConfigureAwait(true))
                {
                    shown.Dispatch(new SnipEvent.Close());
                }
                else
                {
                    shown.Dispatch(new SnipEvent.Fail(CopyFailed("the clipboard did not take it"), job?.Id));
                }

                break;
            case SnipCardAction.CopyImage or SnipCardAction.SavePng:
                if (job?.Rect is not { } rect || SnipGeometry.SelectionToPixels(rect, shown.Shot.Scale, shown.Shot.Width, shown.Shot.Height) is not { } px)
                {
                    break;
                }

                var shot = shown.Shot;
                var token = work?.Token ?? CancellationToken.None;
                var failed = await Task.Run(() => action is SnipCardAction.SavePng ? Save(Png(shot, px, fit: false)) : CopyImage(Png(shot, px, fit: false), token)).ConfigureAwait(true);
                shown.Dispatch(failed is null ? new SnipEvent.Close() : new SnipEvent.Fail(failed, job.Id));
                break;
            case SnipCardAction.AskAbout:
                shown.Dispatch(new SnipEvent.Ask());
                break;
            case SnipCardAction.FixIt { Fix: SnipFix.Force }:
                shown.Dispatch(new SnipEvent.Retry(true));
                break;
            case SnipCardAction.FixIt { Fix: SnipFix.Retry }:
                shown.Dispatch(new SnipEvent.Retry(false));
                break;
            case SnipCardAction.FixIt { Fix: SnipFix.Again }:
                shown.Dispatch(new SnipEvent.Again());
                break;
            case SnipCardAction.FixIt { Fix: SnipFix.Provider }:
                // Choose a provider: the card closes and Settings opens at Providers.
                shown.Dispatch(new SnipEvent.Close());
                bar.OpenSettings?.Invoke(SettingsPage.Providers.Id());
                break;
            default:
                shown.Dispatch(new SnipEvent.Close());
                break;
        }
    }

    private static SnipError CopyFailed(string why) => new("copy", "Could not copy: " + why + ".");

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

    private static async Task<SnipError?> CopyImage(byte[] png, CancellationToken token) =>
        await ImageClipboard.Copy(png, Session.Current, token).ConfigureAwait(false) is { } why ? CopyFailed(why) : null;

    // Save PNG: $XDG_PICTURES_DIR/Flick/snip-YYYYMMDD-HHMMSS[-N].png, never over an older file.
    private static Task<SnipError?> Save(byte[] png)
    {
        try
        {
            var pictures = UserDirs.Read().TryGetValue("PICTURES", out var dir) ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            var folder = Path.Combine(pictures, SnipSave.Folder);
            Directory.CreateDirectory(folder);
            var path = SnipSave.PathFor(folder, DateTime.Now, File.Exists);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            file.Write(png);
            return Task.FromResult<SnipError?>(null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult<SnipError?>(SnipError.Save(e.Message));
        }
    }
}
