//! The `snippets.toml` file: tolerant parse, atomic write, first-run examples.

use serde::{Deserialize, Serialize};
use std::fs;
use std::io;
use std::path::Path;

/// Most snippets kept.
pub const MAX_SNIPPETS: usize = 500;
/// Longest name, in characters.
pub const MAX_NAME: usize = 100;
/// Longest snippet text, in characters.
pub const MAX_TEXT: usize = 20_000;

/// One saved snippet.
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
pub struct Snippet {
    /// Name shown in the list.
    pub name: String,
    /// Template text; see `expand`.
    pub text: String,
    /// Extra search words.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub keywords: Vec<String>,
}

/// Snippet file errors.
#[derive(thiserror::Error, Debug)]
pub enum SnippetError {
    /// Reading or writing the file failed.
    #[error("snippet file: {0}")]
    Io(#[from] io::Error),
    /// The file is not valid TOML.
    #[error("snippets.toml is not valid TOML: {0}")]
    Parse(#[from] toml::de::Error),
    /// Serialising failed.
    #[error("could not write snippets: {0}")]
    Write(#[from] toml::ser::Error),
    /// The list breaks a limit.
    #[error("{0}")]
    Invalid(String),
    /// The file on disk has entries the parse skipped; writing would delete them.
    #[error(
        "snippets.toml has {0} entries {app} cannot read (a missing name or text, or past 500). \
         Fix them in the file first; saving now would delete them.",
        app = launcher_core::brand::APP_DISPLAY_NAME
    )]
    Skipped(usize),
}

#[derive(Serialize)]
struct FileOut<'a> {
    snippet: &'a [Snippet],
}

/// Examples written on first start.
pub fn examples() -> Vec<Snippet> {
    vec![
        Snippet {
            name: "Today's date".into(),
            text: "{date}".into(),
            keywords: vec!["date".into(), "today".into()],
        },
        Snippet {
            name: "Email sign-off".into(),
            text: "Best regards,\n{cursor}".into(),
            keywords: vec!["signature".into(), "regards".into()],
        },
    ]
}

/// Parses file text. Entries without a name or text are skipped; the second value counts them.
/// Only text that is not TOML at all is an error.
pub fn parse(src: &str) -> Result<(Vec<Snippet>, usize), SnippetError> {
    let table: toml::Table = src.parse()?;
    let Some(toml::Value::Array(entries)) = table.get("snippet") else {
        return Ok((Vec::new(), 0));
    };
    let mut skipped = 0;
    let mut out = Vec::new();
    for e in entries {
        match e.clone().try_into::<Snippet>() {
            Ok(s) if !s.name.trim().is_empty() && out.len() < MAX_SNIPPETS => out.push(s),
            _ => skipped += 1,
        }
    }
    Ok((out, skipped))
}

/// Checks the limits the editor enforces.
pub fn validate(list: &[Snippet]) -> Result<(), SnippetError> {
    let bad = |m: &str| Err(SnippetError::Invalid(m.to_string()));
    if list.len() > MAX_SNIPPETS {
        return bad("Too many snippets (500 at most).");
    }
    for s in list {
        if s.name.trim().is_empty() {
            return bad("Every snippet needs a name.");
        }
        if s.name.chars().count() > MAX_NAME {
            return bad("A snippet name is longer than 100 characters.");
        }
        if s.text.chars().count() > MAX_TEXT {
            return bad("A snippet is longer than 20,000 characters.");
        }
    }
    Ok(())
}

/// Serialises to file text.
pub fn serialize(list: &[Snippet]) -> Result<String, SnippetError> {
    Ok(toml::to_string(&FileOut { snippet: list })?)
}

/// Fails when the file at `path` exists but does not parse fully: overwriting it would lose the
/// snippets Flick could not read. A missing file is fine.
fn check_replaceable(path: &Path) -> Result<(), SnippetError> {
    match fs::read_to_string(path) {
        Ok(src) => match parse(&src)? {
            (_, 0) => Ok(()),
            (_, skipped) => Err(SnippetError::Skipped(skipped)),
        },
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(()),
        Err(e) => Err(e.into()),
    }
}

/// Validates, then writes `list` through a temp file and a rename. Refuses to replace a file that
/// is not valid TOML or has entries the parse skipped, so no snippet is lost.
pub fn write(path: &Path, list: &[Snippet]) -> Result<(), SnippetError> {
    validate(list)?;
    check_replaceable(path)?;
    let text = serialize(list)?;
    if let Some(dir) = path.parent() {
        fs::create_dir_all(dir)?;
    }
    let tmp = path.with_extension("toml.tmp");
    fs::write(&tmp, text)?;
    fs::rename(&tmp, path)?;
    Ok(())
}

/// Reads the file; writes the examples first when it does not exist.
pub fn load_or_create(path: &Path) -> Result<Vec<Snippet>, SnippetError> {
    match fs::read_to_string(path) {
        Ok(src) => {
            let (list, skipped) = parse(&src)?;
            if skipped > 0 {
                tracing::warn!(skipped, "snippet entries skipped");
            }
            Ok(list)
        }
        Err(e) if e.kind() == io::ErrorKind::NotFound => {
            let list = examples();
            write(path, &list)?;
            Ok(list)
        }
        Err(e) => Err(e.into()),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn snip(name: &str, text: &str, kw: &[&str]) -> Snippet {
        Snippet {
            name: name.into(),
            text: text.into(),
            keywords: kw.iter().map(|k| (*k).into()).collect(),
        }
    }

    #[test]
    fn round_trips_multiline_and_quotes() {
        let list = vec![
            snip(
                "A \"quoted\" name",
                "line 1\nline 2\n\t{cursor}",
                &["x", "y"],
            ),
            snip("Plain", "\u{1F600} caf\u{e9}", &[]),
        ];
        let (back, skipped) = parse(&serialize(&list).expect("serialise")).expect("parse");
        assert_eq!(back, list);
        assert_eq!(skipped, 0);
    }

    #[test]
    fn bad_entries_are_skipped_and_counted() {
        let src = "[[snippet]]\nname = \"ok\"\ntext = \"t\"\n\n[[snippet]]\nname = \"no text\"\n\n[[snippet]]\nname = \"  \"\ntext = \"t\"\n\n[[snippet]]\nname = 3\ntext = \"t\"\n";
        let (list, skipped) = parse(src).expect("parse");
        assert_eq!(list, vec![snip("ok", "t", &[])]);
        assert_eq!(skipped, 3);
    }

    #[test]
    fn broken_toml_is_an_error_and_empty_file_is_empty() {
        assert!(parse("[[snippet\nname =").is_err());
        assert_eq!(parse("").expect("empty"), (Vec::new(), 0));
    }

    #[test]
    fn first_start_writes_examples_once() {
        let dir = tempfile::tempdir().expect("tempdir");
        let path = dir.path().join("sub").join("snippets.toml");
        let first = load_or_create(&path).expect("create");
        assert_eq!(first, examples());
        assert_eq!(first.len(), 2);
        write(&path, &[snip("Mine", "m", &[])]).expect("write");
        assert_eq!(load_or_create(&path).expect("reload").len(), 1);
        assert!(!path.with_extension("toml.tmp").exists());
    }

    #[test]
    fn never_overwrites_a_file_it_cannot_fully_read() {
        let dir = tempfile::tempdir().expect("tempdir");
        let path = dir.path().join("snippets.toml");
        let broken = "[[snippet\nname = \"keep me\"";
        fs::write(&path, broken).expect("seed");
        assert!(matches!(
            write(&path, &[snip("New", "n", &[])]),
            Err(SnippetError::Parse(_))
        ));
        assert_eq!(fs::read_to_string(&path).expect("read"), broken);
        let partial =
            "[[snippet]]\nname = \"ok\"\ntext = \"t\"\n\n[[snippet]]\nname = \"no text\"\n";
        fs::write(&path, partial).expect("seed");
        assert!(matches!(
            write(&path, &[snip("ok", "t", &[])]),
            Err(SnippetError::Skipped(1))
        ));
        assert_eq!(fs::read_to_string(&path).expect("read"), partial);
    }

    #[test]
    fn limits_are_enforced() {
        assert!(validate(&[snip(" ", "t", &[])]).is_err());
        assert!(validate(&[snip("n", &"x".repeat(MAX_TEXT + 1), &[])]).is_err());
        assert!(validate(&[snip("n", "t", &[])]).is_ok());
    }
}
