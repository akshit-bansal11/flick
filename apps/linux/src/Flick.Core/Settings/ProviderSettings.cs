namespace Flick;

/// <summary>One provider as the Providers page shows it (<c>ProviderView</c> in <c>commands/providers.rs</c>): key metadata only, never a key.</summary>
/// <param name="Id">Provider id.</param>
/// <param name="Title">Display title.</param>
/// <param name="Group">The page section it is listed in.</param>
/// <param name="Enabled">Enabled by the user.</param>
/// <param name="BaseUrl">Base URL.</param>
/// <param name="Model">Model name.</param>
/// <param name="Models">Extra models.</param>
/// <param name="KeyRequired">Whether the provider cannot be used without a key.</param>
/// <param name="Key">The stored key's metadata; null when no key is stored.</param>
/// <param name="Effort">The stored effort override: <c>fast</c>, <c>think</c> or null (auto).</param>
/// <param name="Removable">True for a provider the user added (not a built-in preset).</param>
internal sealed record ProviderRow(
    string Id,
    string Title,
    ProviderGroup Group,
    bool Enabled,
    string BaseUrl,
    string Model,
    IReadOnlyList<string> Models,
    bool KeyRequired,
    SecretInfo? Key,
    string? Effort,
    bool Removable)
{
    /// <summary>The base URL's host; empty when it has none.</summary>
    public string Host => ProviderSettings.Host(BaseUrl) ?? string.Empty;

    /// <summary>The line under the title (<c>describe</c> in Providers.tsx).</summary>
    public string Summary
    {
        get
        {
            if (KeyRequired)
            {
                return $"Uses your own API key, sent only to {Host}.";
            }

            return Group switch
            {
                ProviderGroup.Local => $"Runs on this computer at {Host}.",
                ProviderGroup.FreeGateway => $"Free gateway at {Host}. No key needed.",
                _ when Host.Length == 0 => "Any OpenAI-compatible server. Set its base URL in Options.",
                _ => $"OpenAI-compatible server at {Host}.",
            };
        }
    }

    /// <summary>The status pill of a provider that needs a key; null for one that does not (Windows probes those).</summary>
    public string? Status => !KeyRequired ? null : Key is null ? "No key" : "Key saved";

    /// <summary>Where a key for this provider is saved: the stored key's own name, else <c>provider.&lt;id&gt;@&lt;base URL host&gt;</c>.</summary>
    public SecretName? KeyName => (Key is { } key ? SecretName.Parse(key.Name) : null) ?? SecretName.Provider(Id, Host.ToLowerInvariant());
}

/// <summary>A change to one provider; null fields are left as they are.</summary>
/// <param name="Enabled">Enabled.</param>
/// <param name="BaseUrl">Base URL.</param>
/// <param name="Model">Model name.</param>
/// <param name="Models">Extra models.</param>
/// <param name="Effort">Effort: empty for auto, <c>fast</c> or <c>think</c>.</param>
internal sealed record ProviderPatch(bool? Enabled = null, string? BaseUrl = null, string? Model = null, IReadOnlyList<string>? Models = null, string? Effort = null);

/// <summary>The provider edits of <c>commands/providers.rs</c>, run on a config the caller saves, plus adding and removing your own providers.</summary>
internal static class ProviderSettings
{
    /// <summary>The effort choices a provider offers, as stored (empty is auto), with their labels.</summary>
    public static IReadOnlyList<(string Value, string Label)> Efforts { get; } =
    [
        (string.Empty, "Auto"),
        ("fast", "Fast"),
        ("think", "Think"),
    ];

    /// <summary>The section titles, in page order.</summary>
    public static IReadOnlyList<(ProviderGroup Group, string Title)> Groups { get; } =
    [
        (ProviderGroup.Local, "Local"),
        (ProviderGroup.FreeGateway, "Free gateways"),
        (ProviderGroup.OwnKey, "Your own key"),
    ];

    private const int MaxModels = 20;
    private const int MaxModelLength = 100;
    private const string InvalidUrl = "base URL must be https (http only for localhost)";

    /// <summary>The host of <paramref name="url"/>, without IPv6 brackets; null when it has none.</summary>
    public static string? Host(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Host.Trim('[', ']') is { Length: > 0 } host ? host : null;

    /// <summary>The config entry of <paramref name="id"/>, or one made from its preset; null for an unknown id with no entry.</summary>
    public static ProviderEntry? Entry(AppConfig config, string id)
    {
        if (config.Providers.Entries.TryGetValue(id, out var entry))
        {
            return entry;
        }

        return ProviderPresets.Find(id) is { } preset
            ? ProviderEntry.Make(preset.Wire == WireKind.Anthropic ? "anthropic" : "openai", preset.DefaultBaseUrl, null, string.Empty)
            : null;
    }

    /// <summary>The host a key for <paramref name="id"/> is bound to: the stored <c>key_host</c>, else the preset's host, else the base URL's.</summary>
    public static string? ExpectedHost(AppConfig config, string id)
    {
        if (Entry(config, id) is not { } entry)
        {
            return null;
        }

        return entry.KeyHost ?? Host(ProviderPresets.Find(id)?.DefaultBaseUrl ?? string.Empty) ?? Host(entry.BaseUrl);
    }

    /// <summary>The config order first, then the remaining presets, then the remaining entries.</summary>
    public static IReadOnlyList<string> OrderedIds(AppConfig config) =>
        [.. config.Providers.Order.Concat(ProviderPresets.All.Select(p => p.Id)).Concat(config.Providers.Entries.Keys).Distinct(StringComparer.Ordinal)];

    /// <summary>The ids of the providers that are on, in fallback order.</summary>
    public static IReadOnlyList<string> EnabledIds(AppConfig config) =>
        [.. config.Providers.Order.Where(id => config.Providers.Entries.TryGetValue(id, out var entry) && entry.Enabled)];

    /// <summary>Whether a key is saved for provider <paramref name="id"/> under the host it is bound to. Asks the keyring: call it off the UI thread.</summary>
    public static bool HasKey(AppConfig config, ISecretVault vault, string id) =>
        ExpectedHost(config, id) is { } host && SecretName.Provider(id, host.ToLowerInvariant()) is { } name && vault.Info(name).Present;

    /// <summary>
    /// Writes the Ctrl+T shortlist of provider <paramref name="id"/> from a fetched list: the first listed id becomes the model when none is
    /// set, and the extra models are the cheapest others (unknown prices last, at most 20). Whether it is on is not touched. An empty list
    /// is an error and leaves <paramref name="config"/> as it was.
    /// </summary>
    public static void ApplyModels(AppConfig config, string id, IReadOnlyList<ModelRecord> records)
    {
        if (records.Count == 0)
        {
            throw FeatureException.Other("the server listed no models");
        }

        var entry = Entry(config, id) ?? throw FeatureException.Other("no such provider");
        if (entry.Model.Trim().Length == 0)
        {
            entry.Model = records[0].Id;
        }

        var chosen = entry.Model.Trim();
        entry.Models =
        [
            .. records.Where(r => r.Id != chosen)
                .OrderBy(r => r.Caps.Rank ?? double.PositiveInfinity)
                .ThenBy(r => r.Id, StringComparer.Ordinal)
                .Take(MaxModels)
                .Select(r => r.Id),
        ];
        Put(config, id, entry);
    }

    /// <summary>Every provider in page order with its key metadata. Asks the keyring: call it off the UI thread.</summary>
    public static IReadOnlyList<ProviderRow> Rows(AppConfig config, ISecretVault vault)
    {
        var rows = new List<ProviderRow>();
        foreach (var id in OrderedIds(config))
        {
            if (Entry(config, id) is not { } entry)
            {
                continue;
            }

            var known = ProviderPresets.Find(id);
            var preset = known ?? ProviderPresets.Find("custom");
            var name = ExpectedHost(config, id) is { } host ? SecretName.Provider(id, host.ToLowerInvariant()) : null;
            var key = name is null ? null : vault.Info(name);
            rows.Add(new ProviderRow(
                id,
                known?.Title ?? id,
                preset?.Group ?? ProviderGroup.OwnKey,
                entry.Enabled,
                entry.BaseUrl,
                entry.Model,
                entry.Models,
                preset?.KeyRequired ?? false,
                key is { Present: true } ? key : null,
                entry.Effort,
                known is null));
        }

        return rows;
    }

    /// <summary>
    /// Applies <paramref name="patch"/> to provider <paramref name="id"/>. A base URL must be https (http only for this machine); when its
    /// host changes the binding moves to the new host and the key bound to the old one is returned, for the caller to delete from the
    /// keyring once the config is saved (ADR-011 rule 6). Null when no key has to go.
    /// </summary>
    public static SecretName? Apply(ProviderPatch patch, string id, AppConfig config)
    {
        var entry = Entry(config, id) ?? throw FeatureException.Other("no such provider");
        if (patch.Effort is { } effort)
        {
            if (!Efforts.Any(e => e.Value == effort))
            {
                throw FeatureException.Other("effort is fast or think");
            }

            entry.Effort = effort.Length == 0 ? null : effort;
        }

        SecretName? doomed = null;
        if (patch.BaseUrl is { } raw)
        {
            var text = raw.Trim();
            if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || Host(text) is not { } host)
            {
                throw FeatureException.Other(InvalidUrl);
            }

            try
            {
                HostBinding.Check(url, host);
            }
            catch (ProviderException)
            {
                throw FeatureException.Other(InvalidUrl);
            }

            var moved = !string.Equals(Host(entry.BaseUrl), host, StringComparison.OrdinalIgnoreCase);
            if (moved && entry.KeyHost is { Length: > 0 } oldHost)
            {
                doomed = SecretName.Provider(id, oldHost.ToLowerInvariant());
            }

            // Custom starts unbound (an empty key host): its first URL picks the host its key is bound to.
            if (moved || string.IsNullOrEmpty(entry.KeyHost))
            {
                entry.KeyHost = host;
            }

            entry.BaseUrl = text;
        }

        if (patch.Enabled is { } enabled)
        {
            entry.Enabled = enabled;
        }

        if (patch.Model is { } model)
        {
            entry.Model = model.Trim();
        }

        if (patch.Models is { } models)
        {
            entry.Models = [.. models.Select(m => m.Trim()).Where(m => m.Length > 0).Select(m => m.Length > MaxModelLength ? m[..MaxModelLength] : m).Take(MaxModels)];
        }

        Put(config, id, entry);
        return doomed;
    }

    /// <summary>Moves provider <paramref name="id"/> one place up (-1) or down (1) among those of its own group, as the Windows arrows do.</summary>
    public static void Move(string id, int step, AppConfig config)
    {
        List<string> ids = [.. OrderedIds(config)];
        var from = ids.IndexOf(id);
        if (from < 0)
        {
            return;
        }

        var group = GroupOf(id);
        var to = from + step;
        while (to >= 0 && to < ids.Count && GroupOf(ids[to]) != group)
        {
            to += step;
        }

        if (to < 0 || to >= ids.Count)
        {
            return;
        }

        ids.RemoveAt(from);
        ids.Insert(to, id);
        foreach (var each in ids)
        {
            if (!config.Providers.Entries.ContainsKey(each) && Entry(config, each) is { } made)
            {
                config.Providers.Entries[each] = made;
            }
        }

        config.Providers.Order = ids;
    }

    /// <summary>Adds an OpenAI-compatible provider of your own, off and unbound until its base URL is set.</summary>
    public static void Add(string id, AppConfig config)
    {
        var slug = id.Trim();
        if (slug.Length is 0 or > 32 || !slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_') || !char.IsAsciiLetterLower(slug[0]))
        {
            throw FeatureException.Other("use 1 to 32 of a-z, 0-9, - and _, starting with a letter");
        }

        if (Entry(config, slug) is not null)
        {
            throw FeatureException.Other("a provider with that name exists");
        }

        Put(config, slug, ProviderEntry.Make("openai", string.Empty, string.Empty, string.Empty));
    }

    /// <summary>Removes a provider the user added. Returns where its key was saved, to delete once the config is saved.</summary>
    public static SecretName? Remove(string id, AppConfig config)
    {
        if (ProviderPresets.Find(id) is not null || !config.Providers.Entries.TryGetValue(id, out var entry))
        {
            throw FeatureException.Other("only a provider you added can be removed");
        }

        config.Providers.Entries.Remove(id);
        config.Providers.Order.Remove(id);
        return entry.KeyHost is { Length: > 0 } host ? SecretName.Provider(id, host.ToLowerInvariant()) : null;
    }

    /// <summary>Writes the key host of provider <paramref name="id"/> after its first key is saved, so requests can find the key.</summary>
    public static void BindKeyHost(string id, string host, AppConfig config)
    {
        if (Entry(config, id) is { KeyHost: null } entry)
        {
            entry.KeyHost = host;
            Put(config, id, entry);
        }
    }

    private static ProviderGroup GroupOf(string id) => (ProviderPresets.Find(id) ?? ProviderPresets.Find("custom"))?.Group ?? ProviderGroup.OwnKey;

    private static void Put(AppConfig config, string id, ProviderEntry entry)
    {
        config.Providers.Entries[id] = entry;
        if (!config.Providers.Order.Contains(id))
        {
            config.Providers.Order.Add(id);
        }
    }
}
