using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>The two <c>org.freedesktop.DBus.Properties</c> calls the commands need, for a boolean property.</summary>
internal static class BusProperties
{
    /// <summary>The boolean property <paramref name="name"/> of <paramref name="iface"/> at <paramref name="path"/> of <paramref name="service"/>; null when the service, the object or the property is not there or is not a boolean.</summary>
    public static bool? GetBool(Bus bus, string service, string path, string iface, string name)
    {
        var read = bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: service, path: path, @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss");
                writer.WriteString(iface);
                writer.WriteString(name);
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadVariantValue(),
            out var value);
        return read && value is { Type: VariantValueType.Bool } flag ? flag.GetBool() : null;
    }

    /// <summary>Sets that boolean property. False when the call failed or was refused.</summary>
    public static bool SetBool(Bus bus, string service, string path, string iface, string name, bool on) =>
        bus.Call(c =>
        {
            using var writer = c.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: service, path: path, @interface: "org.freedesktop.DBus.Properties", member: "Set", signature: "ssv");
            writer.WriteString(iface);
            writer.WriteString(name);
            writer.WriteVariantBool(on);
            return writer.CreateMessage();
        });
}
