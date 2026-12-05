//! UUID v4 and v7 (RFC 9562) and ULID, hand-built over the OS random source.

/// Fills `buf` from the OS random source.
fn fill(buf: &mut [u8]) {
    rand::fill(buf);
}

/// Formats 16 bytes as the 8-4-4-4-12 hex form.
fn format_uuid(b: &[u8; 16]) -> String {
    let mut s = String::with_capacity(36);
    for (i, byte) in b.iter().enumerate() {
        if matches!(i, 4 | 6 | 8 | 10) {
            s.push('-');
        }
        s.push_str(&format!("{byte:02x}"));
    }
    s
}

/// UUID v4 from 16 random bytes: sets version 4 and variant 10.
pub fn uuid_v4_from(mut b: [u8; 16]) -> String {
    b[6] = (b[6] & 0x0f) | 0x40;
    b[8] = (b[8] & 0x3f) | 0x80;
    format_uuid(&b)
}

/// A random UUID v4.
pub fn uuid_v4() -> String {
    let mut b = [0u8; 16];
    fill(&mut b);
    uuid_v4_from(b)
}

/// UUID v7 (RFC 9562 section 5.7): 48-bit Unix ms, version 7, variant 10, random rest.
pub fn uuid_v7_from(now_ms: u64, mut b: [u8; 16]) -> String {
    b[..6].copy_from_slice(&now_ms.to_be_bytes()[2..]);
    b[6] = (b[6] & 0x0f) | 0x70;
    b[8] = (b[8] & 0x3f) | 0x80;
    format_uuid(&b)
}

/// A UUID v7 for `now_ms` (Unix milliseconds).
pub fn uuid_v7(now_ms: u64) -> String {
    let mut b = [0u8; 16];
    fill(&mut b);
    uuid_v7_from(now_ms, b)
}

/// Crockford base32 alphabet (no I, L, O, U).
const CROCKFORD: &[u8; 32] = b"0123456789ABCDEFGHJKMNPQRSTVWXYZ";

/// ULID: 48-bit Unix ms then 80 random bits, 26 Crockford base32 characters.
pub fn ulid_from(now_ms: u64, rand: [u8; 10]) -> String {
    let mut v: u128 = u128::from(now_ms & 0xffff_ffff_ffff) << 80;
    for (i, byte) in rand.iter().enumerate() {
        v |= u128::from(*byte) << (72 - 8 * i);
    }
    (0..26)
        .map(|i| CROCKFORD[((v >> (125 - 5 * i)) & 31) as usize] as char)
        .collect()
}

/// A ULID for `now_ms` (Unix milliseconds). Not monotonic within one millisecond.
pub fn ulid(now_ms: u64) -> String {
    let mut r = [0u8; 10];
    fill(&mut r);
    ulid_from(now_ms, r)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn layout_ok(u: &str, version: char) {
        assert_eq!(u.len(), 36);
        let parts: Vec<&str> = u.split('-').collect();
        assert_eq!(
            parts.iter().map(|p| p.len()).collect::<Vec<_>>(),
            [8, 4, 4, 4, 12]
        );
        assert_eq!(parts[2].chars().next(), Some(version));
        assert!(matches!(
            parts[3].chars().next(),
            Some('8' | '9' | 'a' | 'b')
        ));
        assert!(u.chars().all(|c| c == '-' || c.is_ascii_hexdigit()));
    }

    #[test]
    fn v4_sets_version_and_variant() {
        layout_ok(&uuid_v4_from([0xff; 16]), '4');
        layout_ok(&uuid_v4_from([0; 16]), '4');
        layout_ok(&uuid_v4(), '4');
        assert_ne!(uuid_v4(), uuid_v4());
    }

    #[test]
    fn v7_holds_the_timestamp() {
        // 0x0123_4567_89ab ms, random bytes all ones.
        let u = uuid_v7_from(0x0123_4567_89ab, [0xff; 16]);
        layout_ok(&u, '7');
        assert!(u.starts_with("01234567-89ab-7"));
        layout_ok(&uuid_v7(1_700_000_000_000), '7');
    }

    #[test]
    fn ulid_format_and_timestamp() {
        let u = ulid_from(1_469_918_176_385, [0; 10]);
        assert_eq!(u.len(), 26);
        // 1469918176385 in Crockford base32, ten characters.
        assert!(u.starts_with("01ARYZ6S41"));
        assert!(u.ends_with("0000000000000000"));
        assert_eq!(ulid_from(0, [0; 10]), "0".repeat(26));
        let r = ulid(1_700_000_000_000);
        assert_eq!(r.len(), 26);
        assert!(r.bytes().all(|b| CROCKFORD.contains(&b)));
        assert!(r.starts_with('0'));
    }
}
