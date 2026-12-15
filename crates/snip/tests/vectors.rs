//! The shared vectors of the snip crate under `vectors/`: `record.txt` (audio timeline, mix, MP4 boxes) and the file
//! naming, folder, parse and extension rows of `snip.txt`. Both are hand-written; the Rust code is the reference and the
//! Mac and Linux apps read the same files. The option rows of `snip.txt` are asserted by `crates/features/tests/snip_vectors.rs`.

use std::fs;
use std::path::PathBuf;

use snip::encode::Format as ShotFormat;
use snip::files::{stamp, unique_file};
use snip::record::mixer::{AudioTimeline, CHANNELS, mix};
use snip::record::mp4::{boxes, is_fragmented};
use snip::record::{Format as RecordFormat, Sound};

/// The rows of a vector file: comments and blank lines dropped, fields split on `|` and trimmed, `{+}` removed and
/// `\n` turned into a newline.
fn rows(name: &str) -> Vec<Vec<String>> {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../vectors")
        .join(name);
    let text = fs::read_to_string(&path).unwrap_or_else(|e| panic!("{name}: {e}"));
    text.lines()
        .map(str::trim)
        .filter(|l| !l.is_empty() && !l.starts_with('#'))
        .map(|l| {
            l.split('|')
                .map(|f| f.trim().replace("{+}", "").replace("\\n", "\n"))
                .collect()
        })
        .collect()
}

fn numbers<T: std::str::FromStr>(field: &str) -> Vec<T> {
    if field == "-" {
        return Vec::new();
    }
    field
        .split(';')
        .map(|n| n.parse().unwrap_or_else(|_| panic!("a number: {n}")))
        .collect()
}

/// `<silence frames>+<kept frames>[@first value]` for the samples one push returned (chunk frames hold 1, 2, 3 ...).
fn describe(out: &[f32]) -> String {
    let frames = out.len() / CHANNELS;
    let pad = (0..frames).take_while(|i| out[i * CHANNELS] == 0.0).count();
    let kept = frames - pad;
    if kept == 0 {
        return format!("{pad}+0");
    }
    format!("{pad}+{kept}@{}", out[pad * CHANNELS])
}

fn chunk(frames: usize) -> Vec<f32> {
    (1..=frames).flat_map(|i| [i as f32; CHANNELS]).collect()
}

#[test]
fn record_vectors() {
    let all = rows("record.txt");
    assert!(!all.is_empty());
    for row in all {
        let text = row.join(" | ");
        match row[0].as_str() {
            "T" => {
                let mut timeline = AudioTimeline::new();
                let got: Vec<String> = row[1]
                    .split(';')
                    .map(|push| {
                        let (ts, frames) = push.split_once(':').expect("ts:frames");
                        let ts: i64 = ts.parse().expect("a timestamp");
                        let frames: usize = frames.parse().expect("a frame count");
                        describe(&timeline.push(ts, &chunk(frames)))
                    })
                    .collect();
                assert_eq!(got.join(";"), row[2], "{text}");
                assert_eq!(timeline.position_hns().to_string(), row[3], "{text}");
            }
            "X" => {
                let got = mix(&numbers::<f32>(&row[1]), &numbers::<f32>(&row[2]));
                let want = numbers::<f32>(&row[3]);
                assert_eq!(got.len(), want.len(), "{text}");
                for (g, w) in got.iter().zip(&want) {
                    assert!((g - w).abs() < 1e-6, "{text}: {g} is not {w}");
                }
            }
            "B" => {
                let bytes: Vec<u8> = if row[1] == "-" {
                    Vec::new()
                } else {
                    (0..row[1].len())
                        .step_by(2)
                        .map(|i| u8::from_str_radix(&row[1][i..i + 2], 16).expect("hex"))
                        .collect()
                };
                let listed: Vec<String> = boxes(&bytes)
                    .iter()
                    .map(|(k, size)| format!("{}:{size}", String::from_utf8_lossy(k)))
                    .collect();
                let listed = if listed.is_empty() {
                    "-".to_owned()
                } else {
                    listed.join(";")
                };
                assert_eq!(listed, row[2], "{text}");
                assert_eq!(is_fragmented(&bytes).to_string(), row[3], "{text}");
            }
            other => panic!("vectors/record.txt: unknown row kind {other} in `{text}`"),
        }
    }
}

/// Indices of `taken`: `a;b` or `a..b` (inclusive), `-` for none.
fn taken_indices(field: &str) -> Vec<u32> {
    if field == "-" {
        return Vec::new();
    }
    field
        .split(';')
        .flat_map(|part| match part.split_once("..") {
            Some((a, b)) => (a.parse().expect("an index")..=b.parse().expect("an index")).collect(),
            None => vec![part.parse().expect("an index")],
        })
        .collect()
}

#[test]
fn snip_file_vectors() {
    let all = rows("snip.txt");
    assert!(!all.is_empty());
    for row in all {
        let text = row.join(" | ");
        match row[0].as_str() {
            "F" => {
                let [y, mo, d, h, mi, s]: [u32; 6] = row[2]
                    .split(' ')
                    .map(|n| n.parse().expect("a date part"))
                    .collect::<Vec<_>>()
                    .try_into()
                    .expect("six date parts");
                let stem = format!("{}-{}", row[1], stamp([y, mo, d, h, mi, s]));
                let dir = tempfile::tempdir().expect("tempdir");
                for i in taken_indices(&row[4]) {
                    let name = match i {
                        0 => format!("{stem}.{}", row[3]),
                        n => format!("{stem}-{n}.{}", row[3]),
                    };
                    fs::write(dir.path().join(name), b"").expect("a taken file");
                }
                let got = match unique_file(dir.path(), &stem, &row[3]) {
                    Ok((path, _)) => path
                        .file_name()
                        .and_then(|n| n.to_str())
                        .expect("a file name")
                        .to_owned(),
                    Err(e) => {
                        assert_eq!(e.kind(), std::io::ErrorKind::AlreadyExists, "{text}");
                        "err".to_owned()
                    }
                };
                assert_eq!(got, row[5], "{text}");
            }
            #[cfg(windows)]
            "U" => {
                use std::path::Path;
                let other = if row[2] == "-" { "" } else { &row[2] };
                let got = snip::files::is_inside(Path::new(&row[1]), Path::new(other));
                assert_eq!(got.to_string(), row[3], "{text}");
            }
            "A" => {
                let ok = match row[1].as_str() {
                    "area" => continue,
                    "shot_format" => ShotFormat::parse(&row[2]).is_some(),
                    "sound" => Sound::parse(&row[2]).is_some(),
                    "record_format" => RecordFormat::parse(&row[2]).is_some(),
                    other => panic!("vectors/snip.txt: unknown A kind {other}"),
                };
                assert_eq!(ok, row[3] == "ok", "{text}");
            }
            "E" => {
                let ext = match row[1].as_str() {
                    "shot_format" => ShotFormat::parse(&row[2]).map(ShotFormat::ext),
                    "record_format" => RecordFormat::parse(&row[2]).map(RecordFormat::ext),
                    other => panic!("vectors/snip.txt: unknown E kind {other}"),
                };
                assert_eq!(ext, Some(row[3].as_str()), "{text}");
            }
            "S" => {
                let sound = Sound::parse(&row[1]).expect("a sound");
                assert_eq!(sound.mic().to_string(), row[2], "{text}");
                assert_eq!(sound.system().to_string(), row[3], "{text}");
            }
            // Rows of crates/features/tests/snip_vectors.rs, of the colour test, and (off Windows) the Windows paths.
            "D" | "L" | "O" | "K" | "P" | "C" => {}
            #[cfg(not(windows))]
            "U" => {}
            other => panic!("vectors/snip.txt: unknown row kind {other} in `{text}`"),
        }
    }
}
