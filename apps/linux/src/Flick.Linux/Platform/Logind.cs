using Tmds.DBus.Protocol;

namespace Flick.Platform;

/// <summary>
/// The calls on <c>org.freedesktop.login1</c> (the system bus) behind Lock, Sleep, Hibernate, Restart, Shut down and Sign out. A power command
/// is offered only when logind answers exactly "yes" to its <c>Can*</c> query: "challenge" would ask for a password nobody is there to type,
/// "na" and "no" mean the machine cannot. Calls block up to the bus deadline.
/// </summary>
internal static class Logind
{
    private const string Service = "org.freedesktop.login1";
    private const string ManagerPath = "/org/freedesktop/login1";
    private const string ManagerInterface = "org.freedesktop.login1.Manager";
    private const string SessionInterface = "org.freedesktop.login1.Session";

    /// <summary>True when <paramref name="answer"/> to a <c>Can*</c> query allows the action: only "yes" does.</summary>
    public static bool Allowed(string? answer) => answer == "yes";

    /// <summary>Whether logind allows <paramref name="method"/> (<c>Suspend</c>, <c>Hibernate</c>, <c>Reboot</c>, <c>PowerOff</c>) to this user without a prompt.</summary>
    public static bool Can(Bus bus, string method) =>
        bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Service, path: ManagerPath, @interface: ManagerInterface, member: "Can" + method);
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadString(),
            out var answer)
        && Allowed(answer);

    /// <summary>Runs a power method (<c>Suspend</c>, <c>Hibernate</c>, <c>Reboot</c>, <c>PowerOff</c>) with "interactive" false, so no password prompt appears. False when it failed or was refused.</summary>
    public static bool Power(Bus bus, string method) =>
        bus.Call(c =>
        {
            using var writer = c.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Service, path: ManagerPath, @interface: ManagerInterface, member: method, signature: "b");
            writer.WriteBool(false);
            return writer.CreateMessage();
        });

    /// <summary>The object path of this process's own logind session, or null when logind has none for it (a service, an ssh login).</summary>
    public static string? OwnSession(Bus bus)
    {
        var ok = bus.Call(
            c =>
            {
                using var writer = c.GetMessageWriter();
                writer.WriteMethodCallHeader(destination: Service, path: ManagerPath, @interface: ManagerInterface, member: "GetSessionByPID", signature: "u");
                writer.WriteUInt32((uint)Environment.ProcessId);
                return writer.CreateMessage();
            },
            (Message reply, object? _) => reply.GetBodyReader().ReadObjectPathAsString(),
            out var path);
        return ok ? path : null;
    }

    /// <summary>Locks this session (<c>Session.Lock</c>: the desktop's screen locker listens for it).</summary>
    public static bool Lock(Bus bus) => OwnSession(bus) is { } session && SessionCall(bus, session, "Lock");

    /// <summary>Ends this session (<c>Session.Terminate</c>), which signs the user out.</summary>
    public static bool Terminate(Bus bus) => OwnSession(bus) is { } session && SessionCall(bus, session, "Terminate");

    private static bool SessionCall(Bus bus, string session, string member) =>
        bus.Call(c =>
        {
            using var writer = c.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Service, path: session, @interface: SessionInterface, member: member);
            return writer.CreateMessage();
        });
}
