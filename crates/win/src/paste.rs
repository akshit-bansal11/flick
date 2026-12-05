//! Typing text into the app the user came from: clipboard write (kept out of clipboard history),
//! Ctrl+V, then Left presses to place the caret. Used by the paste outcome of snippets, emoji and
//! clipboard history. These functions sleep and send input; call them from `spawn_blocking`.

use crate::clipboard;
use crate::error::WinError;
use crate::uia::key;
use std::time::{Duration, Instant};
use windows::Win32::UI::Input::KeyboardAndMouse::{
    INPUT, SendInput, VIRTUAL_KEY, VK_CONTROL, VK_LEFT, VK_LWIN, VK_MENU, VK_RWIN, VK_SHIFT, VK_V,
};
use windows::Win32::UI::WindowsAndMessaging::GetForegroundWindow;

const POLL_MS: u64 = 15;

/// Gives focus back to a window recorded earlier with [`crate::foreground::foreground_window`],
/// for when Windows did not return focus on its own after the launcher hid.
pub use crate::windows::focus as restore_foreground;

/// Key events for a paste: release held Alt, Shift and Win (Shift would turn the Left presses
/// into a selection), Ctrl+V, then `caret_back` Left presses. Each entry is `(key, released)`.
pub fn paste_sequence(caret_back: usize) -> Vec<(VIRTUAL_KEY, bool)> {
    let mut v: Vec<(VIRTUAL_KEY, bool)> = [VK_MENU, VK_SHIFT, VK_LWIN, VK_RWIN]
        .into_iter()
        .map(|k| (k, true))
        .collect();
    v.extend([
        (VK_CONTROL, false),
        (VK_V, false),
        (VK_V, true),
        (VK_CONTROL, true),
    ]);
    for _ in 0..caret_back {
        v.extend([(VK_LEFT, false), (VK_LEFT, true)]);
    }
    v
}

/// Puts `text` on the clipboard (marked to stay out of clipboard history and cloud sync), sends
/// Ctrl+V to the foreground window, then moves the caret `caret_back` characters left. The text
/// is never logged.
pub fn paste_text(text: &str, caret_back: usize) -> Result<(), WinError> {
    clipboard::write_text(text)?;
    let inputs: Vec<INPUT> = paste_sequence(caret_back)
        .into_iter()
        .map(|(vk, up)| key(vk, up))
        .collect();
    // SAFETY: `inputs` is a valid slice of INPUT and the size argument is size_of::<INPUT>().
    let sent = unsafe { SendInput(&inputs, size_of::<INPUT>() as i32) };
    if (sent as usize) < inputs.len() {
        return Err(WinError::Unavailable("SendInput blocked".into()));
    }
    Ok(())
}

/// Waits until a window other than `away_from` (the launcher) is in the foreground. Returns
/// `false` if that did not happen within `timeout`; the caller then uses [`restore_foreground`].
pub fn wait_for_foreground_change(away_from: isize, timeout: Duration) -> bool {
    let end = Instant::now() + timeout;
    loop {
        // SAFETY: GetForegroundWindow takes no input; null is checked below.
        let now = unsafe { GetForegroundWindow() }.0 as isize;
        if now != 0 && now != away_from {
            return true;
        }
        if Instant::now() >= end {
            return false;
        }
        std::thread::sleep(Duration::from_millis(POLL_MS));
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn paste_sequence_releases_modifiers_pastes_then_moves_left() {
        let s = paste_sequence(2);
        assert_eq!(s.len(), 4 + 4 + 4);
        assert!(s[..4].iter().all(|k| k.1));
        assert_eq!(
            s[4..8],
            [
                (VK_CONTROL, false),
                (VK_V, false),
                (VK_V, true),
                (VK_CONTROL, true)
            ]
        );
        assert_eq!(
            s[8..],
            [
                (VK_LEFT, false),
                (VK_LEFT, true),
                (VK_LEFT, false),
                (VK_LEFT, true)
            ]
        );
        assert_eq!(paste_sequence(0).len(), 8);
    }

    #[test]
    #[ignore = "depends on the real foreground window"]
    fn foreground_wait_times_out_when_nothing_changes() {
        let fg = crate::foreground::foreground_window();
        // With no window at all (fg == 0) any non-zero foreground counts as a change, so only
        // check the timeout when there is a foreground window to stay on.
        if fg != 0 {
            assert!(!wait_for_foreground_change(fg, Duration::from_millis(30)));
        }
    }
}
