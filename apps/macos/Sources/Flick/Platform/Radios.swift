import FlickCore
import Foundation

/// Wi-Fi and Bluetooth power. Wi-Fi goes through `networksetup`. Bluetooth has no public setter: the symbol
/// `IOBluetoothPreferenceSetControllerPowerState` is looked up at run time, and the commands are hidden when it is
/// missing (unverified on a real Mac).
enum Radios {
    private typealias SetPower = @convention(c) (Int32) -> Int32

    private static let setPower: SetPower? = {
        let framework = "/System/Library/Frameworks/IOBluetooth.framework/IOBluetooth"
        guard let handle = dlopen(framework, RTLD_LAZY),
            let symbol = dlsym(handle, "IOBluetoothPreferenceSetControllerPowerState")
        else { return nil }
        return unsafeBitCast(symbol, to: SetPower.self)
    }()

    /// The Wi-Fi device, `en0` on most Macs; `nil` without one. Blocking.
    static func wifiDevice() -> String? {
        guard let result = Subprocess.runSync("/usr/sbin/networksetup", ["-listallhardwareports"]), result.status == 0
        else { return nil }
        return NetworkSetup.wifiDevice(result.output)
    }

    /// True when the Bluetooth setter exists.
    static var bluetoothAvailable: Bool { setPower != nil }

    static func setWifi(on: Bool) async throws {
        guard let device = await onBackground({ wifiDevice() }) else { throw SysError.unavailable("Wi-Fi") }
        let result = await Subprocess.run("/usr/sbin/networksetup", ["-setairportpower", device, on ? "on" : "off"])
        guard let result, result.status == 0 else { throw SysError.failed("Could not change Wi-Fi") }
    }

    static func setBluetooth(on: Bool) throws {
        guard let setPower else { throw SysError.unavailable("Bluetooth") }
        _ = setPower(on ? 1 : 0)
    }
}
