//! Shell folders and shortcut targets for the recent-files feature.

use crate::com::ComGuard;
use crate::error::WinError;
use std::ffi::OsString;
use std::os::windows::ffi::{OsStrExt, OsStringExt};
use std::path::{Path, PathBuf};
use windows::Win32::System::Com::{
    CLSCTX_INPROC_SERVER, CoCreateInstance, CoTaskMemFree, IPersistFile, STGM_READ,
};
use windows::Win32::UI::Shell::{
    FOLDERID_Recent, IShellLinkW, KF_FLAG_DEFAULT, SHGetKnownFolderPath, ShellLink,
};
use windows::core::{Interface, PCWSTR};

/// The user's Recent folder (`%APPDATA%\Microsoft\Windows\Recent`), where Windows keeps a `.lnk`
/// per recently opened file.
pub fn recent_dir() -> Result<PathBuf, WinError> {
    // SAFETY: the GUID is a static; on success the returned string is NUL-terminated,
    // CoTaskMem-allocated, copied here and freed exactly once.
    unsafe {
        let p = SHGetKnownFolderPath(&FOLDERID_Recent, KF_FLAG_DEFAULT, None)
            .map_err(|e| WinError::os(e, "SHGetKnownFolderPath(Recent)"))?;
        let s = p.to_string();
        CoTaskMemFree(Some(p.0 as *const _));
        s.map(PathBuf::from)
            .map_err(|_| WinError::Failed("Recent folder path is not valid UTF-16".into()))
    }
}

/// Target path of the shortcut `lnk`, read from the link file without resolving (no search, no
/// UI). `None` when the file cannot be loaded or the link has no file-system target. Initialises
/// COM; call from `spawn_blocking`.
pub fn lnk_target(lnk: &Path) -> Option<PathBuf> {
    let _com = ComGuard::new().ok()?;
    let wide: Vec<u16> = lnk.as_os_str().encode_wide().chain(Some(0)).collect();
    let mut buf = vec![0u16; 1024];
    // SAFETY: COM is initialised by the guard and the interfaces are released on drop. `wide` is
    // NUL-terminated and outlives Load; `buf` is a writable slice whose length GetPath receives;
    // the find-data pointer may be null.
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER).ok()?;
        let file: IPersistFile = link.cast().ok()?;
        file.Load(PCWSTR(wide.as_ptr()), STGM_READ).ok()?;
        link.GetPath(&mut buf, std::ptr::null_mut(), 0).ok()?;
    }
    let len = buf.iter().position(|&c| c == 0).unwrap_or(buf.len());
    (len > 0).then(|| PathBuf::from(OsString::from_wide(&buf[..len])))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    #[ignore = "reads the real user profile"]
    fn recent_dir_exists_and_links_resolve() {
        let dir = recent_dir().unwrap();
        assert!(dir.is_dir());
        let first = std::fs::read_dir(&dir)
            .unwrap()
            .filter_map(Result::ok)
            .map(|e| e.path())
            .find(|p| p.extension().is_some_and(|x| x == "lnk"));
        if let Some(lnk) = first {
            let _ = lnk_target(&lnk);
        }
        assert!(lnk_target(Path::new(r"C:\no\such.lnk")).is_none());
    }
}
