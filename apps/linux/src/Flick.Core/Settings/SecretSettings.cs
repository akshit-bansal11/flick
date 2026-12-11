namespace Flick;

/// <summary>
/// The Add key dialog (<c>AddKeyDialog.tsx</c>, ADR-011): the risk warning, the box that unlocks Save, and the lines a stored key is
/// described with. The dialog hands a key to the keyring once and never reads one back.
/// </summary>
internal static class KeyDialog
{
    /// <summary>The box that must be ticked before Save is enabled.</summary>
    public const string Acknowledgement = "I understand the risk and have set a usage limit.";

    /// <summary>The dialog title.</summary>
    public static string Title(bool replace, string name) => $"{(replace ? "Replace" : "Add")} key for {name}";

    /// <summary>The risk warning, with your keyring where Windows names Windows Credential Manager.</summary>
    public static string Warning(string host) =>
        $"Your key is stored in your keyring and is only sent to {host}. No storage is completely safe: malware on your account, a "
        + "compromised extension or a breach at the provider could still expose it. Add it at your own risk. Before saving, set a spending "
        + $"or usage limit in your provider's dashboard, and use a key created only for {Brand.DisplayName} so you can revoke it on its own.";

    /// <summary>Save is enabled only with the box ticked, a non-blank key and no save running.</summary>
    public static bool CanSave(string value, bool acknowledged, bool busy) => acknowledged && value.Trim().Length > 0 && !busy;

    /// <summary>The sentence every key row shows.</summary>
    public static string KeyHelp(string host) => $"Stored in your keyring and only sent to {host}. The key itself is never shown.";

    /// <summary>The stored key's line: last four characters, host and last use. Never the key.</summary>
    public static string Masked(SecretInfo info, long now) => $"•••• {info.Last4 ?? string.Empty} · {info.Host} · last used {Relative(info.LastUsed, now)}";

    /// <summary><paramref name="seconds"/> (Unix) as "just now", "5 min ago", "3 h ago", "2 d ago" or "never".</summary>
    public static string Relative(long? seconds, long now)
    {
        if (seconds is not { } at)
        {
            return "never";
        }

        var age = Math.Max(0, now - at);
        return age switch
        {
            < 60 => "just now",
            < 3600 => $"{age / 60} min ago",
            < 86400 => $"{age / 3600} h ago",
            _ => $"{age / 86400} d ago",
        };
    }
}

/// <summary>
/// Saving and deleting secrets from Settings (<c>commands/secrets.rs</c>): the box and the host binding are checked before the keyring
/// is touched. Nothing here returns a secret.
/// </summary>
internal static class SecretSettings
{
    /// <summary>The host a secret named <paramref name="name"/> must be bound to, per <paramref name="config"/>; null when none is.</summary>
    public static string? BoundHost(AppConfig config, SecretName name) => name.Kind switch
    {
        "provider" => ProviderSettings.ExpectedHost(config, name.Id),
        "engine" => config.Decision.Engines.TryGetValue(name.Id, out var engine) ? EngineSettings.EffectiveHost(engine) : null,
        "integration" => IntegrationSettings.BoundHost(config, name.Id),
        _ => null,
    };

    /// <summary>Checks the box, then that the name's host is the one <paramref name="config"/> binds it to.</summary>
    public static void Validate(AppConfig config, SecretName name, bool acknowledged)
    {
        if (!acknowledged)
        {
            throw FeatureException.Other("confirm that the key is sent only to its host");
        }

        if (!string.Equals(BoundHost(config, name), name.Host, StringComparison.OrdinalIgnoreCase))
        {
            throw FeatureException.Other("the name host does not match the configured host");
        }
    }

    /// <summary>Validates, then saves <paramref name="value"/> under <paramref name="name"/>. Blocks on the keyring: call it off the UI thread. The caller disposes <paramref name="value"/>.</summary>
    public static void Save(SecretString value, SecretName name, bool acknowledged, AppConfig config, ISecretVault vault)
    {
        Validate(config, name, acknowledged);
        var why = vault.Set(name, value) switch
        {
            SecretSaveResult.Saved => null,
            SecretSaveResult.InvalidValue => "Enter the key on one line.",
            SecretSaveResult.NoKeyring => KeyringText.NoKeyring,
            SecretSaveResult.Locked => KeyringText.Locked,
            _ => KeyringText.Failed,
        };
        if (why is not null)
        {
            throw FeatureException.Other(why);
        }
    }

    /// <summary>Records <paramref name="name"/>'s host as the key host of its provider or engine when none is stored yet, so requests find the key.</summary>
    public static void Bind(SecretName name, AppConfig config)
    {
        if (name.Kind == "provider")
        {
            ProviderSettings.BindKeyHost(name.Id, name.Host, config);
        }
        else if (name.Kind == "engine" && config.Decision.Engines.TryGetValue(name.Id, out var engine) && engine.KeyHost is null)
        {
            engine.KeyHost = name.Host;
        }
    }

    /// <summary>Deletes the secret <paramref name="name"/>. Blocks on the keyring: call it off the UI thread.</summary>
    public static void Delete(SecretName name, ISecretVault vault)
    {
        if (!vault.Delete(name))
        {
            throw FeatureException.Other(vault.State == KeyringState.Locked ? KeyringText.Locked : KeyringText.Failed);
        }
    }
}
