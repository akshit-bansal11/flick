# ADR-018: Providers with images and a vision fallback

Status: Accepted (2026-12-03). Extends ADR-006.

## Context

Snipslate had its own HTTP client (`ureq`), its own `Provider` enum and its own keyring service. Flick has `ProviderHub`: one order, one fallback rule, one Credential Manager vault, and host-bound keys (ADR-011). Two stacks would mean two places to get key handling wrong.

## Decision

- `providers::Message` can carry image parts. They are serialised per wire: Anthropic image blocks, and OpenAI-compatible `image_url` data URLs.
- `ModelInfo` has a `vision` flag.
- Translate and Ask about this snip go through `ProviderHub`, with the same order, the same fallback on 5xx and 429, and the same vault.
- Snipslate's `ureq` client, `Provider` enum and keyring service are deleted. Its prompt, schema and reply parser live in `snip::translate`.
- **Vision fallback.** A model that cannot read images gets the recognised text instead of the image, and the card says "Sent as text". The setting Send as text only forces this for every model.
- **Ask about this snip** reuses Explain this's path. The bar opens in Ask with the snip attached and shows its size and recognised text. Nothing is sent until Enter. Text that `looks_secret()` blocks the send with the same rule as Explain this.
- A custom provider binds its key host on its first base URL.

## Alternatives

- Keep Snipslate's client for Translate. Rejected: duplicate key storage and no shared fallback.
- Fail when the model has no vision. Rejected: the recognised text is usually enough, and failing is worse for the user.

## Consequences

- One key per provider works for Ask, Translate and Ask about this snip.
- Whether a model reads images comes from the provider's model list. If a list does not say, the flag is false and text is sent.
