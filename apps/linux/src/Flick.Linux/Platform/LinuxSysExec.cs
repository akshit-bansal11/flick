namespace Flick.Platform;

/// <summary>
/// The system commands on a Linux desktop: logind for lock, sleep, hibernate, restart, shut down and sign out, NetworkManager for Wi-Fi, BlueZ for
/// Bluetooth, <c>gio</c> for Empty Trash. Every call blocks up to the bus deadline, so <see cref="Run"/> goes to the pool.
/// </summary>
internal sealed class LinuxSysExec : ISysExec, IDisposable
{
    private readonly Bus system = Bus.OnSystem();

    /// <inheritdoc />
    public IReadOnlySet<string> Probe()
    {
        HashSet<string> offered = [];
        AddIf(offered, "sleep", Logind.Can(system, "Suspend"));
        AddIf(offered, "hibernate", Logind.Can(system, "Hibernate"));
        AddIf(offered, "restart", Logind.Can(system, "Reboot"));
        AddIf(offered, "shutdown", Logind.Can(system, "PowerOff"));
        var session = Logind.OwnSession(system) is not null;
        AddIf(offered, "lock", session);
        AddIf(offered, "sign_out", session);
        AddIf(offered, "empty_trash", Trash.Available);
        if (NetworkManager.HasWirelessInterface() && NetworkManager.WirelessEnabled(system) is not null)
        {
            offered.Add("wifi_on");
            offered.Add("wifi_off");
        }

        if (BluezPower.Powered(system) is not null)
        {
            offered.Add("bluetooth_on");
            offered.Add("bluetooth_off");
        }

        return offered;
    }

    /// <inheritdoc />
    public Task<string?> Run(string id, CancellationToken cancellationToken) => Task.Run(() => RunBlocking(id), cancellationToken);

    /// <inheritdoc />
    public void Dispose() => system.Dispose();

    private static void AddIf(HashSet<string> set, string id, bool condition)
    {
        if (condition)
        {
            set.Add(id);
        }
    }

    private string? RunBlocking(string id)
    {
        if (id == "empty_trash")
        {
            return Trash.Empty();
        }

        var ok = id switch
        {
            "lock" => Logind.Lock(system),
            "sleep" => Logind.Power(system, "Suspend"),
            "hibernate" => Logind.Power(system, "Hibernate"),
            "restart" => Logind.Power(system, "Reboot"),
            "shutdown" => Logind.Power(system, "PowerOff"),
            "sign_out" => Logind.Terminate(system),
            "wifi_on" => NetworkManager.SetWireless(system, true),
            "wifi_off" => NetworkManager.SetWireless(system, false),
            "bluetooth_on" => BluezPower.SetPowered(system, true),
            "bluetooth_off" => BluezPower.SetPowered(system, false),
            _ => false,
        };
        return ok ? null : "Your desktop refused the command, or the service behind it is not running. Check the permission or setting on this computer.";
    }
}
