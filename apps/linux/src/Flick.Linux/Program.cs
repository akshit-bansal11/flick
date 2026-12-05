using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Flick.Platform;
using Flick.Ui;

// On Linux only AssemblyDirectory has any meaning here, and leaving it out means libc is never loaded from a look-alike dropped
// beside the app: the system loader's own search finds it.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Flick;

/// <summary>Entry point: <c>flick</c> starts (or wakes) the launcher, <c>flick --toggle</c> shows or hides the bar of the running copy.</summary>
[SupportedOSPlatform("linux")]
internal static class Program
{
    private const string Usage = "Usage: flick [--toggle | --version]";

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
                if (InstanceSocket.Send(InstanceSocket.DefaultPath, Command.Toggle))
                {
                    return 0;
                }

                Console.Error.WriteLine($"{Brand.DisplayName} is not running. Start it with: {Brand.AppName}");
                return 1;
            default:
                Console.Error.WriteLine(Usage);
                return 2;
        }
    }

    private static int Launch()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"Unhandled: {e.ExceptionObject}");

        using var shell = new Shell();
        using var instance = InstanceSocket.Listen(InstanceSocket.DefaultPath, shell.Handle);
        if (instance is null)
        {
            // Another copy is running: wake it instead of starting a second.
            return InstanceSocket.Send(InstanceSocket.DefaultPath, Command.Show) ? 0 : 1;
        }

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
