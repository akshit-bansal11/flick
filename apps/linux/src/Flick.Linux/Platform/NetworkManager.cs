namespace Flick.Platform;

/// <summary>Wi-Fi on and off through NetworkManager's <c>WirelessEnabled</c> property (the same switch the desktop's network menu flips).</summary>
internal static class NetworkManager
{
    private const string Service = "org.freedesktop.NetworkManager";
    private const string ObjectPath = "/org/freedesktop/NetworkManager";

    /// <summary>Whether Wi-Fi is on; null when NetworkManager is not running.</summary>
    public static bool? WirelessEnabled(Bus bus) => BusProperties.GetBool(bus, Service, ObjectPath, Service, "WirelessEnabled");

    /// <summary>Turns Wi-Fi on or off. False when NetworkManager refused or is not running.</summary>
    public static bool SetWireless(Bus bus, bool on) => BusProperties.SetBool(bus, Service, ObjectPath, Service, "WirelessEnabled", on);

    /// <summary>True when the kernel lists a wireless network interface (<c>/sys/class/net/*/wireless</c>), so a desktop with no Wi-Fi card is not offered the commands.</summary>
    public static bool HasWirelessInterface()
    {
        try
        {
            return Directory.EnumerateFileSystemEntries("/sys/class/net").Any(nic => Directory.Exists(Path.Combine(nic, "wireless")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
