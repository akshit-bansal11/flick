using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>The Secret Service calls the vault makes; a seam so tests can stand in for the session bus.</summary>
internal interface ISecretService
{
    /// <summary>True when the last <see cref="OpenSession"/> failed because no Secret Service is on the bus; false for a timeout or any other failure.</summary>
    bool IsAbsent { get; }

    /// <summary>A <c>plain</c> session's object path; null when the service is not there or the call failed.</summary>
    string? OpenSession();

    /// <summary>The object path of the <c>default</c> collection; null when the call failed, <c>/</c> when there is none.</summary>
    string? DefaultCollection();

    /// <summary>The items whose attributes match, split as the service does into unlocked and locked; null when the call failed.</summary>
    (string[] Unlocked, string[] Locked)? Search(IReadOnlyDictionary<string, string> attributes);

    /// <summary>The secret's bytes (the caller clears them); null when the call failed.</summary>
    byte[]? GetSecret(string item, string session);

    /// <summary>Creates or replaces the item. <c>/</c> when done, a prompt path when the collection is locked, null when the call failed.</summary>
    string? Create(string collection, string session, string label, IReadOnlyDictionary<string, string> attributes, byte[] secret);

    /// <summary>Deletes the item. <c>/</c> when done, a prompt path when it is locked, null when the call failed.</summary>
    string? Delete(string item);

    /// <summary>Asks to unlock <paramref name="objects"/>; the service shows its own dialog. False when the call failed.</summary>
    bool Unlock(IReadOnlyList<string> objects);
}

/// <summary>
/// <c>org.freedesktop.Secret.Service</c> on the session bus (spec: https://specifications.freedesktop.org/secret-service-spec/latest/),
/// over <see cref="Bus"/>: a 2 s deadline per call, never a throw. The session is <c>plain</c>: the secret crosses the user's own bus
/// unencrypted, the same-user residual risk ADR-011 states.
/// </summary>
internal sealed class DbusSecretService(Bus bus) : ISecretService, IDisposable
{
    private const string Destination = "org.freedesktop.secrets";
    private const string ServicePath = "/org/freedesktop/secrets";
    private const string ServiceInterface = "org.freedesktop.Secret.Service";
    private const string NoPrompt = "/";

    private volatile bool absent;

    /// <inheritdoc />
    public bool IsAbsent => absent;

    /// <inheritdoc />
    public string? OpenSession()
    {
        var ok = bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: ServicePath, @interface: ServiceInterface, member: "OpenSession", signature: "sv");
                writer.WriteString("plain");
                writer.WriteVariantString(string.Empty);
                return writer.CreateMessage();
            },
            (Message reply, object? _) =>
            {
                var r = reply.GetBodyReader();
                r.ReadVariantValue();
                return r.ReadObjectPathAsString();
            },
            out var path,
            out var refusal);
        absent = !ok && refusal is "org.freedesktop.DBus.Error.ServiceUnknown" or "org.freedesktop.DBus.Error.NameHasNoOwner";
        return ok ? path : null;
    }

    /// <inheritdoc />
    public string? DefaultCollection() =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: ServicePath, @interface: ServiceInterface, member: "ReadAlias", signature: "s");
                writer.WriteString("default");
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadObjectPathAsString(),
            out var path)
            ? path
            : null;

    /// <inheritdoc />
    public (string[] Unlocked, string[] Locked)? Search(IReadOnlyDictionary<string, string> attributes) =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: ServicePath, @interface: ServiceInterface, member: "SearchItems", signature: "a{ss}");

                // MessageWriter is a ref struct and a using variable cannot be passed by ref, so the dictionary is written in place.
                var dict = writer.WriteDictionaryStart();
                foreach (var (key, value) in attributes)
                {
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString(key);
                    writer.WriteString(value);
                }

                writer.WriteDictionaryEnd(dict);
                return writer.CreateMessage();
            },
            (Message reply, object? _) =>
            {
                var r = reply.GetBodyReader();
                var unlocked = r.ReadArrayOfObjectPath().Select(p => p.ToString()).ToArray();
                var locked = r.ReadArrayOfObjectPath().Select(p => p.ToString()).ToArray();
                return (unlocked, locked);
            },
            out var found)
            ? found
            : null;

    /// <inheritdoc />
    public byte[]? GetSecret(string item, string session) =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: item, @interface: "org.freedesktop.Secret.Item", member: "GetSecret", signature: "o");
                writer.WriteObjectPath(session);
                return writer.CreateMessage();
            },
            (Message reply, object? _) =>
            {
                // (oayays): session, parameters (empty for plain), value, content type.
                var r = reply.GetBodyReader();
                r.AlignStruct();
                r.ReadObjectPathAsString();
                ReadBytes(ref r);
                var value = ReadBytes(ref r);
                r.ReadString();
                return value;
            },
            out var secret)
            ? secret
            : null;

    /// <inheritdoc />
    public string? Create(string collection, string session, string label, IReadOnlyDictionary<string, string> attributes, byte[] secret) =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(
                    destination: Destination,
                    path: collection,
                    @interface: "org.freedesktop.Secret.Collection",
                    member: "CreateItem",
                    signature: "a{sv}(oayays)b");
                var properties = writer.WriteDictionaryStart();
                writer.WriteDictionaryEntryStart();
                writer.WriteString("org.freedesktop.Secret.Item.Label");
                writer.WriteVariantString(label);
                writer.WriteDictionaryEntryStart();
                writer.WriteString("org.freedesktop.Secret.Item.Attributes");
                writer.WriteSignature("a{ss}");
                var dict = writer.WriteDictionaryStart();
                foreach (var (key, value) in attributes)
                {
                    writer.WriteDictionaryEntryStart();
                    writer.WriteString(key);
                    writer.WriteString(value);
                }

                writer.WriteDictionaryEnd(dict);
                writer.WriteDictionaryEnd(properties);
                writer.WriteStructureStart();
                writer.WriteObjectPath(session);
                var parameters = writer.WriteArrayStart(DBusType.Byte);
                writer.WriteArrayEnd(parameters);
                var bytes = writer.WriteArrayStart(DBusType.Byte);
                foreach (var b in secret)
                {
                    writer.WriteByte(b);
                }

                writer.WriteArrayEnd(bytes);
                writer.WriteString("text/plain; charset=utf8");
                writer.WriteBool(true);
                return writer.CreateMessage();
            },
            (Message reply, object? _) =>
            {
                var r = reply.GetBodyReader();
                r.ReadObjectPathAsString();
                return r.ReadObjectPathAsString();
            },
            out var prompt)
            ? prompt
            : null;

    /// <inheritdoc />
    public string? Delete(string item) =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: item, @interface: "org.freedesktop.Secret.Item", member: "Delete");
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadObjectPathAsString(),
            out var prompt)
            ? prompt
            : null;

    /// <inheritdoc />
    public bool Unlock(IReadOnlyList<string> objects)
    {
        if (!bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Destination, path: ServicePath, @interface: ServiceInterface, member: "Unlock", signature: "ao");
                var array = writer.WriteArrayStart(DBusType.ObjectPath);
                foreach (var path in objects)
                {
                    writer.WriteObjectPath(path);
                }

                writer.WriteArrayEnd(array);
                return writer.CreateMessage();
            },
            (Message reply, object? _) =>
            {
                var r = reply.GetBodyReader();
                r.ReadArrayOfObjectPath();
                return r.ReadObjectPathAsString();
            },
            out var prompt))
        {
            return false;
        }

        if (prompt is null or NoPrompt)
        {
            return true;
        }

        // ponytail: the dialog is shown and not awaited (its Completed signal is not watched); the user saves again once unlocked.
        string target = prompt;
        return bus.Call(c =>
        {
            using var writer = c.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Destination, path: target, @interface: "org.freedesktop.Secret.Prompt", member: "Prompt", signature: "s");
            writer.WriteString(string.Empty);
            return writer.CreateMessage();
        });
    }

    /// <inheritdoc />
    public void Dispose() => bus.Dispose();

    private static byte[] ReadBytes(ref Reader r)
    {
        var bytes = new List<byte>();
        var end = r.ReadArrayStart(DBusType.Byte);
        while (r.HasNext(end))
        {
            bytes.Add(r.ReadByte());
        }

        return [.. bytes];
    }
}
