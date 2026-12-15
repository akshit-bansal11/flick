//! Reading values the installer leaves in the registry.

use crate::error::WinError;
use windows::Win32::Foundation::{ERROR_FILE_NOT_FOUND, WIN32_ERROR};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_SZ, RegGetValueW};
use windows::core::HSTRING;

/// The `REG_SZ` value `value` under `HKEY_CURRENT_USER\<subkey>`; `None` when the key or the
/// value does not exist.
pub fn read_hkcu_string(subkey: &str, value: &str) -> Result<Option<String>, WinError> {
    let (sub, name) = (HSTRING::from(subkey), HSTRING::from(value));
    let fail = |rc: WIN32_ERROR| WinError::os(rc.to_hresult().into(), "RegGetValueW");
    let mut len = 0u32;
    // SAFETY: both names are NUL-terminated HSTRINGs that outlive the call; no data buffer is
    // passed, so only `len` (a live u32) is written: the value's size in bytes.
    let rc = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            &sub,
            &name,
            RRF_RT_REG_SZ,
            None,
            None,
            Some(&raw mut len),
        )
    };
    if rc == ERROR_FILE_NOT_FOUND {
        return Ok(None);
    }
    if rc.is_err() {
        return Err(fail(rc));
    }
    let mut buf = vec![0u16; (len as usize).div_ceil(2)];
    // SAFETY: `buf` is writable for `len` bytes (rounded up to whole u16s) and `len` says so;
    // both outlive the call.
    let rc = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            &sub,
            &name,
            RRF_RT_REG_SZ,
            None,
            Some(buf.as_mut_ptr().cast()),
            Some(&raw mut len),
        )
    };
    if rc == ERROR_FILE_NOT_FOUND {
        return Ok(None);
    }
    if rc.is_err() {
        return Err(fail(rc));
    }
    buf.truncate(len as usize / 2);
    while buf.last() == Some(&0) {
        buf.pop();
    }
    String::from_utf16(&buf)
        .map(Some)
        .map_err(|_| WinError::Failed(format!("{subkey}\\{value} is not valid UTF-16")))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn missing_value_is_none() {
        assert_eq!(
            read_hkcu_string(r"Software\NoSuchVendor-3f1c\NoSuchApp", "Nothing").unwrap(),
            None
        );
    }

    #[test]
    fn reads_a_known_string() {
        // Every Windows profile has this value.
        let v = read_hkcu_string(r"Control Panel\Desktop", "WheelScrollLines");
        assert!(v.is_ok_and(|v| v.is_some_and(|s| !s.is_empty())));
    }
}
