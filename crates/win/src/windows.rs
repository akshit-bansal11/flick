//! Top-level application windows: list them in z-order, bring one to the front, or ask it to close.
//!
//! Used by the window switcher. These calls are cheap but touch every window; run them from
//! `spawn_blocking`.

use crate::error::WinError;
use crate::foreground::{exe_of_pid, window_pid};
use std::ffi::c_void;
use windows::Win32::Foundation::{HWND, LPARAM, WPARAM};
use windows::Win32::Graphics::Dwm::{DWMWA_CLOAKED, DwmGetWindowAttribute};
use windows::Win32::UI::Input::KeyboardAndMouse::{
    INPUT, INPUT_0, INPUT_MOUSE, MOUSE_EVENT_FLAGS, MOUSEINPUT, SendInput,
};
use windows::Win32::UI::WindowsAndMessaging::{
    EnumWindows, GWL_EXSTYLE, GWL_STYLE, GetWindowLongW, GetWindowTextLengthW, GetWindowTextW,
    IsIconic, IsWindow, PostMessageW, SW_RESTORE, SetForegroundWindow, ShowWindow, WM_CLOSE,
    WS_EX_APPWINDOW, WS_EX_TOOLWINDOW, WS_VISIBLE,
};
use windows::core::BOOL;

/// One switchable window.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WinInfo {
    /// Raw window handle.
    pub hwnd: isize,
    /// Window title.
    pub title: String,
    /// Executable file name (for example `notepad.exe`); empty when Windows will not say.
    pub exe: String,
    /// Whether the window is minimised.
    pub minimised: bool,
}

/// Whether a top-level window belongs in the switcher: visible, not cloaked (other virtual
/// desktops, suspended UWP frames), titled, and not a tool window unless it asks for a taskbar
/// button with `WS_EX_APPWINDOW`.
pub fn is_listable(style: u32, ex_style: u32, cloaked: bool, title: &str) -> bool {
    style & WS_VISIBLE.0 != 0
        && !cloaked
        && !title.trim().is_empty()
        && (ex_style & WS_EX_TOOLWINDOW.0 == 0 || ex_style & WS_EX_APPWINDOW.0 != 0)
}

unsafe extern "system" fn collect(hwnd: HWND, lparam: LPARAM) -> BOOL {
    // SAFETY: `lparam` is the `&mut Vec<HWND>` that `list_windows` passes to EnumWindows; it
    // outlives the enumeration, which calls back synchronously on this thread.
    let out = unsafe { &mut *(lparam.0 as *mut Vec<HWND>) };
    out.push(hwnd);
    BOOL(1)
}

fn title_of(h: HWND) -> String {
    // SAFETY: `buf` is a writable slice sized from the reported length (+1 for the NUL);
    // GetWindowTextW returns how many units it wrote, 0 for a stale handle.
    unsafe {
        let len = GetWindowTextLengthW(h);
        if len <= 0 {
            return String::new();
        }
        let mut buf = vec![0u16; len as usize + 1];
        let n = GetWindowTextW(h, &mut buf);
        String::from_utf16_lossy(&buf[..usize::try_from(n).unwrap_or(0)])
    }
}

fn cloaked(h: HWND) -> bool {
    let mut v = 0u32;
    // SAFETY: `v` is a live 4-byte value and the size passed matches it.
    unsafe {
        DwmGetWindowAttribute(
            h,
            DWMWA_CLOAKED,
            (&raw mut v).cast(),
            size_of::<u32>() as u32,
        )
    }
    .is_ok_and(|()| v != 0)
}

/// Switchable top-level windows in z-order (front first), excluding this process's own windows.
pub fn list_windows() -> Result<Vec<WinInfo>, WinError> {
    let mut hwnds: Vec<HWND> = Vec::new();
    // SAFETY: `collect` matches WNDENUMPROC and only pushes into `hwnds`, which outlives the call.
    unsafe { EnumWindows(Some(collect), LPARAM((&raw mut hwnds) as isize)) }
        .map_err(|e| WinError::os(e, "EnumWindows"))?;
    let own = std::process::id();
    let mut out = Vec::new();
    for h in hwnds {
        // SAFETY: style reads on a handle from EnumWindows; a window closed meanwhile reads 0.
        let (style, ex) = unsafe {
            (
                GetWindowLongW(h, GWL_STYLE) as u32,
                GetWindowLongW(h, GWL_EXSTYLE) as u32,
            )
        };
        if style & WS_VISIBLE.0 == 0 {
            continue;
        }
        let title = title_of(h);
        let pid = window_pid(h);
        if pid == own || !is_listable(style, ex, cloaked(h), &title) {
            continue;
        }
        out.push(WinInfo {
            hwnd: h.0 as isize,
            title,
            exe: exe_of_pid(pid).ok().flatten().unwrap_or_default(),
            // SAFETY: plain query on a window handle; stale handles return false.
            minimised: unsafe { IsIconic(h) }.as_bool(),
        });
    }
    Ok(out)
}

/// The handle, or `Failed("That window is gone.")` if it no longer names a window.
fn live(hwnd: isize) -> Result<HWND, WinError> {
    let h = HWND(hwnd as *mut c_void);
    // SAFETY: IsWindow accepts any value and only reports whether it names a window.
    if unsafe { IsWindow(Some(h)) }.as_bool() {
        Ok(h)
    } else {
        Err(WinError::Failed("That window is gone.".into()))
    }
}

/// Brings `hwnd` to the front, restoring it first if minimised. Errors if the window is gone or
/// Windows refuses the foreground change.
pub fn focus(hwnd: isize) -> Result<(), WinError> {
    let h = live(hwnd)?;
    // A zero-length mouse move counts as this process's last input, which is what Windows checks
    // before it lets a background process take the foreground. Unlike an Alt tap it cannot open
    // a menu in the target window.
    let nudge = [INPUT {
        r#type: INPUT_MOUSE,
        Anonymous: INPUT_0 {
            mi: MOUSEINPUT {
                dx: 0,
                dy: 0,
                mouseData: 0,
                dwFlags: MOUSE_EVENT_FLAGS(0),
                time: 0,
                dwExtraInfo: 0,
            },
        },
    }];
    // SAFETY: `h` names a window (checked above; a race only makes the calls fail). `nudge` is a
    // valid INPUT slice and the size argument matches INPUT.
    let ok = unsafe {
        if IsIconic(h).as_bool() {
            let _ = ShowWindow(h, SW_RESTORE);
        }
        SendInput(&nudge, size_of::<INPUT>() as i32);
        SetForegroundWindow(h).as_bool()
    };
    if ok {
        Ok(())
    } else {
        Err(WinError::Denied("bringing the window to the front".into()))
    }
}

/// Asks `hwnd` to close (posts `WM_CLOSE`; the app may still prompt to save).
pub fn close(hwnd: isize) -> Result<(), WinError> {
    let h = live(hwnd)?;
    // SAFETY: posting a parameterless message to a window handle; no pointers are passed.
    unsafe { PostMessageW(Some(h), WM_CLOSE, WPARAM(0), LPARAM(0)) }
        .map_err(|e| WinError::os(e, "PostMessageW(WM_CLOSE)"))
}

#[cfg(test)]
mod tests {
    use super::*;

    const V: u32 = WS_VISIBLE.0;

    #[test]
    fn listable_rules() {
        assert!(is_listable(V, 0, false, "Notepad"));
        assert!(!is_listable(0, 0, false, "Hidden"));
        assert!(!is_listable(V, 0, true, "Other desktop"));
        assert!(!is_listable(V, 0, false, "  "));
        assert!(!is_listable(V, WS_EX_TOOLWINDOW.0, false, "Palette"));
        assert!(is_listable(
            V,
            WS_EX_TOOLWINDOW.0 | WS_EX_APPWINDOW.0,
            false,
            "Tool with taskbar button"
        ));
    }

    #[test]
    fn stale_handle_is_gone() {
        assert!(matches!(focus(0), Err(WinError::Failed(_))));
        assert!(matches!(close(0), Err(WinError::Failed(_))));
    }

    #[test]
    #[ignore = "enumerates the real desktop"]
    fn lists_windows() {
        let all = list_windows().unwrap();
        assert!(all.iter().all(|w| !w.title.trim().is_empty()));
    }
}
