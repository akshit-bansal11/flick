# Snippets

Save text you type often and paste it into the app you were using. Type `;` (Snippets) to start. Everything runs on your machine.

## How to use it

| Type | Result |
| --- | --- |
| `;` | Your snippets in file order, up to 16. |
| `;sign` | Matches on the name and keywords: exact first, then a name that starts with your text, then later words. |

Enter pastes the expanded text into the window behind the launcher.

## Placeholders

| Write | Pasted as |
| --- | --- |
| `{date}` | Today, `YYYY-MM-DD`. |
| `{time}` | Now, `HH:MM` (24 hour). |
| `{clipboard}` | The text on the clipboard. The clipboard is read only when you pick a snippet that has this placeholder. |
| `{cursor}` | Nothing; the caret lands here after the paste. Only the first one counts, later ones are removed. |

Anything else in braces, such as `{name}`, is pasted as written.

## The file

Snippets live in `%APPDATA%\Flick\snippets.toml`, next to `config.toml`. Two examples are created on first start. Edit it in any text editor; Flick picks up changes on the next query. A file that is not valid TOML is ignored and the previous list stays; an entry without a name or text is skipped.

```toml
[[snippet]]
name = "Email sign-off"
text = """
Best regards,
{cursor}"""
keywords = ["signature", "regards"]
```

## Notes

- Row ids are list positions, never snippet text.
- Turning the feature off clears the list from memory.
- At most 500 snippets; names up to 100 characters, text up to 20,000.
