//! Unix timestamps and calendar dates.

use super::DevError;
use chrono::{DateTime, Local, NaiveDate, NaiveDateTime, Utc};

/// Values at or above this are read as milliseconds (year 5138 in seconds).
const MS_FROM: i64 = 100_000_000_000;

/// A timestamp as UTC and local text.
#[derive(Debug, PartialEq, Eq)]
pub struct Dates {
    /// `YYYY-MM-DD HH:MM:SS UTC`.
    pub utc: String,
    /// The same instant in the local zone with its offset.
    pub local: String,
}

/// Seconds (or milliseconds for 12+ digit values) since the Unix epoch, as dates.
pub fn unix_to_date(n: i64) -> Result<Dates, DevError> {
    let dt: DateTime<Utc> = if n.abs() >= MS_FROM {
        DateTime::from_timestamp_millis(n)
    } else {
        DateTime::from_timestamp(n, 0)
    }
    .ok_or(DevError::Time)?;
    Ok(Dates {
        utc: dt.format("%Y-%m-%d %H:%M:%S UTC").to_string(),
        local: dt
            .with_timezone(&Local)
            .format("%Y-%m-%d %H:%M:%S %:z")
            .to_string(),
    })
}

/// `YYYY-MM-DD`, `YYYY-MM-DD HH:MM` or `YYYY-MM-DD HH:MM:SS` (also with `T`), read as UTC, to Unix seconds.
pub fn date_to_unix(text: &str) -> Result<i64, DevError> {
    let t = text.trim();
    for fmt in [
        "%Y-%m-%d %H:%M:%S",
        "%Y-%m-%dT%H:%M:%S",
        "%Y-%m-%d %H:%M",
        "%Y-%m-%dT%H:%M",
    ] {
        if let Ok(d) = NaiveDateTime::parse_from_str(t, fmt) {
            return Ok(d.and_utc().timestamp());
        }
    }
    NaiveDate::parse_from_str(t, "%Y-%m-%d")
        .ok()
        .and_then(|d| d.and_hms_opt(0, 0, 0))
        .map(|d| d.and_utc().timestamp())
        .ok_or(DevError::Time)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn unix_to_utc() {
        assert_eq!(
            unix_to_date(1_700_000_000).map(|d| d.utc).ok().as_deref(),
            Some("2023-11-14 22:13:20 UTC")
        );
        assert_eq!(
            unix_to_date(0).map(|d| d.utc).ok().as_deref(),
            Some("1970-01-01 00:00:00 UTC")
        );
        // Milliseconds are detected by size.
        assert_eq!(
            unix_to_date(1_700_000_000_000)
                .map(|d| d.utc)
                .ok()
                .as_deref(),
            Some("2023-11-14 22:13:20 UTC")
        );
        assert!(unix_to_date(i64::MAX).is_err());
    }

    #[test]
    fn local_text_has_an_offset() {
        let d = unix_to_date(1_700_000_000).unwrap();
        assert!(d.local.starts_with("2023-11-1"));
        assert!(d.local.contains('+') || d.local.contains('-'));
    }

    #[test]
    fn date_to_unix_utc() {
        assert_eq!(
            date_to_unix("2023-11-14 22:13:20").ok(),
            Some(1_700_000_000)
        );
        assert_eq!(date_to_unix("2023-11-14T22:13").ok(), Some(1_699_999_980));
        assert_eq!(date_to_unix("1970-01-02").ok(), Some(86_400));
        assert!(date_to_unix("yesterday").is_err());
        assert!(date_to_unix("2023-13-40").is_err());
    }

    #[test]
    fn both_ways_agree() {
        let secs = date_to_unix("2026-12-05 10:00").unwrap();
        assert_eq!(
            unix_to_date(secs).map(|d| d.utc).ok().as_deref(),
            Some("2026-12-05 10:00:00 UTC")
        );
    }
}
