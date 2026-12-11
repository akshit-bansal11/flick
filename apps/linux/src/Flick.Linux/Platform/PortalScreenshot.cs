using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>
/// Snip capture on Wayland through <c>org.freedesktop.portal.Screenshot</c> (the desktop may ask the user first). The portal writes a
/// PNG file and answers with its URI on the request object; the file is read into memory and deleted at once. The request path is
/// derived from a handle token before the call, as the portal documentation asks, so a fast answer is not missed.
/// </summary>
internal sealed class PortalScreenshot : ISnipCapture
{
    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";

    // The user may have to answer a dialog first.
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public async Task<SnipShot> Capture(CancellationToken cancellationToken)
    {
        var (code, uri) = await Ask(cancellationToken).ConfigureAwait(false);
        if (code != 0)
        {
            // 1: the user said no; 2: the portal ended the request.
            throw new SnipCaptureException(code == 1 ? SnipError.Permission : SnipError.Capture("the screenshot portal ended the request"));
        }

        if (uri is null || !Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !parsed.IsFile)
        {
            throw new SnipCaptureException(SnipError.Capture("the screenshot portal returned no file"));
        }

        return await Task.Run(() => Load(parsed.LocalPath), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The request path the portal will use for <paramref name="token"/> on the connection named <paramref name="uniqueName"/>.</summary>
    internal static string RequestPath(string uniqueName, string token) =>
        $"{PortalPath}/request/{uniqueName.TrimStart(':').Replace('.', '_')}/{token}";

    // Reads the PNG the portal wrote, then deletes it: the capture lives in memory only.
    private static SnipShot Load(string path)
    {
        try
        {
            var (rgba, width, height) = SnipPng.Decode(File.ReadAllBytes(path));
            return new SnipShot(rgba, width, height, SnipScale.From(null, Environment.GetEnvironmentVariable("GDK_SCALE")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new SnipCaptureException(SnipError.Capture(e is InvalidDataException ? e.Message : "the screenshot file could not be read"));
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write($"The screenshot file could not be deleted: {e.GetType().Name}");
            }
        }
    }

    private static async Task<(uint Code, string? Uri)> Ask(CancellationToken cancellationToken)
    {
        var address = DBusAddress.Session ?? throw new SnipCaptureException(SnipError.Capture("no session bus"));
        using var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
            var token = "flick" + Guid.NewGuid().ToString("N");
            var answer = new TaskCompletionSource<(uint Code, string? Uri)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var rule = new MatchRule
            {
                Type = MessageType.Signal,
                Interface = "org.freedesktop.portal.Request",
                Member = "Response",
                Path = RequestPath(connection.UniqueName ?? string.Empty, token),
            };
            using var watch = await connection.AddMatchAsync(
                rule,
                static (Message m, object? _) =>
                {
                    var reader = m.GetBodyReader();
                    var code = reader.ReadUInt32();
                    var results = reader.ReadDictionaryOfStringToVariantValue();
                    return (Code: code, Uri: results.TryGetValue("uri", out var value) && value.Type == VariantValueType.String ? value.GetString() : null);
                },
                (Notification<(uint Code, string? Uri)> response) =>
                {
                    if (response.HasValue)
                    {
                        answer.TrySetResult(response.Value);
                    }
                },
                emitOnCapturedContext: false).ConfigureAwait(false);
            await connection.CallMethodAsync(ScreenshotCall(connection, token)).ConfigureAwait(false);
            return await answer.Task.WaitAsync(Wait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new SnipCaptureException(SnipError.Capture("the screenshot portal did not answer"));
        }
        catch (Exception e) when (e is DBusExceptionBase or IOException)
        {
            // No portal on this desktop, or no Screenshot interface on it.
            throw new SnipCaptureException(SnipError.Capture("no screenshot portal (" + e.GetType().Name + ")"));
        }
    }

    private static MessageBuffer ScreenshotCall(DBusConnection connection, string token)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: "org.freedesktop.portal.Screenshot", member: "Screenshot", signature: "sa{sv}");
        writer.WriteString(string.Empty);
        var options = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString("handle_token");
        writer.WriteVariantString(token);
        writer.WriteDictionaryEntryStart();
        writer.WriteString("interactive");
        writer.WriteVariantBool(false);
        writer.WriteDictionaryEnd(options);
        return writer.CreateMessage();
    }
}
