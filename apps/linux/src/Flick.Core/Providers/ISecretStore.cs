namespace Flick;

/// <summary>
/// A validated secret name <c>&lt;kind&gt;.&lt;id&gt;@&lt;host&gt;</c>, all lowercase, as <c>SecretName</c> in
/// <c>crates/providers/src/secret.rs</c>: kind is <c>provider</c>, <c>engine</c>, <c>integration</c> or <c>test</c>; the host is the one
/// host the secret may be sent to (ADR-011 rule 6).
/// </summary>
internal sealed record SecretName
{
    private static readonly string[] Kinds = ["provider", "engine", "integration", "test"];

    private SecretName(string kind, string id, string host) => (Kind, Id, Host) = (kind, id, host);

    /// <summary>The kind.</summary>
    public string Kind { get; }

    /// <summary>The id between kind and host.</summary>
    public string Id { get; }

    /// <summary>The host the secret is bound to.</summary>
    public string Host { get; }

    /// <summary>The full entry name.</summary>
    public string Full => $"{Kind}.{Id}@{Host}";

    /// <summary>The name of <paramref name="text"/>; null when it does not follow the form.</summary>
    public static SecretName? Parse(string text)
    {
        var at = text.IndexOf('@', StringComparison.Ordinal);
        var dot = at < 0 ? -1 : text.IndexOf('.', StringComparison.Ordinal);
        if (at < 0 || dot < 0 || dot > at)
        {
            return null;
        }

        var (kind, id, host) = (text[..dot], text[(dot + 1)..at], text[(at + 1)..]);
        return Kinds.Contains(kind) && SlugOk(id, "._-") && SlugOk(host, ".-") ? new SecretName(kind, id, host) : null;
    }

    /// <summary>A provider key bound to <paramref name="host"/>: <c>provider.&lt;id&gt;@&lt;host&gt;</c>.</summary>
    public static SecretName? Provider(string id, string host) => Parse($"provider.{id}@{host}");

    /// <summary>A decision engine key bound to <paramref name="host"/>: <c>engine.&lt;id&gt;@&lt;host&gt;</c>.</summary>
    public static SecretName? Engine(string id, string host) => Parse($"engine.{id}@{host}");

    /// <summary>An integration secret (a webhook URL, the Notion token): <c>integration.&lt;id&gt;@&lt;host&gt;</c>.</summary>
    public static SecretName? Integration(string id, string host) => Parse($"integration.{id}@{host}");

    /// <summary>The full name.</summary>
    public override string ToString() => Full;

    private static bool SlugOk(string text, string extra) =>
        text.Length > 0 && (char.IsAsciiLetterLower(text[0]) || char.IsAsciiDigit(text[0]))
        && text.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || extra.Contains(c, StringComparison.Ordinal));
}

/// <summary>What the desktop keyring can do right now.</summary>
internal enum KeyringState
{
    /// <summary>Not asked yet, or it answered.</summary>
    Ready,

    /// <summary>No Secret Service on the session bus (or it has no default collection): nothing can be saved.</summary>
    NoKeyring,

    /// <summary>The keyring is locked; the service was asked to show its unlock dialog.</summary>
    Locked,

    /// <summary>The service is there but a call failed or timed out.</summary>
    Failed,
}

/// <summary>The outcome of saving a secret.</summary>
internal enum SecretSaveResult
{
    /// <summary>Saved in the keyring.</summary>
    Saved,

    /// <summary>Empty, or more than one line: nothing was saved.</summary>
    InvalidValue,

    /// <summary>No keyring: nothing was saved (there is no file fallback).</summary>
    NoKeyring,

    /// <summary>The keyring is locked; its unlock dialog was asked for. Nothing was saved yet.</summary>
    Locked,

    /// <summary>The keyring call failed; nothing was saved.</summary>
    Failed,
}

/// <summary>The user-facing texts of the keyring states.</summary>
internal static class KeyringText
{
    /// <summary>Shown wherever a key would be entered when there is no keyring.</summary>
    public const string NoKeyring = $"{Brand.DisplayName} needs a keyring (GNOME Keyring, KDE Wallet or KeePassXC) to store a key";

    /// <summary>Shown when the keyring is locked.</summary>
    public const string Locked = "The keyring is locked. Unlock it in the dialog, then try again";

    /// <summary>Shown when the keyring did not answer.</summary>
    public const string Failed = "The keyring did not answer. Try again";
}

/// <summary>What the UI may know about a secret (ADR-011 rule 2). There is no value field.</summary>
/// <param name="Name">Entry name.</param>
/// <param name="Present">Whether a value is stored.</param>
/// <param name="Last4">Last four characters, only for values of 16 or more characters.</param>
/// <param name="Host">Bound host.</param>
/// <param name="AddedAt">Unix seconds when stored.</param>
/// <param name="LastUsed">Unix seconds when last used.</param>
internal sealed record SecretInfo(string Name, bool Present, string? Last4, string Host, long? AddedAt, long? LastUsed);

/// <summary>One <c>secret_meta</c> row: never the value.</summary>
/// <param name="Name">Entry name.</param>
/// <param name="Host">Bound host.</param>
/// <param name="AddedAt">Unix seconds when stored.</param>
/// <param name="LastUsed">Unix seconds when last used.</param>
internal sealed record SecretMetaRow(string Name, string Host, long AddedAt, long? LastUsed);

/// <summary>Persistence for <see cref="SecretMetaRow"/>: the <c>secret_meta</c> table of the store.</summary>
internal interface ISecretMeta
{
    /// <summary>Inserts or replaces a row.</summary>
    void PutSecretMeta(SecretMetaRow row);

    /// <summary>Removes a row; absent is fine.</summary>
    void RemoveSecretMeta(string name);

    /// <summary>Sets <c>last_used</c>; nothing for a missing name.</summary>
    void TouchSecretMeta(string name, long lastUsed);

    /// <summary>Every row, by name.</summary>
    IReadOnlyList<SecretMetaRow> ListSecretMeta();
}

/// <summary>
/// The write-only secret vault the UI talks to (ADR-011 rule 2): save, delete and describe. No member returns a secret value; the
/// only read path is <see cref="ISecretStore"/>, which the request code holds and the UI never does.
/// </summary>
internal interface ISecretVault
{
    /// <summary>What the keyring could do on the last call: the Settings page shows <see cref="KeyringText"/> for it.</summary>
    KeyringState State { get; }

    /// <summary>Saves <paramref name="value"/> (trimmed; empty or multi-line is refused) under <paramref name="name"/>. The caller disposes <paramref name="value"/>.</summary>
    SecretSaveResult Set(SecretName name, SecretString value);

    /// <summary>Deletes the value and its metadata. False when the keyring still holds it (locked or not answering).</summary>
    bool Delete(SecretName name);

    /// <summary>Describes one secret without exposing it.</summary>
    SecretInfo Info(SecretName name);

    /// <summary>Describes every secret that has metadata.</summary>
    IReadOnlyList<SecretInfo> List();
}

/// <summary>Where the request code reads a secret at the moment it builds a request. Secrets never touch config, SQLite or logs (ADR-011).</summary>
internal interface ISecretStore
{
    /// <summary>The secret saved under <paramref name="name"/>; null when none is. The caller disposes it right after building the request.</summary>
    Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken);
}
