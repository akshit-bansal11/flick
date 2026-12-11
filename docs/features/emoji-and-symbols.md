# Emoji and symbols

Find emojis and symbols by name and paste them into the app you were using. Type `:` (Emoji) to start. Everything runs on your machine.

## How to use it

| Type | Result |
| --- | --- |
| `:` | The first 16 smileys, with the ones you used recently first. |
| `:smile`, `:arrow` | Up to 16 matches. Every word must match the start of a word, or part of a word, in the name or keywords. Exact name ranks first, then a name that starts with your text, then keywords. |
| `:alt 169` or `:0169` | The characters typed with that Alt code. `0169` forms use Windows-1252 (`Alt+0169` is the copyright sign); the plain `169` form uses the old DOS code page. |

Enter pastes the character into the window behind the launcher. Ctrl+Shift+C copies it instead.

## Notes

- About 1,900 emojis and about 2,000 symbols and Alt-code characters. Skin-tone variants are not offered yet.
- Recently used characters are kept in memory only and forgotten when the feature is turned off or Flick quits.
- Plain search and `>` never show these rows. They appear only after `:`.
- Turning the feature off drops the data from memory.

## Data and licences

Emoji names and keywords come from [emojibase](https://github.com/milesj/emojibase) (MIT). Symbol names come from the Unicode Character Database (Unicode License v3, <https://www.unicode.org/license.txt>). Pinned versions and licence texts are in `crates/features/data/LICENSES.md`.
