# Time zones

Convert a time from one place to another after typing `=` (Calc). Everything runs on your machine. Enter copies the row's result.

## How to use it

| Type | Result |
| --- | --- |
| `5pm ist in pst` | The time in the second place: `3:30 AM PST` (in January). `in` and `to` both work. |
| `9am new york to india` | Any city in the IANA time zone database, also with several words: `new york`, `los angeles`, `sao paulo`. |
| `1:30 indian to sydney` | Countries and their people: `india` or `indian`, `japan` or `japanese`, `uk` or `british`, `usa`, `us` or `american`. |
| `17:30 asia/kolkata to london` | Full IANA zone names. |
| `1:30 to sydney` | No first place: the time is your computer's time, and the row says "from your time". |
| `now in tokyo` | The current time there. |
| `now in usa` | A country with several time zones gives one row per zone: `7:00 AM Eastern (New York)`, `6:00 AM Central (Chicago)` and so on. |

The words are not case-sensitive, and `_` or `-` count as spaces (`new_york`, `port-au-prince`).

## Notes

- A time without am or pm is 24-hour time: `1:30` is 1:30 at night, and the row says "1:30 read as 24-hour time". `1:30pm` shows no note.
- The answer says `(next day)` or `(previous day)` when the date changes.
- Summer time is applied: `pst` in July gives Pacific daylight time.
- Abbreviations are ambiguous, so Flick picks one: IST is India, CST is US Central, BST is British Summer Time.
- A country with several zones in the first place, such as `9am usa to india`, gives a row per zone of that country, each ending with "from Eastern (New York)" and so on. When both places have several zones, there is no answer: type a city for one of them.
- Countries list their main zones only: one per distinct clock, at most 8. Zones that cover only outlying islands or a small area are left out, and Russia shows 8 of its 11 clocks (not Kaliningrad, Magadan or Kamchatka). Type the city to reach them: `now in kamchatka`, `9am india to galapagos`.
- The list of countries, demonyms and abbreviations is `crates/features/data/zones.tsv`; cities come from the IANA time zone database built into Flick.
- Nothing is sent anywhere.

## Options

Settings, Prefixes, Inline math and units: on or off (default on).
