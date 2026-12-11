using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml;
using Microsoft.Data.Sqlite;

namespace Flick;

/// <summary>
/// Inline math, units, time zones and ECB currency rates (<c>crates/features/src/math/mod.rs</c>). The item's <c>payload.value</c> is the
/// plain result; on <c>copy_result</c> the shell copies it and <see cref="Execute"/> answers <see cref="Outcome.Copied"/>. Rates come from the
/// store's rate cache, refreshed at most once a day by a background task of the feature's scope: never on the keystroke path, and only
/// while the feature is on with <c>currency_refresh</c> set.
/// </summary>
/// <param name="download">Fetches the ECB file's text; null keeps to cached rates. <see cref="Download"/> in the app.</param>
/// <param name="clock">Unix ms; the system clock when null.</param>
/// <param name="sleep">Waits the given milliseconds and throws <see cref="OperationCanceledException"/> once cancelled; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> when null.</param>
internal sealed class MathFeature(Func<CancellationToken, Task<string>>? download, Func<long>? clock = null, Func<long, CancellationToken, Task>? sleep = null) : IFeature
{
    /// <summary>Refetch when the cache is older than a day (the ECB publishes once per working day).</summary>
    public const long MaxAgeMs = 24 * 3_600_000;

    /// <summary>The ECB file is a few KB; anything bigger is not it.</summary>
    private const int MaxBody = 64 * 1024;

    /// <summary>Waits after a failed fetch: 1 min, 5 min, then a day.</summary>
    public static readonly long[] RetryMs = [60_000, 300_000, MaxAgeMs];

    private readonly Func<long> now = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private readonly Func<long, CancellationToken, Task> wait = sleep ?? ((ms, token) => Task.Delay(TimeSpan.FromMilliseconds(ms), token));
    private MathRates? rates;

    /// <inheritdoc />
    public string Id => "math";

    /// <inheritdoc />
    public string Title => "Inline math and units";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Results while you type after `=`: math, units, time zones and currency.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command, SearchMode.Calc];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        new Field("currency_refresh", "Update currency rates", new FieldKind.Bool())
        {
            Help = "Fetch ECB rates once a day. Off uses the last saved rates.",
            Default = JsonValue.Create(true),
            Restart = true,
        },
    ]);

    /// <summary>Downloads the ECB file over HTTPS: a 2xx reply of at most 64 KB, within 10 seconds.</summary>
    public static async Task<string> Download(CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxBody };
        using var reply = await http.GetAsync(new Uri(MathRates.Url), cancellationToken).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        return await reply.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cached rates of the latest ECB date, plus EUR = 1; null when there are none or the store cannot be read.</summary>
    public static MathRates? Cached(IStore store)
    {
        IReadOnlyList<RateRow> rows;
        try
        {
            rows = store.RatesLoad();
        }
        catch (Exception e) when (e is SqliteException or ObjectDisposedException or InvalidOperationException)
        {
            return null;
        }

        if (rows.Count == 0)
        {
            return null;
        }

        // Only the latest date: currencies the ECB dropped keep older rows that must not mix in.
        var latest = rows.MaxBy(row => row.RateDate, StringComparer.Ordinal)!.RateDate;
        var current = rows.Where(row => row.RateDate == latest).ToList();
        var perEur = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var row in current)
        {
            perEur.TryAdd(row.Currency, row.PerEur);
        }

        perEur["EUR"] = 1;
        return new(latest, current.Max(row => row.FetchedAt), perEur);
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
        var options = ctx.Options(Id);
        SchemaCheck.Validate(SettingsSchema, options);
        var network = !options.TryGetValue("currency_refresh", out var value) || value is not false;
        var store = ctx.Store;
        ctx.Tasks.Spawn(token =>
        {
            // Load the zone files and JIT the evaluator off the keystroke path.
            CalcZones.Warm();
            _ = CalcEval.Evaluate("2 km to m");
            return Refresh(store, network, token);
        });
    }

    /// <inheritdoc />
    public void Stop() => Volatile.Write(ref rates, null);

    /// <summary>Cache first, then at most one fetch a day; returns when <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task Refresh(IStore? store, bool network, CancellationToken cancellationToken)
    {
        if (store is not null && Cached(store) is { } saved)
        {
            Volatile.Write(ref rates, saved);
        }

        if (!network || download is null)
        {
            return;
        }

        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var age = Volatile.Read(ref rates) is { } current ? now() - current.FetchedAt : long.MaxValue;
            var pause = MaxAgeMs - age;
            if (age >= MaxAgeMs)
            {
                try
                {
                    var fresh = MathRates.Parse(await download(cancellationToken).ConfigureAwait(false), now());
                    failures = 0;
                    store?.RatesUpsert([.. fresh.PerEur.Select(pair => new RateRow(pair.Key, pair.Value, fresh.Date, fresh.FetchedAt))]);
                    Volatile.Write(ref rates, fresh);
                    pause = MaxAgeMs;
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or XmlException or InvalidDataException or IOException)
                {
                    pause = RetryMs[Math.Min(failures, RetryMs.Length - 1)];
                    failures++;
                }
            }

            try
            {
                await wait(pause, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();

        // Cheap reject before the clock or the evaluator.
        if (!text.Any(char.IsAsciiDigit) && !text.StartsWith("now ", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var nowMs = now();
        if (Volatile.Read(ref rates) is { } current && current.Ask(text) is { } ask && current.Convert(ask.Amount, ask.From, ask.To) is { } amount)
        {
            return [Row(text, MathRates.Format(amount, ask.To), current.Subtitle(Norm(text), nowMs))];
        }

        // A time-zone question gives one row per zone, in the order listed, with the note in the subtitle.
        if (CalcZones.Convert(text, nowMs, TimeZoneInfo.Local) is { } zones)
        {
            var subtitle = zones.Note.Length == 0 ? Norm(text) : Norm(text) + " · " + zones.Note;
            return [.. zones.Rows.Select((row, i) => Row(text, row, subtitle) with
            {
                Id = i == 0 ? "math:" + text : string.Create(CultureInfo.InvariantCulture, $"math:{text}#{i}"),
                Score = 1000 - i,
            })];
        }

        return CalcEval.Evaluate(text) is { } value ? [Row(text, value, Norm(text))] : [];
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) =>
        action.Kind == ActionKind.CopyResult ? Task.FromResult<Outcome>(new Outcome.Copied()) : throw FeatureException.Other("unsupported action");

    private static string Norm(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static Item Row(string text, string value, string subtitle) => new("math:" + text, ItemKind.Result, value, "math")
    {
        Subtitle = subtitle,
        Score = 1000,
        Actions = [ActionKind.CopyResult],
        Payload = new JsonObject { ["value"] = value },
    };
}
