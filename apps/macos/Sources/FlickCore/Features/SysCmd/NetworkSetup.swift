import Foundation

/// Reads `networksetup` output.
public enum NetworkSetup {
    /// The device name (such as `en0`) of the Wi-Fi port in `networksetup -listallhardwareports` output, or `nil`
    /// when the Mac has none.
    public static func wifiDevice(_ text: String) -> String? {
        var inWifi = false
        for line in text.split(whereSeparator: \.isNewline) {
            if line.hasPrefix("Hardware Port:") {
                let port = line.dropFirst("Hardware Port:".count).trimmingCharacters(in: .whitespaces)
                inWifi = port == "Wi-Fi" || port == "AirPort"
            } else if inWifi, line.hasPrefix("Device:") {
                let device = line.dropFirst("Device:".count).trimmingCharacters(in: .whitespaces)
                return device.isEmpty ? nil : device
            }
        }
        return nil
    }
}
