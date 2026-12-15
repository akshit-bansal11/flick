//! A top-level ISO BMFF (MP4) box scanner, used to check that recordings are fragmented and so
//! survive a crash up to the last fragment.

/// A box type, such as `*b"moof"`.
pub type FourCc = [u8; 4];

/// Top-level boxes in order, as (type, size in bytes). Stops at the first box that is cut off or
/// malformed, so a file truncated mid-write still lists every complete box before the cut.
pub fn boxes(data: &[u8]) -> Vec<(FourCc, u64)> {
    let mut out = Vec::new();
    let mut at = 0usize;
    while let Some(head) = data.get(at..at + 8) {
        let size32 = u32::from_be_bytes([head[0], head[1], head[2], head[3]]);
        let kind: FourCc = [head[4], head[5], head[6], head[7]];
        let size = match size32 {
            0 => (data.len() - at) as u64,
            1 => match data.get(at + 8..at + 16) {
                Some(b) => u64::from_be_bytes([b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]]),
                None => break,
            },
            n => u64::from(n),
        };
        let header = if size32 == 1 { 16 } else { 8 };
        let Some(end) = usize::try_from(size).ok().and_then(|s| at.checked_add(s)) else {
            break;
        };
        if size < header || end > data.len() {
            break;
        }
        out.push((kind, size));
        at = end;
    }
    out
}

/// Whether `data` is a fragmented MP4: a `moov` plus at least one `moof`.
pub fn is_fragmented(data: &[u8]) -> bool {
    let b = boxes(data);
    b.iter().any(|(k, _)| k == b"moov") && b.iter().any(|(k, _)| k == b"moof")
}

#[cfg(test)]
mod tests {
    use super::*;

    fn bx(kind: &[u8; 4], body: usize) -> Vec<u8> {
        let mut v = u32::try_from(8 + body).unwrap().to_be_bytes().to_vec();
        v.extend_from_slice(kind);
        v.resize(8 + body, 0);
        v
    }

    fn file(kinds: &[&[u8; 4]]) -> Vec<u8> {
        kinds.iter().flat_map(|k| bx(k, 16)).collect()
    }

    #[test]
    fn fragmented_file_is_fragmented() {
        let f = file(&[b"ftyp", b"moov", b"moof", b"mdat", b"moof", b"mdat"]);
        assert!(is_fragmented(&f));
        assert_eq!(boxes(&f).len(), 6);
    }

    #[test]
    fn plain_file_is_not() {
        assert!(!is_fragmented(&file(&[b"ftyp", b"moov", b"mdat"])));
        assert!(!is_fragmented(&file(&[b"ftyp", b"mdat", b"moov"])));
    }

    #[test]
    fn truncated_tail_is_ignored() {
        let f = file(&[b"ftyp", b"moov", b"moof", b"mdat"]);
        let cut = &f[..f.len() - 5];
        let b = boxes(cut);
        assert_eq!(b.len(), 3);
        assert_eq!(b[2], (*b"moof", 24));
        assert!(is_fragmented(cut));
        assert!(boxes(&f[..3]).is_empty());
    }

    #[test]
    fn large_size_and_bad_size() {
        let mut f = 1u32.to_be_bytes().to_vec();
        f.extend_from_slice(b"mdat");
        f.extend_from_slice(&20u64.to_be_bytes());
        f.extend_from_slice(&[0; 4]);
        assert_eq!(boxes(&f), vec![(*b"mdat", 20)]);
        let mut bad = 4u32.to_be_bytes().to_vec();
        bad.extend_from_slice(b"free");
        assert!(boxes(&bad).is_empty());
    }
}
