using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>
/// A desktop notification through <c>org.freedesktop.Notifications</c> on the session bus: a summary and a body, no actions, the server's
/// default timeout. A desktop without a notification server just shows nothing (the call fails and is logged once by <see cref="Bus"/>).
/// </summary>
internal static class Notifier
{
    /// <summary>Shows the notification; false when no server took it. Blocks up to the bus deadline.</summary>
    public static bool Show(Bus bus, string summary, string body) =>
        bus.Call(c =>
        {
            using var writer = c.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: "org.freedesktop.Notifications",
                path: "/org/freedesktop/Notifications",
                @interface: "org.freedesktop.Notifications",
                member: "Notify",
                signature: "susssasa{sv}i");
            writer.WriteString(Brand.DisplayName);
            writer.WriteUInt32(0);
            writer.WriteString(Brand.AppName);
            writer.WriteString(summary);
            writer.WriteString(body);
            var actions = writer.WriteArrayStart(DBusType.String);
            writer.WriteArrayEnd(actions);
            var hints = writer.WriteDictionaryStart();
            writer.WriteDictionaryEnd(hints);
            writer.WriteInt32(-1);
            return writer.CreateMessage();
        });
}
