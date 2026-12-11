//! The shared vectors of the decision crate under `vectors/`: the offline phrase parser of ADR-005. The
//! Rust parser is the reference: the Swift tests of the Mac app and the tests of the Linux app read the
//! same file. With `FLICK_WRITE_VECTORS=1` this test writes it (the `vectors` job of macos.yml);
//! otherwise it fails when the committed file differs from what the parser gives.

use std::fmt::Write;
use std::fs;
use std::path::PathBuf;

use chrono::NaiveDate;
use decision::{KnownRoot, Parsed, is_natural, may_auto_open, parse};

fn vectors_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("../../vectors")
}

/// A field as the readers take it back: a newline is written `\n`. A `|`, a `{+}`, a literal
/// `\n` or outer spaces would not survive the readers, so they stop the test.
fn field(s: &str) -> String {
    assert!(
        !s.contains('|') && !s.contains("{+}") && !s.contains("\\n") && s.trim() == s,
        "this text cannot be a vector field: {s:?}"
    );
    s.replace('\n', "\\n")
}

/// Writes `text` to `vectors/<name>` in write mode, else checks the committed file against it.
fn check_or_write(name: &str, text: &str) {
    let path = vectors_dir().join(name);
    if std::env::var_os("FLICK_WRITE_VECTORS").is_some() {
        fs::write(&path, text).unwrap_or_else(|e| panic!("write vectors/{name}: {e}"));
        return;
    }
    // A missing file is the one case that passes: the file is born from this test (see
    // vectors/README.md), and the Swift and Linux tests fail until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/{name} does not exist yet; run the vectors job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/{name} is stale: regenerate it with the vectors job of macos.yml"
    );
}

/// Phrases parsed against each day. Wednesday 2024-05-15 carries most of them; the others pin
/// weekday, month, year and leap-day edges.
const PHRASES: &[(&str, &[&str])] = &[
    (
        "2024-05-15",
        &[
            // the parser's own unit test
            "open my pfp from pictures",
            "pdf from yesterday",
            "the invoice i downloaded last week",
            "screenshots from today",
            "budget sheet",
            "resume.pdf",
            "photos from march",
            "song from downloads",
            "that deck from last month",
            "notes on desktop",
            "video from 3 days ago",
            "files from monday",
            "find tax return in my documents",
            "show me the report on the desktop",
            "get my music from the music folder",
            "downloads folder zip",
            "archive from this week",
            "slides from this month",
            "spreadsheet from last year",
            "excel this year",
            "document from last 7 days",
            "movie called inception",
            "image named logo",
            "clip from friday",
            "notes from wednesday",
            "report in june",
            "report in may",
            "report in december",
            "a .pdf",
            ".docx contract",
            "Notes.TXT",
            "PHOTOS FROM PICTURES!",
            "budget, sheet.",
            "pictures folder holiday",
            "holiday photos from the pictures folder",
            "meeting notes from last month on desktop",
            "find the pdf called taxes from last year",
            "pic pdf",
            "photo photos",
            "which file was modified yesterday",
            "hello",
            "",
            "open",
            "last",
            "in videos",
            "ppt from the docs",
            "song track 2 days ago",
            "report today yesterday",
            // locations
            "in the downloads folder",
            "from my desktop",
            "inside documents",
            "into the my your music",
            "at desktop",
            "of videos",
            "to download",
            "docs folder",
            "video folder",
            "desktop",
            "documents",
            "pictures",
            "in pictures and in music",
            "the desktop folder report",
            "notes in the",
            // dates
            "last 0 days",
            "0 days ago",
            "1 day ago",
            "last 1 day",
            "last 30 days",
            "last two days",
            "few days ago",
            "last monday",
            "this friday",
            "on sunday",
            "sat",
            "tues",
            "thurs",
            "wed",
            "in may",
            "may",
            "january report",
            "this week",
            "last week",
            "this month",
            "this year",
            "last year",
            "yesterday",
            "today",
            "last month this week",
            "march april",
            // types and extensions
            "report.final.pdf",
            "v1.2 notes",
            "tar.gz backup",
            ".tar.gz",
            "...pdf",
            "photo.jpeg from today",
            "my .MP3",
            ".toolong",
            ".123",
            "x.123",
            "music video",
            "word document",
            "powerpoint presentations",
            "spreadsheets sheets",
            "track tracks audio",
            "archives",
            "pdfs",
            // filler and punctuation
            "please find me some files",
            "all of your files about tax",
            "(invoice)",
            "\"quoted name\"",
            "-dash- name",
            "it was the thing i created",
            "edited saved modified",
            "Open My Budget",
        ],
    ),
    (
        "2024-05-13",
        &[
            "monday",
            "sunday",
            "this week",
            "last week",
            "tuesday report",
        ],
    ),
    (
        "2024-01-10",
        &[
            "last month",
            "photos from march",
            "january",
            "december",
            "last week",
            "last 15 days",
        ],
    ),
    (
        "2024-03-01",
        &[
            "yesterday",
            "last month",
            "february",
            "1 day ago",
            "this month",
        ],
    ),
    (
        "2023-12-31",
        &[
            "this week",
            "sunday",
            "last week",
            "this year",
            "december",
            "january",
        ],
    ),
    (
        "2024-12-31",
        &["last week", "this week", "monday", "next year", "last year"],
    ),
];

/// Phrases checked against `is_natural`.
const NATURAL: &[&str] = &[
    "open my file",
    "a b c",
    "from x",
    "the x",
    "last",
    "yesterday",
    "invoice.pdf in",
    "My Photo",
    "",
    "budget",
    "budget sheet",
    "notes pdf",
    "Chrome",
    "that",
    "in",
    "THE",
    "budget sheet 2024",
    "today",
    "this week",
    "!!! ???",
    "a, b",
    "my.",
];

/// Extensions checked against `may_auto_open`.
const AUTO_OPEN: &[&str] = &[
    "pdf",
    ".PNG",
    "docx",
    "mp4",
    "md",
    "jpeg",
    "heic",
    "csv",
    "MD",
    "txt",
    "pptx",
    "flac",
    "exe",
    "lnk",
    "xlsm",
    "zip",
    "gz",
    "html",
    "svg",
    "sh",
    "unknownext",
    "",
    "pdf:evil.exe",
    "..pdf",
];

fn label(root: KnownRoot) -> &'static str {
    match root {
        KnownRoot::Desktop => "Desktop",
        KnownRoot::Documents => "Documents",
        KnownRoot::Downloads => "Downloads",
        KnownRoot::Pictures => "Pictures",
        KnownRoot::Music => "Music",
        KnownRoot::Videos => "Videos",
    }
}

/// Space-separated words, or `-` for none. No word holds a space or is `-` on its own.
fn words<S: AsRef<str>>(list: &[S]) -> String {
    if list.is_empty() {
        return "-".to_owned();
    }
    let joined: Vec<&str> = list.iter().map(|w| w.as_ref()).collect();
    field(&joined.join(" "))
}

fn row(today: &str, phrase: &str, p: &Parsed) -> String {
    let roots: Vec<&str> = p.roots.iter().map(|r| label(*r)).collect();
    let modified = p
        .modified
        .map_or_else(|| "-".to_owned(), |r| format!("{}..{}", r.start, r.end));
    format!(
        "P | {today} | {} | {} | {} | {} | {modified}\n",
        field(phrase),
        words(&p.terms),
        words(&roots),
        words(&p.exts),
    )
}

fn nlparse_text() -> String {
    let mut out = String::from(
        "# Natural-language parser vectors, written by the Rust test nlparse_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # P | today | phrase | terms | roots | exts | modified: parse(phrase, today). terms, roots and exts are space-separated in order, - for none;\n\
         #   roots are Desktop, Documents, Downloads, Pictures, Music, Videos; modified is start..end (inclusive days, YYYY-MM-DD) or -\n\
         # N | phrase | 1 or 0: is_natural(phrase)\n\
         # A | ext | 1 or 0: may_auto_open(ext)\n",
    );
    for (day, phrases) in PHRASES {
        let today = NaiveDate::parse_from_str(day, "%Y-%m-%d").expect("a valid day");
        for phrase in *phrases {
            out.push_str(&row(day, phrase, &parse(phrase, today)));
        }
    }
    for phrase in NATURAL {
        let yes = u8::from(is_natural(phrase));
        writeln!(out, "N | {} | {yes}", field(phrase)).expect("write to a string");
    }
    for ext in AUTO_OPEN {
        let yes = u8::from(may_auto_open(ext));
        writeln!(out, "A | {} | {yes}", field(ext)).expect("write to a string");
    }
    out
}

#[test]
fn nlparse_vectors() {
    check_or_write("nlparse.txt", &nlparse_text());
}
