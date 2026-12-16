using Microsoft.Win32.SafeHandles;
using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>
/// A screen share through <c>org.freedesktop.portal.ScreenCast</c>: CreateSession, SelectSources (monitor and window, cursor embedded when
/// offered), Start (the desktop's "Share your screen" dialog), then OpenPipeWireRemote for the fd an encoder reads. The session lives as long
/// as this object's D-Bus connection: <see cref="Dispose"/> ends it.
/// </summary>
internal sealed class PortalScreenCast : IDisposable
{
    /// <summary>Why recording is not available without the portal.</summary>
    public const string NoPortal = "No screen sharing portal was found. Install xdg-desktop-portal and your desktop's portal backend.";

    private const string Portal = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string ScreenCast = "org.freedesktop.portal.ScreenCast";
    private const uint Monitor = 1;
    private const uint Window = 2;
    private const uint CursorEmbedded = 2;

    // The user answers a dialog first.
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(2);

    private readonly DBusConnection connection;

    private PortalScreenCast(DBusConnection connection, SafeFileHandle remote, CastStream stream)
    {
        this.connection = connection;
        Remote = remote;
        Stream = stream;
    }

    /// <summary>The PipeWire remote; close it in this process once the encoder has its copy.</summary>
    public SafeFileHandle Remote { get; }

    /// <summary>The stream the user picked.</summary>
    public CastStream Stream { get; }

    /// <summary>Asks the user what to share and opens the PipeWire remote. Throws <see cref="RecordStartException"/> when refused or unavailable.</summary>
    public static async Task<PortalScreenCast> Open(CancellationToken cancellationToken)
    {
        var address = DBusAddress.Session ?? throw new RecordStartException(RecordError.NotAvailable(NoPortal));
        var connection = new DBusConnection(address);
        try
        {
            await connection.ConnectAsync().ConfigureAwait(false);
            var created = await Request(connection, (c, token) => Header(c, "CreateSession", "a{sv}", null, token, ("session_handle_token", "flick" + Guid.NewGuid().ToString("N"))), cancellationToken).ConfigureAwait(false);
            var session = created.TryGetValue("session_handle", out var handle) ? Text(handle) : null;
            if (session is null)
            {
                throw new RecordStartException(RecordError.Failed("the screen sharing portal opened no session"));
            }

            var types = (await Property(connection, "AvailableSourceTypes").ConfigureAwait(false) ?? Monitor) & (Monitor | Window);
            var cursors = await Property(connection, "AvailableCursorModes").ConfigureAwait(false) ?? 0;
            _ = await Request(connection, (c, token) => SelectSources(c, session, token, types == 0 ? Monitor : types, (cursors & CursorEmbedded) != 0), cancellationToken).ConfigureAwait(false);
            var started = await Request(connection, (c, token) => Header(c, "Start", "osa{sv}", session, token), cancellationToken).ConfigureAwait(false);
            var stream = started.TryGetValue("streams", out var streams) ? FirstStream(streams) : null;
            if (stream is null)
            {
                throw new RecordStartException(RecordError.Failed("the screen sharing portal returned no stream"));
            }

            var remote = await connection.CallMethodAsync(
                OpenRemote(connection, session),
                static (Message m, object? _) => m.GetBodyReader().ReadHandle<SafeFileHandle>()).ConfigureAwait(false);
            return new PortalScreenCast(connection, remote, stream);
        }
        catch (Exception e) when (e is not RecordStartException)
        {
            connection.Dispose();
            if (e is TimeoutException)
            {
                throw new RecordStartException(RecordError.Failed("the screen sharing dialog was not answered"));
            }

            if (e is OperationCanceledException)
            {
                throw;
            }

            Log.Write($"The ScreenCast portal failed: {e.GetType().Name}");
            throw new RecordStartException(RecordError.NotAvailable(NoPortal));
        }
        catch (RecordStartException)
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>The first stream of a <c>streams</c> result (<c>a(ua{sv})</c>): its node, size and source type; null when there is none.</summary>
    internal static CastStream? FirstStream(VariantValue streams)
    {
        if (streams.Type != VariantValueType.Array || streams.Count == 0)
        {
            return null;
        }

        var first = streams.GetItem(0);
        var node = first.GetItem(0).GetUInt32();
        (int W, int H)? size = null;
        var isMonitor = true;
        foreach (var (key, raw) in first.GetItem(1).GetDictionary<string, VariantValue>())
        {
            var value = raw.Type == VariantValueType.Variant ? raw.GetVariantValue() : raw;
            if (key == "size" && value.Type == VariantValueType.Struct && value.Count == 2)
            {
                size = (value.GetItem(0).GetInt32(), value.GetItem(1).GetInt32());
            }
            else if (key == "source_type" && value.Type == VariantValueType.UInt32)
            {
                isMonitor = value.GetUInt32() == Monitor;
            }
        }

        return new CastStream(node, size, isMonitor);
    }

    /// <summary>Closes the PipeWire remote and the D-Bus connection, which ends the portal session.</summary>
    public void Dispose()
    {
        Remote.Dispose();
        connection.Dispose();
    }

    private static string? Text(VariantValue value)
    {
        var v = value.Type == VariantValueType.Variant ? value.GetVariantValue() : value;
        return v.Type switch
        {
            VariantValueType.String => v.GetString(),
            VariantValueType.ObjectPath => v.GetObjectPathAsString(),
            _ => null,
        };
    }

    // One portal call that answers on a Request object: the Response signal is watched before the call, at the path the handle token gives.
    private static async Task<Dictionary<string, VariantValue>> Request(DBusConnection connection, Func<DBusConnection, string, MessageBuffer> call, CancellationToken cancellationToken)
    {
        var token = "flick" + Guid.NewGuid().ToString("N");
        var answer = new TaskCompletionSource<(uint Code, Dictionary<string, VariantValue> Results)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rule = new MatchRule
        {
            Type = MessageType.Signal,
            Interface = "org.freedesktop.portal.Request",
            Member = "Response",
            Path = PortalScreenshot.RequestPath(connection.UniqueName ?? string.Empty, token),
        };
        using var watch = await connection.AddMatchAsync(
            rule,
            static (Message m, object? _) =>
            {
                var reader = m.GetBodyReader();
                var code = reader.ReadUInt32();
                return (Code: code, Results: reader.ReadDictionaryOfStringToVariantValue());
            },
            (Notification<(uint Code, Dictionary<string, VariantValue> Results)> response) =>
            {
                if (response.HasValue)
                {
                    answer.TrySetResult(response.Value);
                }
            },
            emitOnCapturedContext: false).ConfigureAwait(false);
        await connection.CallMethodAsync(call(connection, token)).ConfigureAwait(false);

        var (code, results) = await answer.Task.WaitAsync(Wait, cancellationToken).ConfigureAwait(false);
        return code switch
        {
            0 => results,
            1 => throw new RecordStartException(RecordError.Permission),
            _ => throw new RecordStartException(RecordError.Failed("the screen sharing portal ended the request")),
        };
    }

    private static MessageBuffer Header(DBusConnection connection, string member, string signature, string? session, string token, (string Key, string Value)? extra = null)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: ScreenCast, member: member, signature: signature);
        if (session is not null)
        {
            writer.WriteObjectPath(session);
        }

        if (member == "Start")
        {
            // No parent window: the app's window id is not known to the portal from an XWayland client.
            writer.WriteString(string.Empty);
        }

        var options = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString("handle_token");
        writer.WriteVariantString(token);
        if (extra is { } e)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString(e.Key);
            writer.WriteVariantString(e.Value);
        }

        writer.WriteDictionaryEnd(options);
        return writer.CreateMessage();
    }

    private static MessageBuffer SelectSources(DBusConnection connection, string session, string token, uint types, bool cursor)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: ScreenCast, member: "SelectSources", signature: "oa{sv}");
        writer.WriteObjectPath(session);
        var options = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString("handle_token");
        writer.WriteVariantString(token);
        writer.WriteDictionaryEntryStart();
        writer.WriteString("types");
        writer.WriteVariantUInt32(types);
        if (cursor)
        {
            writer.WriteDictionaryEntryStart();
            writer.WriteString("cursor_mode");
            writer.WriteVariantUInt32(CursorEmbedded);
        }

        writer.WriteDictionaryEnd(options);
        return writer.CreateMessage();
    }

    private static MessageBuffer OpenRemote(DBusConnection connection, string session)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: ScreenCast, member: "OpenPipeWireRemote", signature: "oa{sv}");
        writer.WriteObjectPath(session);
        var options = writer.WriteDictionaryStart();
        writer.WriteDictionaryEnd(options);
        return writer.CreateMessage();
    }

    // A uint property of the ScreenCast interface; null when the portal does not have it (an old version).
    private static async Task<uint?> Property(DBusConnection connection, string name)
    {
        try
        {
            var value = await connection.CallMethodAsync(GetProperty(connection, name), static (Message m, object? _) => m.GetBodyReader().ReadVariantValue()).ConfigureAwait(false);
            return value.Type == VariantValueType.UInt32 ? value.GetUInt32() : null;
        }
        catch (DBusErrorReplyException)
        {
            return null;
        }
    }

    private static MessageBuffer GetProperty(DBusConnection connection, string name)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Portal, path: PortalPath, @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss");
        writer.WriteString(ScreenCast);
        writer.WriteString(name);
        return writer.CreateMessage();
    }
}
