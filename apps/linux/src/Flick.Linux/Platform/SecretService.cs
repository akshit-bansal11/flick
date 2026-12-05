namespace Flick.Platform;

/// <summary>
/// The secret vault on Linux (ADR-011): the desktop's Secret Service (GNOME Keyring, KDE Wallet, KeePassXC) over the session bus, items
/// tagged <c>application=flick</c>, <c>name=&lt;kind&gt;.&lt;id&gt;@&lt;host&gt;</c>, <c>host=&lt;host&gt;</c>, in the default collection.
/// There is no file fallback: with no keyring nothing is saved and <see cref="State"/> says <see cref="KeyringState.NoKeyring"/>; a
/// locked keyring gets its unlock dialog and nothing is saved until the user tries again. The UI holds this as
/// <see cref="ISecretVault"/>, which has no getter; only the request code holds it as <see cref="ISecretStore"/>. Every value saved or
/// read is registered with <see cref="Redactor.Global"/>, so the log masks it. Metadata (added, last used) goes to
/// <c>secret_meta</c> through <paramref name="meta"/>, never the value. Calls block for up to the bus deadline: keep them off the UI thread.
/// </summary>
internal sealed class SecretServiceVault(ISecretService service, ISecretMeta? meta, TimeProvider? time = null) : ISecretVault, ISecretStore, IDisposable
{
    private const string NoPrompt = "/";

    private readonly Lock gate = new();
    private string? session;
    private volatile KeyringState state;

    /// <summary>The vault on the session bus.</summary>
    public SecretServiceVault(ISecretMeta? meta)
        : this(new DbusSecretService(Bus.OnSession()), meta)
    {
    }

    /// <inheritdoc />
    public KeyringState State => state;

    /// <inheritdoc />
    public SecretSaveResult Set(SecretName name, SecretString value)
    {
        var trimmed = value.Chars.Trim();
        if (trimmed.IsEmpty || trimmed.ContainsAny('\n', '\r'))
        {
            return SecretSaveResult.InvalidValue;
        }

        lock (gate)
        {
            if (Open() is not { } open)
            {
                return state == KeyringState.NoKeyring ? SecretSaveResult.NoKeyring : SecretSaveResult.Failed;
            }

            var collection = service.DefaultCollection();
            if (collection is null)
            {
                return Failed();
            }

            if (collection == NoPrompt)
            {
                state = KeyringState.NoKeyring;
                return SecretSaveResult.NoKeyring;
            }

            using var copy = new SecretString(trimmed);
            var bytes = copy.ToUtf8();
            string? prompt;
            try
            {
                prompt = service.Create(collection, open, $"{Brand.DisplayName} {name.Full}", Attributes(name), bytes);
            }
            finally
            {
                Array.Clear(bytes);
            }

            if (prompt is null)
            {
                return Failed();
            }

            if (prompt != NoPrompt)
            {
                AskUnlock([collection]);
                return SecretSaveResult.Locked;
            }

            Redactor.Global.Register(copy.Chars);
        }

        meta?.PutSecretMeta(new SecretMetaRow(name.Full, name.Host, Now(), null));
        state = KeyringState.Ready;
        return SecretSaveResult.Saved;
    }

    /// <inheritdoc />
    public bool Delete(SecretName name)
    {
        lock (gate)
        {
            if (Open() is null)
            {
                // No keyring at all holds nothing; a keyring that did not answer may still hold it.
                if (state != KeyringState.NoKeyring)
                {
                    return false;
                }
            }
            else
            {
                if (service.Search(Attributes(name)) is not { } found)
                {
                    Failed();
                    return false;
                }

                List<string> locked = [];
                foreach (var item in found.Unlocked.Concat(found.Locked))
                {
                    var prompt = service.Delete(item);
                    if (prompt is null)
                    {
                        Failed();
                        return false;
                    }

                    if (prompt != NoPrompt)
                    {
                        locked.Add(item);
                    }
                }

                if (locked.Count > 0)
                {
                    AskUnlock([.. locked]);
                    return false;
                }

                state = KeyringState.Ready;
            }
        }

        meta?.RemoveSecretMeta(name.Full);
        return true;
    }

    /// <inheritdoc />
    public SecretInfo Info(SecretName name)
    {
        var present = false;
        string? last4 = null;
        lock (gate)
        {
            if (Open() is { } open && service.Search(Attributes(name)) is { } found)
            {
                present = found.Unlocked.Length + found.Locked.Length > 0;
                if (found.Unlocked.Length > 0 && Fetch(found.Unlocked[0], open) is { } secret)
                {
                    using (secret)
                    {
                        last4 = secret.Length >= 16 ? new string(secret.Chars[^4..]) : null;
                    }
                }
            }
        }

        var row = meta?.ListSecretMeta().FirstOrDefault(r => r.Name == name.Full);
        return new SecretInfo(name.Full, present, last4, name.Host, row?.AddedAt, row?.LastUsed);
    }

    /// <inheritdoc />
    public IReadOnlyList<SecretInfo> List() =>
        [.. (meta?.ListSecretMeta() ?? []).Select(r => SecretName.Parse(r.Name)).OfType<SecretName>().Select(Info)];

    /// <inheritdoc />
    public Task<SecretString?> Read(SecretName name, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            SecretString? secret = null;
            lock (gate)
            {
                if (Open() is { } open && service.Search(Attributes(name)) is { } found)
                {
                    if (found.Unlocked.Length > 0)
                    {
                        secret = Fetch(found.Unlocked[0], open);
                    }
                    else if (found.Locked.Length > 0)
                    {
                        AskUnlock(found.Locked);
                    }
                }
            }

            if (secret is not null)
            {
                Redactor.Global.Register(secret.Chars);
                meta?.TouchSecretMeta(name.Full, Now());
            }

            return secret;
        },
        cancellationToken);

    /// <inheritdoc />
    public void Dispose() => (service as IDisposable)?.Dispose();

    private static Dictionary<string, string> Attributes(SecretName name) =>
        new(StringComparer.Ordinal) { ["application"] = Brand.AppName, ["name"] = name.Full, ["host"] = name.Host };

    private long Now() => (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();

    // Under gate. The open session, or null with the state saying why.
    private string? Open()
    {
        session ??= service.OpenSession();
        if (session is null)
        {
            state = service.IsAbsent ? KeyringState.NoKeyring : KeyringState.Failed;
        }

        return session;
    }

    // Under gate. A failed call: the session is opened again next time.
    private SecretSaveResult Failed()
    {
        session = null;
        state = KeyringState.Failed;
        return SecretSaveResult.Failed;
    }

    // Under gate.
    private void AskUnlock(string[] objects)
    {
        service.Unlock(objects);
        state = KeyringState.Locked;
    }

    // Under gate.
    private SecretString? Fetch(string item, string open)
    {
        if (service.GetSecret(item, open) is not { } bytes)
        {
            Failed();
            return null;
        }

        try
        {
            return SecretString.FromUtf8(bytes);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }
}
