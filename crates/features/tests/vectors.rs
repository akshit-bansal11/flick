//! The shared vectors of the features crate under `vectors/`: calc, currency rates, developer
//! utilities and typed links and paths. The Rust code is the reference: the Swift tests of the Mac app and the tests of the
//! Linux app read the same files. With `FLICK_WRITE_VECTORS=1` this test writes them (the
//! `vectors-features` job of macos.yml); otherwise it fails when a committed file differs from
//! what the code gives.

// The math module keeps its parts private, so the test compiles the same source files.
#[path = "../src/math/calc.rs"]
mod calc;
#[path = "../src/math/rates.rs"]
mod rates;
#[path = "../src/math/zones.rs"]
mod zones;

use std::collections::{BTreeMap, HashMap};
use std::fmt::Write;
use std::fs;
use std::path::PathBuf;

use chrono::{DateTime, TimeZone, Utc};
use chrono_tz::Tz;
use features::Feature;
use features::devutils::{self, Command, DevUtils, ids, password, time};
use features::links::{Links, Target, classify};
use launcher_core::{Input, Mode};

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
    // vectors/README.md), and the Swift test fails until it is committed.
    let Ok(stored) = fs::read_to_string(&path) else {
        eprintln!("vectors/{name} does not exist yet; run the vectors-features job of macos.yml");
        return;
    };
    assert!(
        stored.replace("\r\n", "\n") == text,
        "vectors/{name} is stale: regenerate it with the vectors-features job of macos.yml"
    );
}

/// Noon UTC on the 15th of `month` in 2026: the time-zone rows are pinned to January and July.
fn mid_month(month: u32) -> DateTime<Utc> {
    Utc.with_ymd_and_hms(2026, month, 15, 12, 0, 0)
        .single()
        .expect("a valid instant")
}

/// The computer's zone the time-zone rows assume, so they never depend on the machine's.
const LOCAL: Tz = Tz::Europe__Berlin;

/// The answer `math/mod.rs` gives without currency rates: a time-zone conversion first (its rows
/// joined by " ; "; no calc input is one), then math or units.
fn answer(text: &str, now: DateTime<Utc>) -> Option<String> {
    zones::convert(text, now, &LOCAL)
        .map(|z| z.rows.join(" ; "))
        .or_else(|| calc::evaluate(text))
}

/// Inputs fend answers or refuses; each lands in `calc.txt` or `calc-reject.txt`.
const CALC: &[&str] = &[
    // arithmetic and precedence
    "2+2*3",
    "(2+2)*3",
    "3*(4+5)/9",
    "((2))+3",
    "10-2-3",
    "100/10/2",
    "1+2+3+4+5",
    "7-10",
    "-5+2",
    "2*-3",
    "0/5",
    "2(3+4)",
    "(1+2)(3+4)",
    // fractions and decimals
    "10/4",
    "7/2",
    "-7/2",
    "1/8",
    "1/1024",
    "1/3",
    "2/3",
    "10/3",
    "5/6",
    "1/7",
    "22/7",
    "1/3*3",
    "1/3+1/6",
    "3/4-1/4",
    "0.1+0.2",
    "0.1*3",
    "3.5*2",
    "1.25*4",
    "12.5*8",
    "100-99.99",
    "50*1.08",
    "19.99*3",
    // powers and roots
    "2^10",
    "2^-1",
    "2^-10",
    "2^3^2",
    "(1+2)^3",
    "0.5^2",
    "4^0.5",
    "27^(1/3)",
    "2^0.5",
    // big and small numbers
    "1.5e3",
    "2e-3",
    "1e10",
    "1e-5*3",
    "1e-20",
    "6.02e23*2",
    "123456789*987654321",
    "123456789^2",
    "999999*999999",
    "1000000*1000000",
    "2^64",
    "2^100",
    "99999999999999999999+1",
    "0.000001*0.000001",
    // factorials
    "5!",
    "10!",
    "20!",
    // functions and constants
    "sqrt 16",
    "sqrt(2)",
    "sqrt(144)",
    "sqrt(0.25)",
    "sqrt(2)*sqrt(2)",
    "abs(-7)",
    "abs(-2.5)",
    "floor(3.7)",
    "floor(-3.1)",
    "ceil(3.2)",
    "round(2.5)",
    "round(2.4)",
    "sin(0)",
    "cos(0)",
    "sin(1)",
    "cos(2)",
    "tan(1)",
    "sin(pi/2)",
    "sin(pi/6)",
    "cos(pi)",
    "cos(pi/3)",
    "sin(30°)",
    "ln(10)",
    "ln(1)",
    "log(1000)",
    "log2(8)",
    "exp(1)",
    "exp(2)",
    "pi*2",
    "2pi",
    "pi/4",
    "e^2",
    // percentages
    "5% of 100",
    "50% of 80",
    "15% of 200",
    "12.5% of 64",
    "200% of 3",
    // length
    "5 km to miles",
    "10 cm to inches",
    "6 ft to cm",
    "1 mile to km",
    "100 m to ft",
    "12 inches to cm",
    "1 yard to m",
    "1 inch to mm",
    "5280 ft to miles",
    "3 feet to inches",
    "2.5 km to m",
    "1500 m in km",
    "26.2 miles to km",
    "5 ft in m",
    // mass
    "2.5 kg to lb",
    "1 lb to kg",
    "16 oz to lb",
    "100 g to oz",
    "1 stone to kg",
    "1 tonne to kg",
    "500 mg to g",
    "150 lbs to kg",
    "70 kg in pounds",
    // volume
    "1 gallon to liters",
    "1 l to ml",
    "2 cups to ml",
    "1 tbsp to tsp",
    "1 quart to cups",
    "500 ml to l",
    "3 L to gallons",
    // temperature
    "100°C to °F",
    "0 °C to °F",
    "98.6 F to C",
    "-40 F to C",
    "300 K to °C",
    "0 K to °F",
    "37 celsius to fahrenheit",
    "212 fahrenheit to celsius",
    "20 C to K",
    "451 °F to °C",
    // time
    "90 min to hours",
    "2 hours to minutes",
    "1.5 hours to minutes",
    "1 day to seconds",
    "1 day to hours",
    "1 week to hours",
    "2 weeks to days",
    "3600 s to h",
    "1.5 h to min",
    "500 ms to s",
    "45 minutes in hours",
    // data
    "1 GB to MB",
    "1 TB to GB",
    "500 MB to GB",
    "1 GiB to MiB",
    "1 MB to KiB",
    "1 GB to bytes",
    "8 bits to bytes",
    "1 byte to bits",
    // speed
    "60 mph to km/h",
    "100 km/h to mph",
    "10 m/s to km/h",
    "1 knot to km/h",
    "1 knot to kph",
    "120 kph to mph",
    // arithmetic with units
    "5 km + 300 m",
    "1 kg + 500 g",
    "1 hour + 30 min",
    "2 kg * 3",
    "3 * 2 kg",
    "10 m / 4",
    "3 m * 4 m",
    "1 m^2 to cm^2",
    "6 km / 2 h",
    "10 kg to kg",
    // number bases
    "255 to hex",
    "255 in binary",
    "10 to binary",
    "8 to octal",
    "4096 to hex",
    "65535 to hex",
    "100 to base 6",
    "0xff to decimal",
    "0b1010 to decimal",
    "0o17 to decimal",
    "0xff + 1 to decimal",
];

/// Inputs that must give no row.
const REJECT: &[&str] = &[
    "",
    "42",
    "hello",
    "notepad",
    "2++",
    "10 +",
    "1/0",
    "1.2.3",
    "5 kg to m",
    "5 kg",
    "2 days",
    "1e60",
    "9^9^9",
    "3 apples",
    "windows 11",
    "office 365",
    "abc 123",
    "v2",
    "$5 to eur",
    "5 usd in inr",
    "100 euros to dollars",
    "25pm ist in pst",
    "5pm xyz in pst",
];

/// Time-zone questions, answered in January and in July (`mid_month`) with `LOCAL` as the
/// computer's zone; each lands in `zones.txt`.
const ZONES: &[&str] = &[
    "5pm ist in pst",
    "17:30 utc to jst",
    "9am est to cet",
    "12:00 gmt in ist",
    "8:15am pst to est",
    "11pm cet to utc",
    "6pm to ist",
    "3:45pm sgt in london",
    "10am aest to utc",
    "7 pm edt in ist",
    "0:30 jst to utc",
    "now in tokyo",
    "now in utc",
    "now in dubai",
    "12am utc in pst",
    "12pm ist to utc",
    // any place: cities, countries, demonyms, full IANA ids
    "1:30 indian to sydney",
    "1:30pm indian to sydney",
    "9am new york to india",
    "9am New_York to India",
    "17:30 asia/kolkata to london",
    "12:00 kolkata to los angeles",
    "10am japanese in british",
    "2:30pm sao paulo to port-au-prince",
    "now in kolkata",
    // a time with no place is the computer's time
    "1:30 to sydney",
    "9am to new york",
    // several zones: a row per zone
    "now in usa",
    "1:30 indian to american",
    "6pm india to canada",
    "9am usa to india",
    "now in russia",
    // no row
    "5pm ist in",
    "13pm ist in pst",
    "25:00 utc to ist",
    "1:30 foo to bar",
    "9am usa to russia",
    "5pm india to gb",
    "2 kg to lb",
];

fn calc_texts() -> (String, String) {
    calc::warm();
    let jan = mid_month(1);
    let mut ok = String::from(
        "# Calc vectors, written by the Rust test calc_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # C | input | the row shown: fend as wired in crates/features/src/math/calc.rs (answer() of math/mod.rs, no currency rates)\n",
    );
    let mut bad = String::from(
        "# Calc reject vectors, written by the Rust test calc_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # R | input : no row (not math, an error, an echo of the input, a currency, or a result over 50 characters), asked at 2026-01-15T12:00:00Z\n",
    );
    for input in CALC.iter().chain(REJECT) {
        let line = match answer(input, jan) {
            Some(shown) => format!("C | {} | {}\n", field(input), field(&shown)),
            None => format!("R | {}\n", field(input)),
        };
        let out = if line.starts_with('C') {
            &mut ok
        } else {
            &mut bad
        };
        out.push_str(&line);
    }
    (ok, bad)
}

#[test]
fn calc_vectors() {
    let (ok, bad) = calc_texts();
    check_or_write("calc.txt", &ok);
    check_or_write("calc-reject.txt", &bad);
}

fn zones_text() -> String {
    zones::warm();
    let mut out = format!(
        "# Time-zone vectors, written by the Rust test zones_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # crates/features/src/math/zones.rs: places from crates/features/data/zones.tsv and the IANA zone list.\n\
         # LOCAL | IANA id: the computer's zone every row below assumes (a time with no source place is read in it)\n\
         # Z | now, Unix ms | input | row number from 1 | row text, copied on Enter | note shown after the typed text in the subtitle, joined by \" · \"; - when none\n\
         # ZR | now, Unix ms | input : no row at that instant\n\
         LOCAL | {}\n",
        LOCAL.name()
    );
    for now in [mid_month(1), mid_month(7)] {
        let ms = now.timestamp_millis();
        for input in ZONES {
            let Some(z) = zones::convert(input, now, &LOCAL) else {
                writeln!(out, "ZR | {ms} | {}", field(input)).expect("write to a string");
                continue;
            };
            let note = if z.note.is_empty() {
                "-"
            } else {
                z.note.as_str()
            };
            for (i, row) in z.rows.iter().enumerate() {
                writeln!(
                    out,
                    "Z | {ms} | {} | {} | {} | {}",
                    field(input),
                    i + 1,
                    field(row),
                    field(note)
                )
                .expect("write to a string");
            }
        }
    }
    out
}

#[test]
fn zones_vectors() {
    check_or_write("zones.txt", &zones_text());
}

/// The fixture every rates row reads, from the repo root.
const RATES_FIXTURE: &str = "crates/features/tests/fixtures/eurofxref-daily.xml";

/// Currency questions: parsed, then converted against the fixture.
const ASKS: &[&str] = &[
    "250 usd in inr",
    "$20 in inr",
    "$ 1,000.5 to Rupees",
    "20 dollars as INR",
    "₹500 to usd",
    "100 eur to gbp",
    "100 EUR to GBP",
    "1 usd to eur",
    "£50 in usd",
    "¥1000 to usd",
    "€10 in jpy",
    "10 euros to yen",
    "5 pounds in dollars",
    ".5 usd to inr",
    "1000000 inr to usd",
    "1 jpy to usd",
    "2 chf to cad",
    "5pm ist in pst",
    "2.5 kg to lb",
    "250 usd in xyz",
    "$5 usd in inr",
    "usd in inr",
    "100 usd",
];

fn rates_text() -> String {
    let xml = fs::read_to_string(vectors_dir().join("..").join(RATES_FIXTURE))
        .expect("the ECB fixture exists");
    let r = rates::parse(&xml, 0).expect("the ECB fixture parses");
    let mut out = format!(
        "# Rates vectors, written by the Rust test rates_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # The live file comes from {}\n\
         # FIXTURE | ECB XML file, from the repo root | fetched_at, Unix ms: every row below reads this file\n\
         # DATE | ECB reference date\n\
         # RATE | code | units per EUR (compare as numbers)\n\
         # ASK | text | amount | from | to | result row title (format_amount of the conversion), or ASK | text | - when it is no currency question\n\
         # SUB | typed | now, Unix ms | subtitle\n\
         # FMT | value | code | format_amount\n\
         # XERR | xml | Xml or Empty: parse fails this way\n",
        rates::URL
    );
    writeln!(out, "FIXTURE | {RATES_FIXTURE} | 0").expect("write to a string");
    writeln!(out, "DATE | {}", r.date).expect("write to a string");
    let codes: BTreeMap<&String, &f64> = r.per_eur.iter().collect();
    for (code, per_eur) in codes {
        writeln!(out, "RATE | {code} | {per_eur}").expect("write to a string");
    }
    for text in ASKS {
        let line = match rates::parse_ask(text, &r) {
            Some(a) => {
                let shown = match r.convert(a.amount, &a.from, &a.to) {
                    Some(v) => rates::format_amount(v, &a.to),
                    None => "-".to_owned(),
                };
                format!(
                    "ASK | {} | {} | {} | {} | {shown}",
                    field(text),
                    a.amount,
                    a.from,
                    a.to
                )
            }
            None => format!("ASK | {} | -", field(text)),
        };
        writeln!(out, "{line}").expect("write to a string");
    }
    let day = 86_400_000_i64;
    for now in [0, day - 1, 2 * day, 3 * day - 1, 3 * day, 10 * day, -day] {
        let typed = "100 usd in inr";
        let sub = rates::subtitle(typed, &r, now);
        writeln!(out, "SUB | {typed} | {now} | {}", field(&sub)).expect("write to a string");
    }
    let amounts: [(f64, &str); 8] = [
        (1234.5, "USD"),
        (1.0, "EUR"),
        (0.5, "INR"),
        (0.12345, "GBP"),
        (0.99999, "JPY"),
        (-2.5, "CHF"),
        (1_000_000.0, "INR"),
        (2.675, "USD"),
    ];
    for (v, code) in amounts {
        let shown = rates::format_amount(v, code);
        writeln!(out, "FMT | {v} | {code} | {shown}").expect("write to a string");
    }
    let broken = [
        "",
        "<a><b></a>",
        "<Cube time='2026-01-01'></Cube>",
        "<Cube currency='USD' rate='1.1'/>",
        "<Cube time='2026-01-01'><Cube currency='USD' rate='0'/></Cube>",
    ];
    for xml in broken {
        let kind = match rates::parse(xml, 0) {
            Err(rates::RatesError::Xml(_)) => "Xml",
            Err(rates::RatesError::Empty) => "Empty",
            Ok(_) => "parsed",
        };
        writeln!(out, "XERR | {} | {kind}", field(xml)).expect("write to a string");
    }
    out
}

#[test]
fn rates_vectors() {
    check_or_write("rates.txt", &rates_text());
}

/// The parse result as one word: `-` when the text is no command.
fn parsed(text: &str) -> String {
    let Some(c) = devutils::parse(text) else {
        return "-".to_owned();
    };
    match c {
        Command::UuidV4 => "uuid4".to_owned(),
        Command::UuidV7 => "uuid7".to_owned(),
        Command::Ulid => "ulid".to_owned(),
        Command::Password(n) => format!("password:{n}"),
        Command::Base64Encode(s) => format!("b64enc:{s}"),
        Command::Base64Decode(s) => format!("b64dec:{s}"),
        Command::UrlEncode(s) => format!("urlenc:{s}"),
        Command::UrlDecode(s) => format!("urldec:{s}"),
        Command::Sha256(s) => format!("sha256:{s}"),
        Command::Sha512(s) => format!("sha512:{s}"),
        Command::Timestamp(None) => "ts".to_owned(),
        Command::Timestamp(Some(s)) => format!("ts:{s}"),
        Command::Json(s) => format!("json:{s}"),
    }
}

/// Texts for `parse`.
const PARSE: &[&str] = &[
    "uuid",
    "UUID v4",
    "uuid v7",
    "uuid V7",
    "uuid   v7",
    "uuid v9",
    "ulid",
    "ulid x",
    "password",
    "pw",
    "password 32",
    "pw 8",
    "password 0",
    "password abc",
    "password -1",
    "b64 enc hi there",
    "base64 encode hi",
    "b64  enc   x",
    "base64 dec aGk=",
    "B64 DECODE aGk=",
    "url enc a b",
    "URL ENCODE x",
    "url dec a%20b",
    "url decode x",
    "sha256 abc",
    "SHA256 abc",
    "sha512 abc",
    "ts",
    "timestamp",
    "ts 1700000000",
    "timestamp 2026-12-05 10:00",
    r#"json {"a":1}"#,
    "json",
    "b64",
    "b64 enc",
    "b64 foo x",
    "url enc",
    "sha256",
    "sha1 abc",
    "md5 abc",
    "",
    "2+2",
    "hello",
];

/// Texts for `DevUtils::query` whose rows do not depend on the clock or the random source.
const QUERY: &[&str] = &[
    "b64 enc hello",
    "base64 encode hi there",
    "b64 enc héllo wörld ✓",
    "b64 dec aGVsbG8=",
    "b64 dec not base64!!",
    "b64 dec /w==",
    "url enc a b&c=d/é",
    "url encode A-z_0.9~",
    "url dec a%20b",
    "url dec q%3Drust+lang",
    "url dec %FF",
    "sha256 abc",
    "sha256 hello world",
    "SHA256 abc",
    "sha512 abc",
    "ts 1700000000",
    "ts 0",
    "ts 1700000000000",
    "ts -1",
    "ts 99999999999",
    "ts 100000000000",
    "ts 2026-12-05 10:00",
    "ts 2023-11-14T22:13:20",
    "ts 1970-01-02",
    "ts yesterday",
    "ts 99999999999999999",
    r#"json {"a":1,"b":[true,null]}"#,
    "json []",
    "json {}",
    "json [1,2,3]",
    r#"json {"z":1,"a":{"c":"x","b":2.5}}"#,
    r#"json "text""#,
    "json 42",
    r#"json {"list":[{"k":"v"},[]],"n":-3}"#,
    "json {",
    "json nope",
    "json {'a':1}",
    "hello",
    "uuid v9",
];

fn devutils_text() -> String {
    let mut out = String::from(
        "# Developer utilities vectors, written by the Rust test devutils_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # P | text | the parsed command, or -: uuid4, uuid7, ulid, password:N, b64enc:X, b64dec:X, urlenc:X, urldec:X, sha256:X, sha512:X, ts, ts:X, json:X\n\
         # Q | text | index | title | subtitle | value: a row DevUtils.query shows (the \"Local time\" row is left out: it depends on the machine's zone)\n\
         # QN | text: no rows\n\
         # JE | text: one row with the subtitle \"Invalid JSON\"; its title and value are the parser's own message, which differs per platform\n\
         # U4 | 16 random bytes, hex | uuid_v4_from\n\
         # U7 | now, Unix ms | 16 random bytes, hex | uuid_v7_from\n\
         # UL | now, Unix ms | 10 random bytes, hex | ulid_from\n\
         # PW | length asked | seed | password(n, below), below(k): s = s * 6364136223846793005 + 1442695040888963407 (wrapping u64), then (s >> 33) % k\n\
         # TU | n | unix_to_date(n).utc, or - when it fails\n\
         # TD | text | date_to_unix(text), or - when it fails\n",
    );
    for text in PARSE {
        writeln!(out, "P | {} | {}", field(text), field(&parsed(text))).expect("write to a string");
    }
    for text in QUERY {
        let input = Input {
            raw: (*text).to_owned(),
            text: (*text).to_owned(),
            mode: Mode::Calc,
            seq: 1,
        };
        let items = DevUtils.query(&input);
        if items.is_empty() {
            writeln!(out, "QN | {}", field(text)).expect("write to a string");
        }
        for (i, item) in items.iter().enumerate() {
            if item.subtitle == "Invalid JSON" {
                writeln!(out, "JE | {}", field(text)).expect("write to a string");
                continue;
            }
            if item.subtitle == "Local time" {
                continue;
            }
            let value = item.payload["value"].as_str().expect("a text value");
            writeln!(
                out,
                "Q | {} | {i} | {} | {} | {}",
                field(text),
                field(&item.title),
                field(&item.subtitle),
                field(value)
            )
            .expect("write to a string");
        }
    }
    let count: [u8; 16] = std::array::from_fn(|i| u8::try_from(i).expect("small"));
    for bytes in [[0_u8; 16], [0xff; 16], count] {
        writeln!(out, "U4 | {} | {}", hex(&bytes), ids::uuid_v4_from(bytes))
            .expect("write to a string");
    }
    for (now, bytes) in [
        (0x0123_4567_89ab_u64, [0xff; 16]),
        (1_700_000_000_000, count),
        (0, [0; 16]),
    ] {
        let id = ids::uuid_v7_from(now, bytes);
        writeln!(out, "U7 | {now} | {} | {id}", hex(&bytes)).expect("write to a string");
    }
    let ten: [u8; 10] = std::array::from_fn(|i| u8::try_from(i * 25).expect("small"));
    for (now, bytes) in [
        (1_469_918_176_385_u64, [0_u8; 10]),
        (0, [0; 10]),
        (1_700_000_000_000, [0xff; 10]),
        (0xffff_ffff_ffff, ten),
    ] {
        let id = ids::ulid_from(now, bytes);
        writeln!(out, "UL | {now} | {} | {id}", hex(&bytes)).expect("write to a string");
    }
    for (n, seed) in [
        (0_usize, 1_u64),
        (3, 2),
        (4, 3),
        (20, 42),
        (128, 7),
        (500, 9),
    ] {
        let mut s = seed;
        let mut below = |k: usize| {
            s = s
                .wrapping_mul(6_364_136_223_846_793_005)
                .wrapping_add(1_442_695_040_888_963_407);
            usize::try_from((s >> 33) % u64::try_from(k).expect("small")).expect("small")
        };
        let pw = password::password(n, &mut below);
        writeln!(out, "PW | {n} | {seed} | {}", field(&pw)).expect("write to a string");
    }
    for n in [
        1_700_000_000_i64,
        0,
        -1,
        1_700_000_000_000,
        99_999_999_999,
        100_000_000_000,
        253_402_300_799,
        i64::MAX,
    ] {
        let utc = time::unix_to_date(n).map_or_else(|_| "-".to_owned(), |d| d.utc);
        writeln!(out, "TU | {n} | {utc}").expect("write to a string");
    }
    for text in [
        "2023-11-14 22:13:20",
        "2023-11-14T22:13:20",
        "2023-11-14 22:13",
        "2023-11-14T22:13",
        "1970-01-02",
        "2024-02-29",
        "2023-02-29",
        "2023-13-40",
        "yesterday",
        "2026-12-05 10:00",
    ] {
        let secs = time::date_to_unix(text).map_or_else(|_| "-".to_owned(), |s| s.to_string());
        writeln!(out, "TD | {text} | {secs}").expect("write to a string");
    }
    out
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

#[test]
fn devutils_vectors() {
    check_or_write("devutils.txt", &devutils_text());
}

/// Typed text and the os its row holds for. The Rust classifier is the Windows one, so it writes
/// only `windows` rows and `any` rows: links, and text no platform takes as a link or a path. The
/// Mac and Linux path rules (`/`, `~/`, `$HOME/`) are pinned by their own apps' tests.
const LINKS: &[(&str, &str)] = &[
    // links, the same on every platform
    ("any", "https://github.com/x"),
    ("any", "HTTP://Example.com"),
    ("any", "HTTPS://GITHUB.COM/X"),
    ("any", "github.com/x"),
    ("any", "github.com"),
    ("any", "example.org"),
    ("any", "docs.rs.dev:8080/a?b=c"),
    ("any", "http://localhost:3000"),
    ("any", "https://example.com:443/x"),
    ("any", "http://example.com:80"),
    ("any", "https://Example.COM/Path?Q=1#Frag"),
    ("any", "http://127.0.0.1:8080/x"),
    ("any", "sub.example.co.uk/path"),
    ("any", "example.io#top"),
    ("any", "example.dev?q=1"),
    ("any", "github.com/a.exe"),
    // neither a link nor a path anywhere
    ("any", ""),
    ("any", "hello"),
    ("any", "hello world"),
    ("any", "relative/path"),
    ("any", "localhost:3000"),
    ("any", "notes.md"),
    ("any", "main.rs"),
    ("any", "readme.txt"),
    ("any", "a.zip"),
    ("any", "script.py"),
    ("any", "photo.mov"),
    ("any", "example.invalid"),
    ("any", "javascript:alert(1)"),
    ("any", "JavaScript:alert(1)"),
    ("any", "file:///c:/x"),
    ("any", "data:text/html,hi"),
    ("any", "ms-settings:"),
    ("any", "ms-settings:display"),
    ("any", "ftp://x.com"),
    ("any", "two words.com"),
    ("any", "https://exa mple.com"),
    ("any", "https://exa\tmple.com"),
    ("any", "https://a.com\nx"),
    ("any", "line\nbreak.com"),
    ("any", "C:\\a\nb"),
    ("any", "https://bank.com@evil.com"),
    ("any", "https://user:pw@example.com"),
    ("any", "bank.com@evil.com"),
    ("any", "https://"),
    ("any", "example.com:"),
    ("any", "example.com:123456"),
    ("any", "example.com:80a"),
    ("any", "https://example.com:99999"),
    ("any", "-bad.com"),
    ("any", "a-.com"),
    ("any", "a..com"),
    ("any", ".com"),
    ("any", r"example.com\x"),
    // Windows drive paths, variables and the user folder
    ("windows", r"C:\Users\me\Docs"),
    ("windows", "C:/tmp/a"),
    ("windows", r"d:\Program Files\x"),
    ("windows", r"%APPDATA%\Foo"),
    ("windows", r"%appdata%\Foo"),
    ("windows", r"~\Downloads"),
    ("windows", "~/Downloads"),
    ("windows", r"C:\x\report.txt"),
    ("windows", r"C:\x\Report.PDF"),
    ("windows", r"C:\x\a.exe.txt"),
    ("windows", r"C:\x\a.tar.gz"),
    ("windows", r"C:\x\a.pdf."),
    ("windows", r"C:\x\a.py"),
    ("windows", r"C:\x\a.exe"),
    ("windows", r"C:\x\a.appref-ms"),
    ("windows", r"C:\x\setup.msi"),
    ("windows", r"C:\x\plain"),
    ("windows", r"C:\x\a.pdf.exe"),
    ("windows", r"C:\x\COM0"),
    ("windows", r"C:\x\console"),
    ("windows", r"C:\x\LPT10"),
    ("windows", r"\\server\share"),
    ("windows", r"\\?\C:\x"),
    ("windows", r"\\.\PhysicalDrive0"),
    ("windows", r"C:\a\..\b"),
    ("windows", "C:/a/../b"),
    ("windows", r"C:\.."),
    ("windows", "C:foo"),
    ("windows", r"C:\a:stream"),
    ("windows", r#"C:\a"b"#),
    ("windows", r"%TEMP%\x"),
    ("windows", r"%WINDIR%\x"),
    ("windows", "%PATH%"),
    ("windows", "%APPDATA"),
    ("windows", "%APPDATA%foo"),
    ("windows", "%APPDATA%"),
    ("windows", r"C:\CON"),
    ("windows", r"C:\x\con.txt"),
    ("windows", r"C:\x\NUL"),
    ("windows", r"C:\x\aux.tar.gz"),
    ("windows", r"C:\x\Prn \y"),
    ("windows", r"C:\x\COM1"),
    ("windows", r"C:\x\lpt9.log"),
    ("windows", "C:/x/com3/y"),
];

/// The variables the Windows rows expand, as in the classifier's unit test.
fn link_vars() -> HashMap<&'static str, String> {
    HashMap::from([
        ("APPDATA", r"C:\Users\me\AppData\Roaming".to_owned()),
        ("USERPROFILE", r"C:\Users\me".to_owned()),
        ("TEMP", r"\\server\tmp".to_owned()),
    ])
}

/// The row verb for a target: the start of the title `Links::query` shows for it.
fn link_verb(target: &str) -> String {
    let input = Input {
        raw: target.to_owned(),
        text: target.to_owned(),
        mode: Mode::Command,
        seq: 1,
    };
    let items = Links::default().query(&input);
    let title = &items.first().expect("a target gives a row").title;
    title
        .strip_suffix(&format!(" {target}"))
        .expect("the row title ends with the target")
        .to_owned()
}

fn links_text() -> String {
    let mut out = String::from(
        "# Typed links and paths vectors, written by the Rust test links_vectors (FLICK_WRITE_VECTORS=1); never edit by hand.\n\
         # L | os | text | kind | target | verb: classify(text) on that os. kind is url, path or - (neither, then target and verb are -);\n\
         #   target is the normalised URL or the expanded path; verb is the start of the row title, Open or Open folder.\n\
         # os is windows or any (every platform agrees). The Rust classifier is the Windows one, so there are no mac or linux rows;\n\
         #   the Mac and Linux path rules are pinned by their own tests. Windows rows expand APPDATA=C:\\Users\\me\\AppData\\Roaming,\n\
         #   USERPROFILE=C:\\Users\\me and TEMP=\\\\server\\tmp, and no other variable.\n",
    );
    let vars = link_vars();
    for (os, text) in LINKS {
        let (kind, target, verb) = match classify(text, &vars) {
            None => ("-", "-".to_owned(), "-".to_owned()),
            Some(Target::Url(url)) => {
                let verb = link_verb(&url);
                ("url", url, verb)
            }
            Some(Target::Path(path)) => {
                assert_eq!(
                    *os, "windows",
                    "a path is never the same on every os: {text:?}"
                );
                let verb = link_verb(&path);
                ("path", path, verb)
            }
        };
        writeln!(
            out,
            "L | {os} | {} | {kind} | {} | {verb}",
            field(text),
            field(&target)
        )
        .expect("write to a string");
    }
    out
}

#[test]
fn links_vectors() {
    check_or_write("links.txt", &links_text());
}
