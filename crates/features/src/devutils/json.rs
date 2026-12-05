//! JSON pretty printing.

use super::DevError;

/// Re-indents `text` with two spaces. Invalid JSON is an error carrying the parser's message.
pub fn json_format(text: &str) -> Result<String, DevError> {
    let v: serde_json::Value =
        serde_json::from_str(text).map_err(|e| DevError::Json(e.to_string()))?;
    serde_json::to_string_pretty(&v).map_err(|e| DevError::Json(e.to_string()))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pretty_prints() {
        assert_eq!(
            json_format(r#"{"a":1,"b":[true,null]}"#).ok().as_deref(),
            Some("{\n  \"a\": 1,\n  \"b\": [\n    true,\n    null\n  ]\n}")
        );
        assert_eq!(json_format("[]").ok().as_deref(), Some("[]"));
    }

    #[test]
    fn invalid_json_is_an_error_not_a_panic() {
        for bad in ["{", "{\"a\":}", "nope", "", "{'a':1}"] {
            assert!(matches!(json_format(bad), Err(DevError::Json(_))), "{bad}");
        }
    }
}
