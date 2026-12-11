namespace Flick.Platform;

/// <summary>Bluetooth on and off through BlueZ's <c>Adapter1.Powered</c> property on the first adapter, <c>hci0</c> (nearly every laptop has one).</summary>
internal static class BluezPower
{
    private const string Service = "org.bluez";
    private const string Adapter = "/org/bluez/hci0";
    private const string Interface = "org.bluez.Adapter1";

    /// <summary>Whether the adapter is on; null when BlueZ is not running or there is no <c>hci0</c>.</summary>
    public static bool? Powered(Bus bus) => BusProperties.GetBool(bus, Service, Adapter, Interface, "Powered");

    /// <summary>Powers the adapter on or off. False when BlueZ refused (for example Bluetooth is blocked by rfkill).</summary>
    public static bool SetPowered(Bus bus, bool on) => BusProperties.SetBool(bus, Service, Adapter, Interface, "Powered", on);
}
