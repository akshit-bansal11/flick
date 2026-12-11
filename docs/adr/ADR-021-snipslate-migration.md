# ADR-021: Snipslate migration

Status: Accepted (2026-12-03).

## Context

People who used Snipslate have a provider choice, hotkeys, a target language and API keys in Windows Credential Manager. Asking them to enter all of it again would lose people. Deleting anything of Snipslate's would be unsafe, because they may keep using it.

## Decision

The first run reads `%APPDATA%\Snipslate\settings.json` and the Credential Manager entries with service `Snipslate` and user `Anthropic`, `OpenAI`, `OpenRouter` or `Custom`. Then `general.snipslate_migrated = true` stops repeats.

- **Read only.** Snipslate's file and entries are never changed or deleted.
- **Keys.** A key is copied into Flick's vault only when Flick has no key for that provider. If Flick's own key exists, it stays, and the notice says so. A key bound to a host that is not set up (for example a custom provider with no base URL) is not copied, and the notice says so.
- **Provider.** Snipslate's provider is enabled in Flick and gets its model, only where Flick's own value is empty. A custom base URL is copied only when it is https, or http on this computer.
- **Snip options.** The target language and Send as text only are copied while Flick still has the default. Hotkeys are copied only when they differ from the defaults, Flick's value is still the default, and they do not clash with another binding. Otherwise Flick's default stays and the notice says why.
- **Bad input.** A missing file is fine. A file that does not parse is skipped with a note, and keys are still checked.
- **Notice.** A one-time notice names what moved. It never carries a key value. It is delivered by an event, and also kept for one call to `take_migration_notice`, so a window that was not yet listening still shows it.

## Alternatives

- Delete Snipslate's entries after copying. Rejected: irreversible, and the user did not ask.
- Overwrite Flick's keys. Rejected: it could replace a newer key with an older one.
- Do nothing. Rejected: it costs every Snipslate user a manual setup.

## Consequences

- Both apps may hold the same key. Revoking it at the provider ends both.
- The migration code can be removed in a later major version.
