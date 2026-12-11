//! Time-zone conversion: "5pm ist in pst", "1:30 indian to sydney", "9am new york to india",
//! "now in usa".
//!
//! A place is an IANA city (`kolkata`, `new york`), a full IANA id (`asia/kolkata`), or a country,
//! demonym or abbreviation from `data/zones.tsv`, the table the Mac and Linux apps share. A country
//! with several clocks gives one row per zone. A time without am/pm is 24-hour and the note says
//! so; a time without a source place is the computer's own time.

use chrono::{DateTime, NaiveDate, NaiveTime, TimeZone, Utc};
use chrono_tz::{TZ_VARIANTS, Tz};
use std::collections::HashMap;
use std::sync::LazyLock;

/// Countries, demonyms and abbreviations; format in the file's header.
const PLACES_TSV: &str = include_str!("../../data/zones.tsv");

/// Most rows one question gives; no place in the table has more zones.
const MAX_ROWS: usize = 8;
/// Longest input read, in bytes.
const MAX_LEN: usize = 100;
/// Most words read.
const MAX_WORDS: usize = 12;
/// Longest place name looked up, in bytes (the longest IANA id has 32).
const MAX_NAME: usize = 40;

/// The IANA areas whose ids give city names; legacy ids (`US/Eastern`, `Etc/GMT+5`, `Japan`)
/// work only as full ids or not at all.
const AREAS: &[&str] = &[
    "Africa",
    "America",
    "Antarctica",
    "Arctic",
    "Asia",
    "Atlantic",
    "Australia",
    "Europe",
    "Indian",
    "Pacific",
];

/// One zone of a place; the label tells the zones of a multi-zone place apart.
#[derive(Clone, Copy)]
struct Zone {
    tz: Tz,
    label: &'static str,
}

/// Lookup key: lowercase, with `_` and `-` read as spaces.
fn key(name: &str) -> String {
    name.to_lowercase().replace(['_', '-'], " ")
}

/// Every place name: cities and full ids first, then the table, which wins over a city of the same
/// name. Two ids with the same city name (`America/Buenos_Aires`, `America/Argentina/Buenos_Aires`)
/// give the city to the one that sorts first.
static PLACES: LazyLock<HashMap<String, Vec<Zone>>> = LazyLock::new(|| {
    let mut all = TZ_VARIANTS.to_vec();
    all.sort_by_key(|tz| tz.name());
    let mut map = HashMap::new();
    for tz in all {
        let name = tz.name();
        let Some((area, _)) = name.split_once('/') else {
            continue;
        };
        let one = vec![Zone { tz, label: "" }];
        if AREAS.contains(&area) {
            let city = name.rsplit('/').next().unwrap_or(name);
            map.entry(key(city)).or_insert_with(|| one.clone());
        }
        map.insert(key(name), one);
    }
    for line in PLACES_TSV.lines() {
        if line.starts_with('#') {
            continue;
        }
        let Some((names, zones)) = line.split_once('\t') else {
            continue;
        };
        let zones: Option<Vec<Zone>> = zones
            .split(',')
            .map(|z| {
                let (id, label) = z.split_once('=').unwrap_or((z, ""));
                id.parse::<Tz>().ok().map(|tz| Zone { tz, label })
            })
            .collect();
        let Some(zones) = zones else {
            continue;
        };
        for name in names.split(',') {
            map.insert(key(name), zones.clone());
        }
    }
    map
});

/// Builds the place table off the keystroke path; `Math::start` calls it.
pub fn warm() {
    let _ = LazyLock::force(&PLACES);
}

/// The zones of the place `words` name.
fn place(words: &[&str]) -> Option<&'static [Zone]> {
    let name = words.join(" ");
    if name.is_empty() || name.len() > MAX_NAME {
        return None;
    }
    let places: &'static HashMap<String, Vec<Zone>> = &PLACES;
    places.get(&key(&name)).map(Vec::as_slice)
}

/// A zone of a multi-zone place as its row shows it: "Eastern (New York)".
fn shown(z: &Zone) -> String {
    let city =
        z.tz.name()
            .rsplit('/')
            .next()
            .unwrap_or_default()
            .replace('_', " ");
    format!("{} ({city})", z.label)
}

/// Parses "5pm", "5:30pm", "17:30", with an optional separate "pm" token. Returns the time, the
/// tokens used and whether am or pm was given (without it the time is 24-hour).
fn parse_time(toks: &[&str]) -> Option<(NaiveTime, usize, bool)> {
    let first = *toks.first()?;
    let (body, mut pm) = match first.strip_suffix("pm") {
        Some(b) => (b, Some(true)),
        None => match first.strip_suffix("am") {
            Some(b) => (b, Some(false)),
            None => (first, None),
        },
    };
    let mut used = 1;
    if pm.is_none()
        && let Some(&m) = toks.get(1)
        && (m == "am" || m == "pm")
    {
        pm = Some(m == "pm");
        used = 2;
    }
    let (h, m) = match body.split_once(':') {
        Some((h, m)) => (h.parse::<u32>().ok()?, m.parse::<u32>().ok()?),
        None => (body.parse::<u32>().ok()?, 0),
    };
    let h = match pm {
        Some(p) => {
            if !(1..=12).contains(&h) {
                return None;
            }
            h % 12 + if p { 12 } else { 0 }
        }
        None => h,
    };
    Some((NaiveTime::from_hms_opt(h, m, 0)?, used, pm.is_some()))
}

/// `time` today in `zone`: the instant and the zone's date. `None` in a DST gap.
fn at<Z: TimeZone>(
    zone: &Z,
    now: DateTime<Utc>,
    time: NaiveTime,
) -> Option<(DateTime<Utc>, NaiveDate)> {
    let date = now.with_timezone(zone).date_naive();
    let instant = zone.from_local_datetime(&date.and_time(time)).earliest()?;
    Some((instant.with_timezone(&Utc), date))
}

/// What a time-zone question gives.
#[derive(Debug, PartialEq, Eq)]
pub struct Conversion {
    /// One row per zone, in order: the text shown and copied, such as "7:00 AM SYDNEY" or
    /// "7:00 AM Eastern (New York)".
    pub rows: Vec<String>,
    /// Shown after the typed text in every row's subtitle: "1:30 read as 24-hour time" and
    /// "from your time", joined by " · "; empty when neither applies.
    pub note: String,
}

/// Converts a zone expression at `now`, reading a time with no source place in `local` (the
/// computer's zone; tests pass a fixed one). `None` when the text is not one.
///
/// A multi-zone destination gives a row per zone; a multi-zone source gives a row per source zone
/// ("7:30 PM INDIA from Eastern (New York)"); both multi-zone gives nothing (type a city).
pub fn convert<L: TimeZone>(text: &str, now: DateTime<Utc>, local: &L) -> Option<Conversion> {
    if text.len() > MAX_LEN {
        return None;
    }
    let lower = text.trim().to_lowercase();
    let toks: Vec<&str> = lower.split_whitespace().collect();
    if toks.len() < 3 || toks.len() > MAX_WORDS {
        return None;
    }
    (1..toks.len() - 1)
        .filter(|&i| toks[i] == "in" || toks[i] == "to")
        .find_map(|i| convert_split(&toks[..i], &toks[i + 1..], now, local))
}

/// `left` is "now" or a time with an optional source place, `right` the destination place.
fn convert_split<L: TimeZone>(
    left: &[&str],
    right: &[&str],
    now: DateTime<Utc>,
    local: &L,
) -> Option<Conversion> {
    let dst = place(right)?;
    let mut notes = Vec::new();
    // Each source zone: the instant, its date there, and the row suffix naming it.
    let sources: Vec<(DateTime<Utc>, NaiveDate, String)> = if *left == ["now"] {
        vec![(now, now.with_timezone(local).date_naive(), String::new())]
    } else {
        let (time, used, ampm) = parse_time(left)?;
        if !ampm {
            notes.push(format!("{} read as 24-hour time", left[0]));
        }
        if used == left.len() {
            notes.push("from your time".to_owned());
            let (instant, date) = at(local, now, time)?;
            vec![(instant, date, String::new())]
        } else {
            let src = place(&left[used..])?;
            if src.len() > 1 && dst.len() > 1 {
                return None;
            }
            // A source zone where the time falls in a DST gap gives no row; the others still do.
            let sources: Vec<_> = src
                .iter()
                .take(MAX_ROWS)
                .filter_map(|z| {
                    let (instant, date) = at(&z.tz, now, time)?;
                    let from = if src.len() > 1 {
                        format!(" from {}", shown(z))
                    } else {
                        String::new()
                    };
                    Some((instant, date, from))
                })
                .collect();
            if sources.is_empty() {
                return None;
            }
            sources
        }
    };
    let dst_name = right.join(" ").to_uppercase();
    let mut rows = Vec::new();
    for (instant, date, from) in &sources {
        for z in dst.iter().take(MAX_ROWS) {
            let out = instant.with_timezone(&z.tz);
            let day = match out.date_naive().signed_duration_since(*date).num_days() {
                d if d > 0 => " (next day)",
                d if d < 0 => " (previous day)",
                _ => "",
            };
            let name = if dst.len() > 1 {
                shown(z)
            } else {
                dst_name.clone()
            };
            rows.push(format!("{}{day} {name}{from}", out.format("%-I:%M %p")));
        }
    }
    Some(Conversion {
        rows,
        note: notes.join(" · "),
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use chrono::Offset;

    /// The computer's zone in these tests, so they never depend on the machine's.
    const LOCAL: Tz = Tz::Europe__Berlin;

    fn at_month(month: u32) -> DateTime<Utc> {
        Utc.with_ymd_and_hms(2026, month, 15, 12, 0, 0).unwrap()
    }

    fn conv(text: &str, month: u32) -> Option<Conversion> {
        convert(text, at_month(month), &LOCAL)
    }

    fn rows(text: &str, month: u32) -> Vec<String> {
        conv(text, month).map(|c| c.rows).unwrap_or_default()
    }

    #[test]
    fn ist_to_pst_winter_and_summer() {
        // 17:00 IST = 11:30 UTC = 03:30 PST; in July PDT gives 04:30.
        assert_eq!(rows("5pm ist in pst", 1), ["3:30 AM PST"]);
        assert_eq!(rows("5pm ist in pst", 7), ["4:30 AM PST"]);
    }

    #[test]
    fn day_shift_and_now() {
        assert_eq!(rows("17:30 utc to jst", 1), ["2:30 AM (next day) JST"]);
        assert_eq!(rows("now in tokyo", 1), ["9:00 PM TOKYO"]);
        assert_eq!(conv("now in tokyo", 1).unwrap().note, "");
    }

    #[test]
    fn demonym_and_city_any_case() {
        // 01:30 IST on 15 Jan = 20:00 UTC on 14 Jan = 07:00 AEDT on 15 Jan.
        let c = conv("1:30 Indian to Sydney", 1).unwrap();
        assert_eq!(c.rows, ["7:00 AM SYDNEY"]);
        assert_eq!(c.note, "1:30 read as 24-hour time");
        // July: AEST is UTC+10.
        assert_eq!(rows("1:30 indian to sydney", 7), ["6:00 AM SYDNEY"]);
    }

    #[test]
    fn am_pm_gives_no_note() {
        // 13:30 IST = 08:00 UTC = 19:00 AEDT.
        let c = conv("1:30pm indian to sydney", 1).unwrap();
        assert_eq!(c.rows, ["7:00 PM SYDNEY"]);
        assert_eq!(c.note, "");
    }

    #[test]
    fn multi_word_cities_and_full_ids() {
        // 09:00 EST = 14:00 UTC = 19:30 IST; in July EDT gives 18:30.
        assert_eq!(rows("9am new york to india", 1), ["7:30 PM INDIA"]);
        assert_eq!(rows("9am new york to india", 7), ["6:30 PM INDIA"]);
        assert_eq!(rows("9am new_york to india", 1), ["7:30 PM INDIA"]);
        assert_eq!(rows("12:00 asia/kolkata to london", 1), ["6:30 AM LONDON"]);
        assert_eq!(
            rows("12:00 kolkata to los angeles", 1),
            ["10:30 PM (previous day) LOS ANGELES"]
        );
    }

    #[test]
    fn multi_zone_destination_gives_labelled_rows() {
        assert_eq!(
            rows("now in usa", 1),
            [
                "7:00 AM Eastern (New York)",
                "6:00 AM Central (Chicago)",
                "5:00 AM Mountain (Denver)",
                "5:00 AM Arizona (Phoenix)",
                "4:00 AM Pacific (Los Angeles)",
                "3:00 AM Alaska (Anchorage)",
                "2:00 AM Hawaii (Honolulu)",
            ]
        );
        assert_eq!(rows("1:30 indian to american", 1).len(), 7);
    }

    #[test]
    fn multi_zone_source_gives_a_row_per_source_zone() {
        let r = rows("9am usa to india", 1);
        assert_eq!(r.len(), 7);
        assert_eq!(r[0], "7:30 PM INDIA from Eastern (New York)");
        assert_eq!(r[1], "8:30 PM INDIA from Central (Chicago)");
        // Both sides multi-zone: no answer.
        assert_eq!(conv("9am usa to russia", 1), None);
    }

    #[test]
    fn a_dst_gap_drops_only_its_own_source_rows() {
        // 8 March 2026: 2:30 does not exist where US clocks jump from 2:00 to 3:00; Arizona and
        // Hawaii keep standard time. 2:30 MST = 9:30 UTC = 15:00 IST; 2:30 HST = 12:30 UTC.
        let now = Utc.with_ymd_and_hms(2026, 3, 8, 12, 0, 0).unwrap();
        let c = convert("2:30 usa to india", now, &LOCAL).unwrap();
        assert_eq!(
            c.rows,
            [
                "3:00 PM INDIA from Arizona (Phoenix)",
                "6:00 PM INDIA from Hawaii (Honolulu)",
            ]
        );
        // A single source zone in its gap still gives no answer.
        assert_eq!(convert("2:30 new york to india", now, &LOCAL), None);
    }

    #[test]
    fn no_source_is_your_time() {
        // 18:00 in Berlin (UTC+1 in January) = 17:00 UTC = 22:30 IST.
        let c = conv("6pm to ist", 1).unwrap();
        assert_eq!(c.rows, ["10:30 PM IST"]);
        assert_eq!(c.note, "from your time");
        // July: Berlin is UTC+2.
        assert_eq!(rows("6pm to ist", 7), ["9:30 PM IST"]);
        // Another computer zone gives another answer.
        let c = convert("6pm to ist", at_month(1), &Tz::UTC).unwrap();
        assert_eq!(c.rows, ["11:30 PM IST"]);
        let c = conv("1:30 to sydney", 1).unwrap();
        assert_eq!(c.note, "1:30 read as 24-hour time · from your time");
    }

    #[test]
    fn rejects_garbage() {
        for s in [
            "hello",
            "5pm xyz in pst",
            "25pm ist in pst",
            "13pm ist in pst",
            "25:00 utc to ist",
            "5pm ist in",
            "2 kg to lb",
            "12 in to cm",
            "1:30 foo to bar",
            "1:30 india to atlantis",
            "5pm india to gb",
            "1 2 3 4 5 6 7 8 9 10 11 12 13 in india",
        ] {
            assert_eq!(conv(s, 1), None, "{s}");
        }
        let long = format!("5pm india to {}", "a".repeat(MAX_NAME + 1));
        assert_eq!(conv(&long, 1), None);
    }

    /// The shared table parses fully: every id is known, labels appear exactly on multi-zone
    /// places, no name is listed twice, and the zones of one place keep different clocks.
    #[test]
    fn table_is_valid() {
        let mut seen = std::collections::HashSet::new();
        let jan = at_month(1).naive_utc();
        let jul = at_month(7).naive_utc();
        for line in PLACES_TSV.lines() {
            if line.starts_with('#') || line.is_empty() {
                continue;
            }
            let (names, zones) = line.split_once('\t').expect(line);
            for n in names.split(',') {
                assert!(
                    !n.is_empty() && n == n.trim() && n == n.to_lowercase(),
                    "{line}"
                );
                assert!(seen.insert(n), "{n} listed twice");
            }
            let zones: Vec<&str> = zones.split(',').collect();
            assert!(zones.len() <= MAX_ROWS, "{line}");
            let mut clocks = Vec::new();
            for z in &zones {
                let (id, label) = z.split_once('=').unwrap_or((z, ""));
                let tz: Tz = id.parse().expect(id);
                assert_eq!(label.is_empty(), zones.len() == 1, "{line}");
                let off = |t| tz.offset_from_utc_datetime(&t).fix().local_minus_utc();
                let clock = (off(jan), off(jul));
                assert!(!clocks.contains(&clock), "{id} repeats a clock in {line}");
                clocks.push(clock);
            }
        }
        assert!(seen.len() > 300);
    }
}
