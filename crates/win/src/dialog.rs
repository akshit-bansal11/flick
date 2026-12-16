//! The native folder picker (`IFileOpenDialog` with `FOS_PICKFOLDERS`).

use crate::com::ComGuard;
use crate::error::WinError;
use std::ffi::{OsString, c_void};
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::path::{Path, PathBuf};
use windows::Win32::Foundation::{ERROR_CANCELLED, HWND};
use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, CoCreateInstance, CoTaskMemFree};
use windows::Win32::UI::Shell::{
    FOS_FORCEFILESYSTEM, FOS_PICKFOLDERS, FileOpenDialog, IFileOpenDialog, IShellItem,
    SHCreateItemFromParsingName, SIGDN_FILESYSPATH,
};
use windows::core::{HRESULT, PCWSTR};

/// A path from a wide string, cut at the first NUL; `None` when empty.
fn wide_to_path(wide: &[u16]) -> Option<PathBuf> {
    let len = wide.iter().position(|&c| c == 0).unwrap_or(wide.len());
    (len > 0).then(|| PathBuf::from(OsString::from_wide(&wide[..len])))
}

/// Shows the folder picker, modal to `owner` when given, opened at `start` when it exists.
/// Returns the chosen folder, or `Ok(None)` when the user cancels. Blocks until the dialog
/// closes and initialises COM (STA) on this thread: call it from `spawn_blocking`.
pub fn pick_folder(
    owner: Option<isize>,
    start: Option<&Path>,
) -> Result<Option<PathBuf>, WinError> {
    let _com = ComGuard::new()?;
    // SAFETY: COM is initialised (STA) by the guard for this thread and every interface is
    // released on drop before it. `wide` is NUL-terminated and outlives the parse call. The
    // owner handle is only passed through; a stale one makes Show fail, not crash. The display
    // name is CoTaskMem-allocated, copied before CoTaskMemFree, and freed exactly once.
    unsafe {
        let dialog: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER)
            .map_err(|e| WinError::os(e, "CoCreateInstance(FileOpenDialog)"))?;
        let opts = dialog
            .GetOptions()
            .map_err(|e| WinError::os(e, "IFileDialog::GetOptions"))?;
        dialog
            .SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM)
            .map_err(|e| WinError::os(e, "IFileDialog::SetOptions"))?;
        if let Some(start) = start.filter(|p| p.is_dir()) {
            let wide: Vec<u16> = start.as_os_str().encode_wide().chain(Some(0)).collect();
            // A start folder that does not parse just leaves the dialog at its default.
            if let Ok(item) =
                SHCreateItemFromParsingName::<_, _, IShellItem>(PCWSTR(wide.as_ptr()), None)
            {
                let _ = dialog.SetFolder(&item);
            }
        }
        let owner = owner.map(|h| HWND(h as *mut c_void));
        match dialog.Show(owner) {
            Ok(()) => {}
            Err(e) if e.code() == HRESULT::from_win32(ERROR_CANCELLED.0) => return Ok(None),
            Err(e) => return Err(WinError::os(e, "IFileDialog::Show")),
        }
        let item = dialog
            .GetResult()
            .map_err(|e| WinError::os(e, "IFileDialog::GetResult"))?;
        let name = item
            .GetDisplayName(SIGDN_FILESYSPATH)
            .map_err(|e| WinError::os(e, "IShellItem::GetDisplayName"))?;
        let path = wide_to_path(name.as_wide());
        CoTaskMemFree(Some(name.0 as *const c_void));
        path.map(Some)
            .ok_or_else(|| WinError::Failed("The chosen folder has no file-system path.".into()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn wide(s: &str) -> Vec<u16> {
        s.encode_utf16().collect()
    }

    #[test]
    fn wide_strings_become_paths() {
        let mut w = wide(r"C:\Users\me\Pictures");
        w.push(0);
        w.extend(wide("junk"));
        assert_eq!(
            wide_to_path(&w),
            Some(PathBuf::from(r"C:\Users\me\Pictures"))
        );
        assert_eq!(wide_to_path(&wide("D:\\")), Some(PathBuf::from("D:\\")));
        assert_eq!(wide_to_path(&[0, 65]), None);
        assert_eq!(wide_to_path(&[]), None);
    }

    #[test]
    #[ignore = "opens a modal dialog; an owner device check"]
    fn picks_a_folder() {
        let _ = pick_folder(None, Some(Path::new(r"C:\"))).unwrap();
    }
}
