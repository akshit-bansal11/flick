//! Clipboard change notifications for the clipboard history feature.
//!
//! A message-only window on its own thread registers with `AddClipboardFormatListener` and calls
//! back on every `WM_CLIPBOARDUPDATE`. Stopping (or dropping) the watcher removes the listener,
//! destroys the window and joins the thread, so nothing is left running.

use crate::error::WinError;
use std::cell::RefCell;
use std::sync::mpsc::{SyncSender, sync_channel};
use std::thread::JoinHandle;
use windows::Win32::Foundation::{
    ERROR_CLASS_ALREADY_EXISTS, GetLastError, HINSTANCE, HWND, LPARAM, LRESULT, WPARAM,
};
use windows::Win32::System::DataExchange::{
    AddClipboardFormatListener, RemoveClipboardFormatListener,
};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Threading::GetCurrentThreadId;
use windows::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW, GetMessageW, HWND_MESSAGE,
    MSG, PostThreadMessageW, RegisterClassW, WINDOW_EX_STYLE, WINDOW_STYLE, WM_CLIPBOARDUPDATE,
    WM_QUIT, WNDCLASSW,
};
use windows::core::w;

/// The change callback.
type OnChange = Box<dyn Fn() + Send>;

thread_local! {
    /// Callback of the watcher whose window lives on this thread (one window per thread).
    static ON_CHANGE: RefCell<Option<OnChange>> = const { RefCell::new(None) };
}

/// Calls a callback whenever the clipboard content changes, until stopped or dropped.
pub struct ClipboardWatcher {
    thread_id: u32,
    join: Option<JoinHandle<()>>,
}

impl ClipboardWatcher {
    /// Starts watching. `on_change` runs on the watcher thread for every clipboard change; keep
    /// it short (hand work to another thread) and never drop the watcher from inside it.
    pub fn start(on_change: Box<dyn Fn() + Send>) -> Result<Self, WinError> {
        let (ready_tx, ready_rx) = sync_channel(1);
        let join = std::thread::Builder::new()
            .name("clipboard-watch".into())
            .spawn(move || run(on_change, &ready_tx))
            .map_err(|e| WinError::Failed(format!("clipboard watcher thread: {e}")))?;
        match ready_rx.recv() {
            Ok(Ok(thread_id)) => Ok(Self {
                thread_id,
                join: Some(join),
            }),
            Ok(Err(e)) => {
                let _ = join.join();
                Err(e)
            }
            Err(_) => {
                let _ = join.join();
                Err(WinError::Failed(
                    "clipboard watcher thread ended during start".into(),
                ))
            }
        }
    }

    /// Stops watching and waits for the watcher thread to exit.
    pub fn stop(mut self) {
        self.shutdown();
    }

    fn shutdown(&mut self) {
        let Some(join) = self.join.take() else {
            return;
        };
        // SAFETY: posts a parameterless message to the watcher thread, whose queue exists since
        // it created its window before reporting the id. A failure means it already exited.
        let _ = unsafe { PostThreadMessageW(self.thread_id, WM_QUIT, WPARAM(0), LPARAM(0)) };
        let _ = join.join();
    }
}

impl Drop for ClipboardWatcher {
    fn drop(&mut self) {
        self.shutdown();
    }
}

unsafe extern "system" fn wndproc(hwnd: HWND, msg: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if msg == WM_CLIPBOARDUPDATE {
        // A panic must not unwind into user32; the callback is skipped instead.
        let _ = std::panic::catch_unwind(|| {
            ON_CHANGE.with(|c| {
                if let Some(f) = c.borrow().as_ref() {
                    f();
                }
            });
        });
        return LRESULT(0);
    }
    // SAFETY: forwards an unhandled message unchanged to the default procedure.
    unsafe { DefWindowProcW(hwnd, msg, wparam, lparam) }
}

/// The message-only window; removes the listener and destroys the window on drop.
struct Window(HWND);

impl Window {
    fn create() -> Result<Self, WinError> {
        let class = w!("ClipboardWatcherWindow");
        // SAFETY: GetModuleHandleW(None) returns this module's handle without a reference count.
        // `wc` and the static class name outlive RegisterClassW; a second registration from a
        // later watcher fails with ERROR_CLASS_ALREADY_EXISTS, which is fine.
        unsafe {
            let module = GetModuleHandleW(None).map_err(|e| WinError::os(e, "GetModuleHandleW"))?;
            let hinstance = HINSTANCE::from(module);
            let wc = WNDCLASSW {
                lpfnWndProc: Some(wndproc),
                hInstance: hinstance,
                lpszClassName: class,
                ..Default::default()
            };
            if RegisterClassW(&raw const wc) == 0 && GetLastError() != ERROR_CLASS_ALREADY_EXISTS {
                return Err(WinError::Failed("RegisterClassW failed".into()));
            }
            let hwnd = CreateWindowExW(
                WINDOW_EX_STYLE(0),
                class,
                w!(""),
                WINDOW_STYLE(0),
                0,
                0,
                0,
                0,
                Some(HWND_MESSAGE),
                None,
                Some(hinstance),
                None,
            )
            .map_err(|e| WinError::os(e, "CreateWindowExW(message-only)"))?;
            let window = Self(hwnd);
            AddClipboardFormatListener(hwnd)
                .map_err(|e| WinError::os(e, "AddClipboardFormatListener"))?;
            Ok(window)
        }
    }
}

impl Drop for Window {
    fn drop(&mut self) {
        // SAFETY: the window was created on this thread and is destroyed exactly once here;
        // removing a listener that was never added just fails.
        unsafe {
            let _ = RemoveClipboardFormatListener(self.0);
            let _ = DestroyWindow(self.0);
        }
    }
}

fn run(on_change: OnChange, ready: &SyncSender<Result<u32, WinError>>) {
    let window = match Window::create() {
        Ok(w) => w,
        Err(e) => {
            let _ = ready.send(Err(e));
            return;
        }
    };
    ON_CHANGE.with(|c| *c.borrow_mut() = Some(on_change));
    // SAFETY: no arguments.
    let thread_id = unsafe { GetCurrentThreadId() };
    if ready.send(Ok(thread_id)).is_ok() {
        let mut msg = MSG::default();
        // SAFETY: `msg` outlives each call; 0 means WM_QUIT and -1 an error, both end the loop.
        while unsafe { GetMessageW(&raw mut msg, None, 0, 0) }.0 > 0 {
            // SAFETY: `msg` was just filled by GetMessageW.
            unsafe { DispatchMessageW(&raw const msg) };
        }
    }
    drop(window);
    ON_CHANGE.with(|c| *c.borrow_mut() = None);
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Arc;
    use std::sync::atomic::{AtomicUsize, Ordering};

    #[test]
    fn start_then_stop_joins() {
        let w = ClipboardWatcher::start(Box::new(|| {})).unwrap();
        w.stop();
        // A second watcher works after the first one is gone (class reuse, no leftover thread).
        drop(ClipboardWatcher::start(Box::new(|| {})).unwrap());
    }

    #[test]
    #[ignore = "touches the real clipboard"]
    fn sees_a_copy() {
        let hits = Arc::new(AtomicUsize::new(0));
        let h = hits.clone();
        let w = ClipboardWatcher::start(Box::new(move || {
            h.fetch_add(1, Ordering::SeqCst);
        }))
        .unwrap();
        let before = crate::clipboard::read_text().unwrap();
        crate::clipboard::write_text("launcher-test").unwrap();
        for _ in 0..50 {
            if hits.load(Ordering::SeqCst) > 0 {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(20));
        }
        crate::clipboard::write_text(before.as_deref().unwrap_or("")).unwrap();
        w.stop();
        assert!(hits.load(Ordering::SeqCst) > 0);
    }
}
