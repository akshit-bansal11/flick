using System.Globalization;

namespace Flick;

/// <summary>The pure parts of a model-list refresh (<c>commands/providers.rs</c> of the Windows app).</summary>
internal static class ModelRefresh
{
    /// <summary>A list older than this is fetched again at startup.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    private const int MaxModelLength = 100;

    /// <summary>Records from a fetched list: ids trimmed and capped, empty and repeated ids dropped, API data merged over the catalog (<paramref name="local"/> fills price 0).</summary>
    public static IReadOnlyList<ModelRecord> RecordsFrom(IEnumerable<ModelInfo> fetched, bool local)
    {
        List<ModelRecord> records = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (var info in fetched)
        {
            var trimmed = info.Id.Trim();
            var id = trimmed.Length > MaxModelLength ? trimmed[..MaxModelLength] : trimmed;
            if (id.Length > 0 && seen.Add(id))
            {
                records.Add(new ModelRecord(id, ModelCatalog.Merge(info with { Id = id }, local)));
            }
        }

        return records;
    }

    /// <summary>Whether a list fetched at <paramref name="fetched"/> (RFC 3339) is missing, unreadable or older than a week.</summary>
    public static bool NeedsRefresh(string? fetched, DateTimeOffset now) =>
        !DateTimeOffset.TryParse(fetched, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) || now - at > StaleAfter;

    /// <summary>The Settings code of a failed fetch; it never holds a key or a body.</summary>
    public static string ErrorCode(Exception e) => e switch
    {
        ProviderException { Kind: ProviderErrorKind.NoKey } => "no_key",
        ProviderException { Kind: ProviderErrorKind.HostMismatch } => "host_mismatch",
        FeatureException => "no_models",
        _ => "network",
    };

    /// <summary>The words Settings shows for an error code.</summary>
    public static string ErrorText(string code) => code switch
    {
        "no_key" => "No key is saved for this provider.",
        "host_mismatch" => "The saved key belongs to another host.",
        "no_models" => "The server listed no models.",
        _ => "The model list could not be read.",
    };

    /// <summary>
    /// The providers to fetch at startup: enabled, with a key when one is needed (<paramref name="hasKey"/>), and with a list that is
    /// missing or stale.
    /// </summary>
    public static IReadOnlyList<string> Due(AppConfig config, ModelIndex index, DateTimeOffset now, Func<string, bool> hasKey) =>
    [
        .. ProviderSettings.OrderedIds(config).Where(id =>
            ProviderSettings.Entry(config, id) is { Enabled: true }
            && (!(ProviderPresets.Find(id) ?? ProviderPresets.Find("custom"))!.KeyRequired || hasKey(id))
            && NeedsRefresh(index.Fetched.GetValueOrDefault(id), now)),
    ];
}

/// <summary>
/// Fetches model lists in the background (<c>spawn_refresh</c> and <c>refresh_models</c> of the Windows app): never more than one fetch per
/// provider at once, a failure logged by code only and kept for Settings, nothing on the keystroke path.
/// </summary>
/// <param name="store">The index to update.</param>
/// <param name="settings">The config the Ctrl+T shortlist is written to.</param>
/// <param name="fetch">Reads one provider's list from its server.</param>
/// <param name="log">Logs a line that holds no key, no body and no user text.</param>
internal sealed class ModelRefresher(ModelStore store, SettingsStore settings, Func<string, CancellationToken, Task<IReadOnlyList<ModelInfo>>> fetch, Action<string> log)
{
    private readonly Lock gate = new();
    private readonly HashSet<string> busy = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);

    /// <summary>Called after a fetch ended, whatever came of it; may be called from any thread.</summary>
    public Action? Changed { get; set; }

    /// <summary>The error code of each provider whose last fetch failed.</summary>
    public IReadOnlyDictionary<string, string> Errors
    {
        get
        {
            lock (gate)
            {
                return new Dictionary<string, string>(errors, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>Whether a fetch of <paramref name="id"/> is running.</summary>
    public bool IsBusy(string id)
    {
        lock (gate)
        {
            return busy.Contains(id);
        }
    }

    /// <summary>
    /// Reads provider <paramref name="id"/>'s list, merges it with the catalog into the index and rewrites the Ctrl+T shortlist. A failed
    /// fetch leaves the index and the config as they were. Throws <see cref="ProviderException"/> or <see cref="FeatureException"/>.
    /// </summary>
    public async Task Refresh(string id, CancellationToken cancellationToken)
    {
        var fetched = await fetch(id, cancellationToken).ConfigureAwait(false);
        var records = ModelRefresh.RecordsFrom(fetched, ProviderPresets.Find(id)?.Group == ProviderGroup.Local);
        store.Replace(id, records, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        settings.Edit(config => ProviderSettings.ApplyModels(config, id, records));
    }

    /// <summary>Fetches <paramref name="id"/> in the background; does nothing while it is already being fetched.</summary>
    public void Spawn(string id, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!busy.Add(id))
            {
                return;
            }
        }

        _ = Task.Run(async () =>
        {
            string? failed = null;
            try
            {
                await Refresh(id, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is ProviderException or FeatureException)
            {
                failed = ModelRefresh.ErrorCode(e);
                log($"Model detection failed for {id}: {failed}");
            }
            catch (OperationCanceledException)
            {
                // The app is quitting.
            }

            lock (gate)
            {
                busy.Remove(id);
                if (failed is null)
                {
                    errors.Remove(id);
                }
                else
                {
                    errors[id] = failed;
                }
            }

            Changed?.Invoke();
        }, cancellationToken);
    }

    /// <summary>Startup pass: fetches every ready provider whose list is missing or stale.</summary>
    public void RefreshStale(Func<string, bool> hasKey, CancellationToken cancellationToken)
    {
        foreach (var id in ModelRefresh.Due(settings.Box.Current, store.Current, DateTimeOffset.UtcNow, hasKey))
        {
            Spawn(id, cancellationToken);
        }
    }
}
