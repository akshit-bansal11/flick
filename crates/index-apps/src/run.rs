//! Typed commands, run the way Win+R does: a program name, a path, a URL or a shell location,
//! optionally followed by arguments.

use std::collections::HashSet;
use std::path::Path;

use windows::Win32::System::Registry::{HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE};

use crate::AppsError;
use crate::extra::{expand_env, open, subkeys};
use crate::launch::{LaunchKind, Target, shell_execute};

const APP_PATHS: &str = r"Software\Microsoft\Windows\CurrentVersion\App Paths";
/// Types Windows runs by name with the extension left out.
const BARE_EXTS: [&str; 4] = ["exe", "com", "bat", "cmd"];
/// Types that run by name only when the extension is typed (`services.msc`).
const FULL_EXTS: [&str; 2] = ["msc", "cpl"];

/// Splits a typed command into the file to open and its arguments. A quoted first word is the file.
/// Otherwise the longest leading part that `exists` as a path is, so a path with spaces needs no
/// quotes and a stray `C:\Program` never wins over `C:\Program Files\...`. Else the first word is.
pub fn split_command(text: &str, exists: impl Fn(&Path) -> bool) -> (&str, &str) {
    let t = text.trim();
    if let Some((file, args)) = t.strip_prefix('"').and_then(|r| r.split_once('"')) {
        return (file.trim(), args.trim());
    }
    if t.contains(['\\', '/']) {
        let path_end = std::iter::once(t.len())
            .chain(t.rmatch_indices(char::is_whitespace).map(|(i, _)| i))
            .find(|&i| Path::new(&t[..i]).is_absolute() && exists(Path::new(&t[..i])));
        if let Some(i) = path_end {
            return (&t[..i], t[i..].trim());
        }
    }
    match t.find(char::is_whitespace) {
        Some(i) => (&t[..i], t[i..].trim()),
        None => (t, ""),
    }
}

/// Runs a typed command from the user's profile folder, with `%NAME%` variables expanded. Needs COM
/// on the calling thread and blocks until Windows has found the program or refused, so call it in
/// `spawn_blocking`.
pub fn run_typed(text: &str, how: LaunchKind) -> Result<(), AppsError> {
    let text = expand_env(text);
    let (file, args) = split_command(&text, Path::exists);
    let home = std::env::var("USERPROFILE").ok();
    shell_execute(
        &Target {
            file,
            args: (!args.is_empty()).then_some(args),
            dir: home.as_deref(),
        },
        how.verb(),
        file,
        false,
    )
}

/// Lowercase names Windows can run without a path: the files in the `PATH` folders and the
/// registered App Paths. Network folders are skipped, they can stall. Reads the disk and registry.
pub fn known_commands() -> HashSet<String> {
    let mut out = HashSet::new();
    let path = std::env::var_os("PATH").unwrap_or_default();
    for dir in std::env::split_paths(&path) {
        if !dir.is_absolute() || dir.to_string_lossy().starts_with(r"\\") {
            continue;
        }
        let Ok(files) = std::fs::read_dir(&dir) else {
            continue;
        };
        for f in files.filter_map(Result::ok) {
            add_name(&mut out, &f.file_name().to_string_lossy());
        }
    }
    for root in [HKEY_CURRENT_USER, HKEY_LOCAL_MACHINE] {
        if let Some(key) = open(root, APP_PATHS) {
            for name in subkeys(&key) {
                add_name(&mut out, &name);
            }
        }
    }
    out
}

/// Adds a runnable file name, and its name without the extension where Windows accepts that.
fn add_name(out: &mut HashSet<String>, file: &str) {
    let file = file.to_lowercase();
    let Some((stem, ext)) = file.rsplit_once('.') else {
        return;
    };
    if BARE_EXTS.contains(&ext) {
        out.insert(stem.to_owned());
    } else if !FULL_EXTS.contains(&ext) {
        return;
    }
    out.insert(file);
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn splits_like_the_run_box() {
        let there = |p: &Path| {
            [r"C:\Program", r"C:\Program Files\App\a.exe", r"C:\My Docs"]
                .iter()
                .any(|s| Path::new(s) == p)
        };
        for (text, want) in [
            ("pwsh", ("pwsh", "")),
            ("  pwsh -NoLogo  -c ls ", ("pwsh", "-NoLogo  -c ls")),
            (
                r#""C:\a b\x.exe" /s "q r""#,
                (r"C:\a b\x.exe", r#"/s "q r""#),
            ),
            (
                r"C:\Program Files\App\a.exe --new",
                (r"C:\Program Files\App\a.exe", "--new"),
            ),
            (r"C:\My Docs", (r"C:\My Docs", "")),
            (r"C:\gone\x.exe -a", (r"C:\gone\x.exe", "-a")),
            ("https://example.com/a", ("https://example.com/a", "")),
            ("shell:startup", ("shell:startup", "")),
            ("code .", ("code", ".")),
            ("", ("", "")),
        ] {
            assert_eq!(split_command(text, there), want, "{text}");
        }
    }

    #[test]
    fn names_keep_or_drop_the_extension() {
        let mut s = HashSet::new();
        for f in ["Pwsh.EXE", "services.msc", "readme.txt", "noext"] {
            add_name(&mut s, f);
        }
        let mut got: Vec<_> = s.into_iter().collect();
        got.sort();
        assert_eq!(got, ["pwsh", "pwsh.exe", "services.msc"]);
    }

    #[test]
    fn windows_tools_are_known() {
        let k = known_commands();
        for name in ["cmd", "notepad", "services.msc"] {
            assert!(k.contains(name), "{name}");
        }
    }

    #[test]
    fn a_missing_program_is_reported_as_not_found() {
        let _com = crate::com::ComGuard::new().unwrap();
        let err = run_typed("flick-no-such-program-1 --x", LaunchKind::Normal).unwrap_err();
        assert!(err.is_not_found(), "{err:?}");
    }
}
