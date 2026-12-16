using System.ComponentModel;
using System.Diagnostics;

namespace Flick.Platform;

/// <summary>Copy image: hands the PNG to <c>wl-copy</c> on Wayland or <c>xclip</c> on X11 over stdin. Both fork to serve the clipboard, so the call returns at once.</summary>
internal static class ImageClipboard
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);

    /// <summary>Puts <paramref name="png"/> on the clipboard; returns why it could not, or null.</summary>
    public static async Task<string?> Copy(byte[] png, SessionKind kind, CancellationToken cancellationToken)
    {
        var start = kind == SessionKind.Wayland
            ? new ProcessStartInfo("wl-copy") { ArgumentList = { "--type", "image/png" } }
            : new ProcessStartInfo("xclip") { ArgumentList = { "-selection", "clipboard", "-t", "image/png", "-i" } };
        start.RedirectStandardInput = true;
        start.UseShellExecute = false;
        try
        {
            Process? started;
            lock (Fd.Spawn)
            {
                started = Process.Start(start);
            }

            using var process = started;
            if (process is null)
            {
                return start.FileName + " did not start";
            }

            await process.StandardInput.BaseStream.WriteAsync(png, cancellationToken).ConfigureAwait(false);
            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Wait);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A tool that hangs on a dead selection owner is ended, not left behind.
                try
                {
                    process.Kill();
                }
                catch (InvalidOperationException)
                {
                    // It exited between the timeout and the kill.
                }

                throw;
            }

            return process.ExitCode == 0 ? null : start.FileName + " failed";
        }
        catch (Win32Exception)
        {
            return start.FileName + " is not installed";
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException)
        {
            return start.FileName + " did not finish";
        }
    }
}
