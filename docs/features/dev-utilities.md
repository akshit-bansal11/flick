# Developer utilities

Generate IDs and passwords, encode and hash text, convert timestamps and format JSON, all after typing `=` (Calc). Everything runs on your machine. Enter copies the row's result.

## How to use it

| Type | Result |
| --- | --- |
| `uuid` or `uuid v4` | A random UUID v4. |
| `uuid v7` | A UUID v7: the current time in the first 48 bits, random bits after. |
| `ulid` | A ULID: 26 Crockford base32 characters, time first. |
| `password` or `password 32` | A random password. Length 4 to 128, default 20. It always has a lowercase letter, an uppercase letter, a digit and a symbol. |
| `b64 enc hello` or `base64 encode hello` | Base64 of the text. |
| `b64 dec aGVsbG8=` | The text behind a base64 string. |
| `url enc a b&c` | Percent-encoded text. |
| `url dec a%20b` | Decoded text. |
| `sha256 abc` | SHA-256 as lowercase hex. |
| `sha512 abc` | SHA-512 as lowercase hex. |
| `ts` | The current time as Unix seconds, Unix milliseconds and ISO 8601 in UTC. |
| `ts 1700000000` | That Unix time as a UTC date and as a local date. A number with 12 or more digits is read as milliseconds. |
| `ts 2026-12-05 10:00` | The Unix seconds and milliseconds of that date, read as UTC. `YYYY-MM-DD`, `HH:MM` and `HH:MM:SS` forms work. |
| `json {"a":1}` | The JSON re-indented with two spaces. Invalid JSON shows the parser's message as a row. |

Anything else shows no developer rows. The words are not case-sensitive.

## Notes

- Random values come from the operating system's random source. A new one appears each time the text changes.
- SHA-1 and MD5 are not offered. They are broken for security use, and Flick adds no extra libraries for them.
- Plain search and `>` never show these rows. They appear only after `=`.
- Nothing is logged, saved or sent anywhere.

## Options

Settings, Prefixes, Developer utilities: on or off (default on).
