using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Flick.Platform;
using Flick.Ui;

// On Linux only AssemblyDirectory has any meaning here, and leaving it out means libc is never loaded from a look-alike dropped
// beside the app: the system loader's own search finds it.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Flick;

/// <summary>
/// Entry point: <c>flick</c> starts (or wakes) the launcher, <c>flick --toggle</c> shows or hides the bar of the running copy, and
/// <c>flick --snip &lt;function&gt;</c> starts a Snip function in it (the key to bind on Wayland, where no global hotkey can be grabbed).
/// </summary>
[SupportedOSPlatform("linux")]
internal static class Program
{
    private const string Usage = "Usage: flick [--toggle | --snip <text|shot|colour|record|ai_text|ai_shot|ai_video> | --version]";

    // How long a quit asked by a signal may take before the process is ended without the clean-up.
    private static readonly TimeSpan QuitGrace = TimeSpan.FromSeconds(5);

    /// <summary>This build's version, without the commit hash a release build appends.</summary>
    internal static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private static int Main(string[] args)
    {
        switch (args)
        {
            case []:
                return Launch();
            case ["--version"]:
                Console.Out.WriteLine($"{Brand.DisplayName} {Version}");
                return 0;
            case ["--toggle"]:
                return Send(Command.Toggle);
            case ["--snip", var id] when SnipFns.FromId(id) is { } fn:
                return Send(InstanceSocket.Snip(fn));
            default:
                Console.Error.WriteLine(Usage);
                return 2;
        }
    }

    // Hands a command to the running copy; 1 with a hint when none runs.
    private static int Send(Command command)
    {
        if (InstanceSocket.Send(InstanceSocket.DefaultPath, command))
        {
            return 0;
        }

        Console.Error.WriteLine($"{Brand.DisplayName} is not running. Start it with: {Brand.AppName}");
        return 1;
    }

    private static int Launch()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Unhandled: {e.ExceptionObject}");

        using var shell = new Shell();
        using var instance = InstanceSocket.Listen(InstanceSocket.DefaultPath, shell.Handle, out var alreadyRunning);
        if (instance is null)
        {
            if (!alreadyRunning)
            {
                Console.Error.WriteLine($"{Brand.DisplayName} could not make its socket at {InstanceSocket.DefaultPath}; see the log.");
                return 1;
            }

            // Another copy is running: wake it instead of starting a second.
            return InstanceSocket.Send(InstanceSocket.DefaultPath, Command.Show) ? 0 : 1;
        }

        // Logout and kill send SIGTERM: quit the way the tray's Quit does, so disposing the shell flushes the store's queued writes
        // (frecency, the NL cache, rates). A UI that does not get there in time is ended anyway.
        void Quit(PosixSignalContext context)
        {
            context.Cancel = true;
            Log.Write($"{context.Signal} received, quitting");
            shell.Handle(Command.Quit);
            _ = Task.Delay(QuitGrace).ContinueWith(_ => Environment.Exit(1), TaskScheduler.Default);
        }

        using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Quit);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Quit);
        using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Quit);

        Log.Write($"{Brand.DisplayName} {Version} starting");
        try
        {
            return shell.Run();
        }
        catch (Exception e)
        {
            // No display (a session over ssh), or Avalonia could not start.
            Log.Write($"The UI could not start: {e}");
            Console.Error.WriteLine($"{Brand.DisplayName} needs a graphical session (X11, or Wayland through XWayland).");
            return 1;
        }
    }
}
