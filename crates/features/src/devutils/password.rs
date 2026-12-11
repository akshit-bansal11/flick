//! Random passwords.

/// Shortest password produced.
pub const MIN_LEN: usize = 4;
/// Longest password produced.
pub const MAX_LEN: usize = 128;
/// Length used when none is given.
pub const DEFAULT_LEN: usize = 20;

const LOWER: &[u8] = b"abcdefghijklmnopqrstuvwxyz";
const UPPER: &[u8] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZ";
const DIGIT: &[u8] = b"0123456789";
const SYMBOL: &[u8] = b"!@#$%^&*()-_=+[]{};:,.?";

/// A uniform random number below `n` (`n > 0`) from the OS source, by rejection sampling.
pub fn random_below(n: usize) -> usize {
    let n = n.max(1) as u64;
    let zone = u64::MAX - u64::MAX % n;
    loop {
        let mut b = [0u8; 8];
        rand::fill(&mut b);
        let v = u64::from_le_bytes(b);
        if v < zone {
            return (v % n) as usize;
        }
    }
}

/// A password of `n` characters (clamped to 4..=128) with at least one lower, upper, digit and
/// symbol. `below(k)` must return a uniform number in `0..k`.
pub fn password(n: usize, below: &mut impl FnMut(usize) -> usize) -> String {
    let n = n.clamp(MIN_LEN, MAX_LEN);
    let all: Vec<u8> = [LOWER, UPPER, DIGIT, SYMBOL].concat();
    let mut out: Vec<u8> = [LOWER, UPPER, DIGIT, SYMBOL]
        .iter()
        .map(|set| set[below(set.len())])
        .collect();
    while out.len() < n {
        out.push(all[below(all.len())]);
    }
    // Fisher-Yates, so the guaranteed classes are not always first.
    for i in (1..out.len()).rev() {
        out.swap(i, below(i + 1));
    }
    out.into_iter().map(char::from).collect()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn pw(n: usize) -> String {
        password(n, &mut random_below)
    }

    #[test]
    fn length_is_clamped() {
        assert_eq!(pw(0).len(), MIN_LEN);
        assert_eq!(pw(3).len(), MIN_LEN);
        assert_eq!(pw(20).len(), 20);
        assert_eq!(pw(128).len(), 128);
        assert_eq!(pw(10_000).len(), MAX_LEN);
    }

    #[test]
    fn every_class_is_present() {
        for n in [4, 5, 20, 128] {
            for _ in 0..50 {
                let p = pw(n);
                assert!(p.bytes().any(|b| b.is_ascii_lowercase()), "{p}");
                assert!(p.bytes().any(|b| b.is_ascii_uppercase()), "{p}");
                assert!(p.bytes().any(|b| b.is_ascii_digit()), "{p}");
                assert!(p.bytes().any(|b| SYMBOL.contains(&b)), "{p}");
            }
        }
    }

    #[test]
    fn only_allowed_characters_and_not_constant() {
        let p = pw(128);
        assert!(
            p.bytes()
                .all(|b| b.is_ascii_alphanumeric() || SYMBOL.contains(&b))
        );
        assert_ne!(pw(20), pw(20));
    }

    #[test]
    fn random_below_stays_in_range() {
        for k in [1, 2, 7, 90] {
            assert!((0..200).all(|_| random_below(k) < k));
        }
    }
}
