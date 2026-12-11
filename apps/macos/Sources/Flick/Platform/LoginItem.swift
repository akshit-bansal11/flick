import ServiceManagement

/// Start at login, through `SMAppService.mainApp`. Step 2.1 binds `sync` to `launch_at_startup`.
enum LoginItem {
    /// Registers or unregisters the app as a login item so it matches `wanted`. Does nothing when it already does.
    static func sync(wanted: Bool) throws {
        let enabled = SMAppService.mainApp.status == .enabled
        guard enabled != wanted else { return }
        if wanted {
            try SMAppService.mainApp.register()
        } else {
            try SMAppService.mainApp.unregister()
        }
    }
}
