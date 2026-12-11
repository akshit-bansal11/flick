using System.Globalization;

namespace Flick;

/// <summary>One decision engine as the Decision engine page shows it (<c>EngineView</c> in <c>commands/engines.rs</c>).</summary>
/// <param name="Id">Engine id.</param>
/// <param name="Title">Display title.</param>
/// <param name="Enabled">Enabled by the user.</param>
/// <param name="BaseUrl">Base URL; empty for <c>llm</c> and unset engines.</param>
/// <param name="KeyHost">The host a key is bound to.</param>
/// <param name="KeyPresent">Whether a key is stored for <paramref name="KeyHost"/>.</param>
internal sealed record EngineRow(string Id, string Title, bool Enabled, string BaseUrl, string? KeyHost, bool KeyPresent)
{
    /// <summary>What the engine does, shown under its name; null where Windows shows nothing.</summary>
    public string? Summary => Id switch
    {
        "llm" => "Uses your Query provider (AI providers page). Receives file names only.",
        "laya" => "Runs locally: start laya-serve from the Laya package (see the docs page for setup), then point this at it. Default http://localhost:8000.",
        "custom" => "Any server that implements /v1/systemone. Set its URL, then optionally add a key (sent only to that host).",
        "kev" => "A /v1/systemone server you run yourself. Set its URL below.",
        "jev" => "Hosted service at api.typesafe.ai. Needs your own key.",
        _ => null,
    };

    /// <summary>Whether the engine has a base URL field.</summary>
    public bool HasUrl => Id != "llm";

    /// <summary>Whether a key can be added: the engine has a URL and a host to bind it to.</summary>
    public bool CanKey => HasUrl && !string.IsNullOrEmpty(KeyHost);

    /// <summary>The status beside the switch: only what the switch cannot say. Windows probes the engines; Linux shows the stored state, so a missing key is all there is to add.</summary>
    public string? Status => Id == "jev" && !KeyPresent ? "No key" : null;

    /// <summary>Shown under every base URL field: what it is for, and that a new host drops the saved key.</summary>
    public const string UrlHelp = "Where Flick sends file names for this engine: https, or http for localhost. A new host removes the saved key.";

    /// <summary>Where its key is saved: <c>engine.&lt;id&gt;@&lt;key host&gt;</c>.</summary>
    public SecretName? KeyName => KeyHost is { } host ? SecretName.Engine(Id, host.ToLowerInvariant()) : null;
}

/// <summary>A change to one engine or to the shared limits; null fields are left as they are.</summary>
/// <param name="Enabled">Enabled.</param>
/// <param name="BaseUrl">Base URL.</param>
/// <param name="Candidates">Most candidates sent, 1 to 8.</param>
/// <param name="Threshold">Least score accepted, 0 to 1.</param>
internal sealed record EnginePatch(bool? Enabled = null, string? BaseUrl = null, uint? Candidates = null, double? Threshold = null);

/// <summary>The engine edits of <c>commands/engines.rs</c>.</summary>
internal static class EngineSettings
{
    private const string CandidatesRange = "candidates is 1 to 8";
    private const string ThresholdRange = "threshold is 0 to 1";

    // Known engines and their titles, in default order.
    private static readonly (string Id, string Title)[] Known =
    [
        ("laya", "Laya"),
        ("kev", "Kev"),
        ("llm", "Your AI provider"),
        ("jev", "Jev"),
        ("custom", "Custom"),
    ];

    /// <summary>The host a key is bound to: the stored key host, else the base URL's host.</summary>
    public static string? EffectiveHost(EngineEntry engine) =>
        engine.KeyHost ?? (engine.BaseUrl is { } url ? ProviderSettings.Host(url) : null);

    /// <summary>Every engine in config order. Asks the keyring: call it off the UI thread.</summary>
    public static IReadOnlyList<EngineRow> Rows(AppConfig config, ISecretVault vault)
    {
        var rows = new List<EngineRow>();
        foreach (var id in config.Decision.Order.Concat(Known.Select(k => k.Id)).Distinct(StringComparer.Ordinal))
        {
            var title = Array.Find(Known, k => k.Id == id).Title;
            if (title is null)
            {
                continue;
            }

            var engine = config.Decision.Engines.TryGetValue(id, out var stored) ? stored : new EngineEntry();
            rows.Add(new EngineRow(id, title, engine.Enabled, engine.BaseUrl ?? string.Empty, EffectiveHost(engine), KeyPresent(id, engine, vault)));
        }

        return rows;
    }

    /// <summary>Applies <paramref name="patch"/> to engine <paramref name="id"/>. Returns the key a host change orphaned, to delete once the config is saved.</summary>
    public static SecretName? Apply(EnginePatch patch, string id, AppConfig config, ISecretVault vault)
    {
        if (!Array.Exists(Known, k => k.Id == id))
        {
            throw FeatureException.Other("no such engine");
        }

        if (patch.Candidates is < 1 or > 8)
        {
            throw FeatureException.Other(CandidatesRange);
        }

        if (patch.Threshold is { } threshold && (threshold < 0 || threshold > 1 || double.IsNaN(threshold)))
        {
            throw FeatureException.Other(ThresholdRange);
        }

        var engine = config.Decision.Engines.TryGetValue(id, out var stored) ? stored : new EngineEntry();
        var oldHost = EffectiveHost(engine);
        SecretName? doomed = null;
        if (patch.BaseUrl is { } raw)
        {
            if (id == "llm")
            {
                throw FeatureException.Other("this engine has no base URL");
            }

            var text = raw.Trim();
            string? host = null;
            if (text.Length > 0)
            {
                if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || ProviderSettings.Host(text) is not { } found)
                {
                    throw FeatureException.Other("base URL must be https (http only for localhost)");
                }

                try
                {
                    HostBinding.Check(url, found);
                }
                catch (ProviderException)
                {
                    throw FeatureException.Other("base URL must be https (http only for localhost)");
                }

                host = found;
            }

            engine.BaseUrl = text;
            engine.KeyHost = host;
            if (oldHost is not null && !string.Equals(oldHost, host, StringComparison.OrdinalIgnoreCase))
            {
                doomed = SecretName.Engine(id, oldHost.ToLowerInvariant());
            }
        }

        if (patch.Enabled is { } enabled)
        {
            if (enabled && id == "jev" && !KeyPresent(id, engine, vault))
            {
                throw FeatureException.Other("add a key before enabling Jev");
            }

            if (enabled && id == "custom" && string.IsNullOrWhiteSpace(engine.BaseUrl))
            {
                throw FeatureException.Other("set a base URL before enabling Custom");
            }

            engine.Enabled = enabled;
        }

        if (patch.Candidates is { } candidates)
        {
            config.Decision.Candidates = candidates;
        }

        if (patch.Threshold is { } score)
        {
            config.Decision.Threshold = score;
        }

        config.Decision.Engines[id] = engine;
        return doomed;
    }

    /// <summary>The two limit boxes as numbers; the message names the box that does not parse.</summary>
    public static (uint Candidates, double Threshold) Limits(string candidates, string threshold)
    {
        if (!uint.TryParse(candidates.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            throw FeatureException.Other(CandidatesRange);
        }

        if (!double.TryParse(threshold.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var score) || !double.IsFinite(score))
        {
            throw FeatureException.Other(ThresholdRange);
        }

        return (count, score);
    }

    private static bool KeyPresent(string id, EngineEntry engine, ISecretVault vault) =>
        EffectiveHost(engine) is { } host && SecretName.Engine(id, host.ToLowerInvariant()) is { } name && vault.Info(name).Present;
}
