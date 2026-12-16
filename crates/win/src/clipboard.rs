//! Clipboard text access (CF_UNICODETEXT) and the clipboard-history exclusion checks.
//!
//! ponytail: only text is saved and restored; images, files and other formats are not preserved.
//! Upgrade path: enumerate formats with EnumClipboardFormats and copy each handle.

use crate::error::WinError;
use windows::Win32::Foundation::{GlobalFree, HANDLE, HGLOBAL};
use windows::Win32::System::DataExchange::{
    CloseClipboard, EmptyClipboard, GetClipboardData, GetClipboardOwner,
    GetClipboardSequenceNumber, IsClipboardFormatAvailable, OpenClipboard,
    RegisterClipboardFormatW, SetClipboardData,
};
use windows::Win32::System::Memory::{
    GMEM_MOVEABLE, GlobalAlloc, GlobalLock, GlobalSize, GlobalUnlock,
};
use windows::core::PCWSTR;

/// Clipboard format id of UTF-16 text (avoids the Win32_System_Ole feature).
const CF_UNICODETEXT: u32 = 13;

const OPEN_TRIES: u32 = 8;

/// Counter that changes whenever the clipboard content changes.
pub fn sequence_number() -> u32 {
    // SAFETY: no arguments, no pointers.
    unsafe { GetClipboardSequenceNumber() }
}

struct Open;

impl Open {
    fn new() -> Result<Self, WinError> {
        let mut last = None;
        for _ in 0..OPEN_TRIES {
            // SAFETY: null owner window is allowed; paired with CloseClipboard in Drop on success.
            match unsafe { OpenClipboard(None) } {
                Ok(()) => return Ok(Self),
                Err(e) => last = Some(e),
            }
            std::thread::sleep(std::time::Duration::from_millis(15));
        }
        Err(last.map_or(WinError::Cancelled, |e| WinError::os(e, "OpenClipboard")))
    }
}

impl Drop for Open {
    fn drop(&mut self) {
        // SAFETY: the clipboard was opened by this guard on this thread.
        let _ = unsafe { CloseClipboard() };
    }
}

/// Current clipboard text, or `None` if it holds no text.
pub fn read_text() -> Result<Option<String>, WinError> {
    let _open = Open::new()?;
    // SAFETY: clipboard is open; the returned handle is owned by the clipboard and only read.
    let h = match unsafe { GetClipboardData(CF_UNICODETEXT) } {
        Ok(h) if !h.is_invalid() => h,
        _ => return Ok(None),
    };
    let g = HGLOBAL(h.0);
    // SAFETY: g is a movable global block from the clipboard; locked, read only within its
    // GlobalSize (a missing NUL cannot run past the block), unlocked.
    unsafe {
        let p = GlobalLock(g) as *const u16;
        if p.is_null() {
            return Ok(None);
        }
        let max = GlobalSize(g) / 2;
        let all = std::slice::from_raw_parts(p, max);
        let len = all.iter().position(|&c| c == 0).unwrap_or(max);
        let s = String::from_utf16_lossy(&all[..len]);
        let _ = GlobalUnlock(g);
        Ok(Some(s))
    }
}

/// Id of the registered clipboard format `name` (registering it if needed); 0 on failure.
fn format_id(name: &str) -> u32 {
    let wide: Vec<u16> = name.encode_utf16().chain(Some(0)).collect();
    // SAFETY: `wide` is NUL-terminated and outlives the call.
    unsafe { RegisterClipboardFormatW(PCWSTR(wide.as_ptr())) }
}

/// A clipboard-history format found on the clipboard, as Microsoft Learn "Clipboard Formats",
/// section "Cloud Clipboard and Clipboard History Formats", defines them.
/// `CanUploadToCloudClipboard` is left out: it only affects sync, never the local history.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ExclusionFormat {
    /// `ExcludeClipboardContentFromMonitorProcessing` is present; any data excludes the item.
    ExcludeFromMonitorProcessing,
    /// `CanIncludeInClipboardHistory` is present with this DWORD (`None` if unreadable).
    /// Zero excludes the item; one asks for inclusion.
    CanIncludeInClipboardHistory(Option<u32>),
}

/// Whether the formats found mark the clipboard item as not for clipboard history.
pub fn is_excluded(formats: &[ExclusionFormat]) -> bool {
    formats.iter().any(|f| {
        matches!(
            f,
            ExclusionFormat::ExcludeFromMonitorProcessing
                | ExclusionFormat::CanIncludeInClipboardHistory(Some(0))
        )
    })
}

/// Little-endian DWORD at the start of the open clipboard's data in format `fmt`.
///
/// # Safety
/// The clipboard must be open on this thread.
unsafe fn read_dword(fmt: u32) -> Option<u32> {
    // SAFETY: the clipboard is open (caller contract); the handle is owned by the clipboard,
    // locked, read only within its GlobalSize, and unlocked.
    unsafe {
        let h = GetClipboardData(fmt).ok().filter(|h| !h.is_invalid())?;
        let g = HGLOBAL(h.0);
        let p = GlobalLock(g) as *const u8;
        if p.is_null() {
            return None;
        }
        let v = if GlobalSize(g) >= 4 {
            let mut b = [0u8; 4];
            std::ptr::copy_nonoverlapping(p, b.as_mut_ptr(), 4);
            Some(u32::from_le_bytes(b))
        } else {
            None
        };
        let _ = GlobalUnlock(g);
        v
    }
}

/// Whether the current clipboard item asked to be kept out of clipboard history (password
/// managers do this). When the clipboard cannot be opened the answer is `true`: an item that
/// cannot be checked is not recorded.
pub fn excluded_from_history() -> bool {
    let Ok(_open) = Open::new() else {
        return true;
    };
    let mut found = Vec::new();
    let monitor = format_id("ExcludeClipboardContentFromMonitorProcessing");
    let history = format_id("CanIncludeInClipboardHistory");
    // SAFETY: plain format queries; the clipboard is open for the data read.
    unsafe {
        if monitor != 0 && IsClipboardFormatAvailable(monitor).is_ok() {
            found.push(ExclusionFormat::ExcludeFromMonitorProcessing);
        }
        if history != 0 && IsClipboardFormatAvailable(history).is_ok() {
            found.push(ExclusionFormat::CanIncludeInClipboardHistory(read_dword(
                history,
            )));
        }
    }
    is_excluded(&found)
}

/// Executable file name of the clipboard owner (the app that last copied), if Windows says.
pub fn owner_exe() -> Option<String> {
    // SAFETY: no arguments; a null owner is filtered out below.
    let h = unsafe { GetClipboardOwner() }
        .ok()
        .filter(|h| !h.0.is_null())?;
    crate::foreground::exe_of_pid(crate::foreground::window_pid(h))
        .ok()
        .flatten()
}

/// Puts `data` on the open clipboard under the registered format `name`.
///
/// # Safety
/// The clipboard must be open on this thread and already emptied by the caller.
unsafe fn set_registered(name: &str, data: &[u8]) {
    let fmt = format_id(name);
    // SAFETY: the block is sized for `data`, written while locked, and freed unless
    // SetClipboardData takes ownership.
    unsafe {
        if fmt == 0 {
            return;
        }
        let Ok(g) = GlobalAlloc(GMEM_MOVEABLE, data.len().max(1)) else {
            return;
        };
        let p = GlobalLock(g) as *mut u8;
        if p.is_null() {
            let _ = GlobalFree(Some(g));
            return;
        }
        std::ptr::copy_nonoverlapping(data.as_ptr(), p, data.len());
        let _ = GlobalUnlock(g);
        if SetClipboardData(fmt, Some(HANDLE(g.0))).is_err() {
            let _ = GlobalFree(Some(g));
        }
    }
}

/// Replace the clipboard content with `text`, marked so clipboard history, cloud clipboard and
/// clipboard monitors skip it (the app only writes back restores; they must not leave new copies).
pub fn write_text(text: &str) -> Result<(), WinError> {
    let mut wide: Vec<u16> = text.encode_utf16().collect();
    wide.push(0);
    let bytes = wide.len() * 2;
    let _open = Open::new()?;
    // SAFETY: clipboard is open. The block is sized for `wide`, written while locked, and freed
    // here unless SetClipboardData succeeds (then the clipboard owns it).
    unsafe {
        let g = GlobalAlloc(GMEM_MOVEABLE, bytes).map_err(|e| WinError::os(e, "GlobalAlloc"))?;
        let p = GlobalLock(g) as *mut u16;
        if p.is_null() {
            let _ = GlobalFree(Some(g));
            return Err(WinError::Unavailable("GlobalLock".into()));
        }
        std::ptr::copy_nonoverlapping(wide.as_ptr(), p, wide.len());
        let _ = GlobalUnlock(g);
        // Empty only once the block is ready, so an allocation failure keeps the old clipboard.
        if let Err(e) = EmptyClipboard() {
            let _ = GlobalFree(Some(g));
            return Err(WinError::os(e, "EmptyClipboard"));
        }
        if let Err(e) = SetClipboardData(CF_UNICODETEXT, Some(HANDLE(g.0))) {
            let _ = GlobalFree(Some(g));
            return Err(WinError::os(e, "SetClipboardData"));
        }
        set_registered("ExcludeClipboardContentFromMonitorProcessing", &[0]);
        set_registered("CanIncludeInClipboardHistory", &0u32.to_le_bytes());
        set_registered("CanUploadToCloudClipboard", &0u32.to_le_bytes());
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn exclusion_follows_the_documented_values() {
        use ExclusionFormat::*;
        assert!(!is_excluded(&[]));
        assert!(is_excluded(&[ExcludeFromMonitorProcessing]));
        assert!(is_excluded(&[CanIncludeInClipboardHistory(Some(0))]));
        assert!(!is_excluded(&[CanIncludeInClipboardHistory(Some(1))]));
        assert!(!is_excluded(&[CanIncludeInClipboardHistory(None)]));
        assert!(is_excluded(&[
            CanIncludeInClipboardHistory(Some(1)),
            ExcludeFromMonitorProcessing
        ]));
    }

    #[test]
    #[ignore = "touches the real clipboard"]
    fn own_writes_are_excluded() {
        let before = read_text().unwrap();
        write_text("launcher-test").unwrap();
        assert!(excluded_from_history());
        write_text(before.as_deref().unwrap_or("")).unwrap();
    }

    #[test]
    #[ignore = "touches the real clipboard"]
    fn round_trip_restores() {
        let before = read_text().unwrap();
        write_text("launcher-test").unwrap();
        assert_eq!(read_text().unwrap().as_deref(), Some("launcher-test"));
        write_text(before.as_deref().unwrap_or("")).unwrap();
        assert_eq!(
            read_text().unwrap().unwrap_or_default(),
            before.unwrap_or_default()
        );
    }
}
