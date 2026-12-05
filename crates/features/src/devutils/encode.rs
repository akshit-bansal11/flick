//! Base64 and percent-encoding.

use super::DevError;
use base64::Engine;
use base64::engine::general_purpose::STANDARD;
use percent_encoding::{AsciiSet, NON_ALPHANUMERIC, percent_decode_str, utf8_percent_encode};

/// Everything except the RFC 3986 unreserved characters.
const COMPONENT: &AsciiSet = &NON_ALPHANUMERIC
    .remove(b'-')
    .remove(b'_')
    .remove(b'.')
    .remove(b'~');

/// Standard base64 with padding.
pub fn base64_encode(text: &str) -> String {
    STANDARD.encode(text.as_bytes())
}

/// Decodes standard base64 to UTF-8 text.
pub fn base64_decode(text: &str) -> Result<String, DevError> {
    let bytes = STANDARD.decode(text.trim()).map_err(|_| DevError::Base64)?;
    String::from_utf8(bytes).map_err(|_| DevError::NotText)
}

/// Percent-encodes everything but unreserved characters.
pub fn url_encode(text: &str) -> String {
    utf8_percent_encode(text, COMPONENT).to_string()
}

/// Decodes percent escapes to UTF-8 text.
pub fn url_decode(text: &str) -> Result<String, DevError> {
    percent_decode_str(text)
        .decode_utf8()
        .map(|c| c.into_owned())
        .map_err(|_| DevError::NotText)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn base64_known_and_round_trip() {
        assert_eq!(base64_encode("hello"), "aGVsbG8=");
        assert_eq!(base64_decode("aGVsbG8=").ok().as_deref(), Some("hello"));
        let s = "héllo wörld ✓";
        assert_eq!(base64_decode(&base64_encode(s)).ok().as_deref(), Some(s));
        assert!(base64_decode("not base64!!").is_err());
        // Valid base64 of invalid UTF-8.
        assert!(base64_decode("/w==").is_err());
    }

    #[test]
    fn url_known_and_round_trip() {
        assert_eq!(url_encode("a b&c=d/é"), "a%20b%26c%3Dd%2F%C3%A9");
        assert_eq!(url_encode("A-z_0.9~"), "A-z_0.9~");
        let s = "q=rust lang&x=ü?";
        assert_eq!(url_decode(&url_encode(s)).ok().as_deref(), Some(s));
        assert!(url_decode("%FF").is_err());
    }
}
