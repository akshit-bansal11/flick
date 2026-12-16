//! Capture files: unique names that never overwrite, and the capture-folder rules.

use std::fs::{File, OpenOptions};
use std::io;
use std::path::{Component, Path, PathBuf, Prefix};

/// Name stems tried per second: the bare stem, then `-1` to `-99`.
const MAX_TRIES: u32 = 100;

/// `YYYYMMDD-HHMMSS` from local `[year, month, day, hour, minute, second]`.
pub fn stamp([y, mo, d, h, mi, s]: [u32; 6]) -> String {
    format!("{y:04}{mo:02}{d:02}-{h:02}{mi:02}{s:02}")
}

/// Creates `dir/stem.ext`, or `dir/stem-1.ext` to `dir/stem-99.ext` when taken, and returns the
/// path with the open file. Never overwrites (`create_new`). All 100 taken is `AlreadyExists`.
/// `stem` is for example `shot-20261215-093000` or `rec-20261215-093000`.
pub fn unique_file(dir: &Path, stem: &str, ext: &str) -> io::Result<(PathBuf, File)> {
    for i in 0..MAX_TRIES {
        let name = match i {
            0 => format!("{stem}.{ext}"),
            _ => format!("{stem}-{i}.{ext}"),
        };
        let path = dir.join(name);
        match OpenOptions::new().write(true).create_new(true).open(&path) {
            Ok(f) => return Ok((path, f)),
            Err(e) if e.kind() == io::ErrorKind::AlreadyExists => {}
            Err(e) => return Err(e),
        }
    }
    Err(io::Error::new(
        io::ErrorKind::AlreadyExists,
        "too many captures saved this second",
    ))
}

/// True when `folder` is `other` or inside it. Case-insensitive; `.` and `..` resolved; the
/// existing part of each path is canonicalised first (links and short names followed).
pub fn is_inside(folder: &Path, other: &Path) -> bool {
    let (folder, other) = (parts(folder), parts(other));
    !other.is_empty() && folder.starts_with(&other)
}

/// The default capture folder: `Pictures\<App>`.
pub fn default_dir(pictures: &Path, app: &str) -> PathBuf {
    pictures.join(app)
}

/// `p` with its longest existing ancestor canonicalised (8.3 names and links resolved) and the
/// rest appended as written; `p` as written when no ancestor resolves.
fn resolve(p: &Path) -> PathBuf {
    let (mut cur, mut tail) = (p, Vec::new());
    loop {
        if let Ok(mut out) = std::fs::canonicalize(cur) {
            out.extend(tail.iter().rev());
            return out;
        }
        match (cur.parent(), cur.file_name()) {
            (Some(parent), Some(name)) => {
                tail.push(name);
                cur = parent;
            }
            _ => return p.to_path_buf(),
        }
    }
}

/// Lower-case path components; `\\?\C:` and `C:` both become `c:`.
fn parts(p: &Path) -> Vec<String> {
    let p = resolve(p);
    let mut out = Vec::new();
    for c in p.components() {
        match c {
            Component::Prefix(pre) => out.push(match pre.kind() {
                Prefix::Disk(d) | Prefix::VerbatimDisk(d) => {
                    format!("{}:", char::from(d).to_ascii_lowercase())
                }
                _ => pre.as_os_str().to_string_lossy().to_lowercase(),
            }),
            Component::RootDir => out.push(String::from("/")),
            Component::CurDir => {}
            Component::ParentDir => {
                out.pop();
            }
            Component::Normal(s) => out.push(s.to_string_lossy().to_lowercase()),
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stamp_pads() {
        assert_eq!(stamp([2026, 1, 5, 9, 3, 7]), "20260105-090307");
    }

    #[test]
    fn a_second_file_in_the_same_second_gets_a_suffix() {
        let dir = tempfile::tempdir().expect("tempdir");
        let (a, _) = unique_file(dir.path(), "shot-x", "png").expect("first");
        let (b, _) = unique_file(dir.path(), "shot-x", "png").expect("second");
        assert_eq!(a.file_name().and_then(|n| n.to_str()), Some("shot-x.png"));
        assert_eq!(b.file_name().and_then(|n| n.to_str()), Some("shot-x-1.png"));
    }

    #[test]
    fn a_hundred_collisions_is_an_error() {
        let dir = tempfile::tempdir().expect("tempdir");
        for _ in 0..MAX_TRIES {
            unique_file(dir.path(), "rec-x", "mp4").expect("free name");
        }
        let e = unique_file(dir.path(), "rec-x", "mp4").expect_err("all taken");
        assert_eq!(e.kind(), io::ErrorKind::AlreadyExists);
    }

    #[cfg(windows)]
    #[test]
    fn is_inside_rules() {
        let p = Path::new;
        assert!(is_inside(p(r"C:\Flick"), p(r"C:\Flick")));
        assert!(is_inside(p(r"C:\Flick\shots"), p(r"C:\Flick")));
        assert!(is_inside(p(r"C:\FLICK\Shots"), p(r"c:\flick")));
        assert!(is_inside(p(r"C:\Flick\a\..\b"), p(r"C:\Flick")));
        assert!(!is_inside(p(r"C:\Flick2"), p(r"C:\Flick")));
        assert!(!is_inside(p(r"C:\Other"), p(r"C:\Flick")));
        assert!(!is_inside(p(r"C:\Flick"), p(r"C:\Flick\shots")));
        assert!(!is_inside(p(r"C:\Flick"), p("")));
    }

    #[test]
    fn is_inside_follows_existing_folders() {
        let dir = tempfile::tempdir().expect("tempdir");
        let child = dir.path().join("Shots");
        std::fs::create_dir(&child).expect("mkdir");
        assert!(is_inside(&child, dir.path()));
        assert!(is_inside(&dir.path().join("missing"), dir.path()));
    }

    #[test]
    fn default_dir_is_under_pictures() {
        assert_eq!(
            default_dir(Path::new("P"), "Flick"),
            Path::new("P").join("Flick")
        );
    }
}
