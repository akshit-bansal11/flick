//! Windows dark mode switch: the two HKCU `Themes\Personalize` values the Settings app writes
//! (`AppsUseLightTheme`, `SystemUsesLightTheme`), then a `WM_SETTINGCHANGE` "ImmersiveColorSet"
//! broadcast so open windows repaint. The broadcast can wait on slow windows; call from
//! `spawn_blocking`.

use crate::dwm::system_prefers_dark;
use crate::error::WinError;
use windows::Win32::Foundation::{LPARAM, WPARAM};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, REG_DWORD, RegSetKeyValueW};
use windows::Win32::UI::WindowsAndMessaging::{
    HWND_BROADCAST, SMTO_ABORTIFHUNG, SendMessageTimeoutW, WM_SETTINGCHANGE,
};
use windows::core::{PCWSTR, w};

/// Per-window wait of the settings broadcast.
const BROADCAST_TIMEOUT_MS: u32 = 200;

/// What to do with dark mode.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DarkMode {
    /// Turn dark mode on.
    On,
    /// Turn dark mode off.
    Off,
    /// Flip the current state.
    Toggle,
}

/// The `...UsesLightTheme` DWORD to write: 0 for dark, 1 for light.
pub fn toggle_value(mode: DarkMode, currently_dark: bool) -> u32 {
    let dark = match mode {
        DarkMode::On => true,
        DarkMode::Off => false,
        DarkMode::Toggle => !currently_dark,
    };
    u32::from(!dark)
}

fn write_dword(name: PCWSTR, value: u32) -> Result<(), WinError> {
    // SAFETY: the key and value names are static NUL-terminated strings and `value` is a live
    // 4-byte DWORD whose size is passed.
    unsafe {
        RegSetKeyValueW(
            HKEY_CURRENT_USER,
            w!(r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"),
            name,
            REG_DWORD.0,
            Some((&raw const value).cast()),
            size_of::<u32>() as u32,
        )
    }
    .ok()
    .map_err(|e| WinError::os(e, "RegSetKeyValueW(Themes\\Personalize)"))
}

/// Applies `mode` to apps and the system (taskbar, Start) and tells open windows. Returns whether
/// dark mode is now on.
pub fn set_dark_mode(mode: DarkMode) -> Result<bool, WinError> {
    let value = toggle_value(mode, system_prefers_dark());
    write_dword(w!("AppsUseLightTheme"), value)?;
    write_dword(w!("SystemUsesLightTheme"), value)?;
    // SAFETY: lparam points at a static NUL-terminated string that outlives the call; the result
    // pointer is omitted. A hung window is skipped (SMTO_ABORTIFHUNG) instead of blocking.
    let _ = unsafe {
        SendMessageTimeoutW(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            WPARAM(0),
            LPARAM(w!("ImmersiveColorSet").as_ptr() as isize),
            SMTO_ABORTIFHUNG,
            BROADCAST_TIMEOUT_MS,
            None,
        )
    };
    Ok(value == 0)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn toggle_value_mapping() {
        assert_eq!(toggle_value(DarkMode::On, false), 0);
        assert_eq!(toggle_value(DarkMode::On, true), 0);
        assert_eq!(toggle_value(DarkMode::Off, true), 1);
        assert_eq!(toggle_value(DarkMode::Off, false), 1);
        assert_eq!(toggle_value(DarkMode::Toggle, true), 1);
        assert_eq!(toggle_value(DarkMode::Toggle, false), 0);
    }
}
