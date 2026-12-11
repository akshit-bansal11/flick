using System.Globalization;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>One process with what it holds, as read from the OS.</summary>
/// <param name="Pid">Process id.</param>
/// <param name="Name">Executable name.</param>
/// <param name="MemBytes">Resident memory in bytes.</param>
/// <param name="UpSecs">Seconds since it started.</param>
/// <param name="Cmd">Command line, joined.</param>
/// <param name="Conns">Port entries such as <c>TCP 127.0.0.1:3000 LISTEN</c>.</param>
internal sealed record ProcRow(int Pid, string Name, ulong MemBytes, ulong UpSecs, string Cmd, IReadOnlyList<string> Conns);

/// <summary>How ending a process went.</summary>
internal enum KillResult
{
    /// <summary>The signal was sent.</summary>
    Done,

    /// <summary>The process belongs to someone else, or needs more rights.</summary>
    Denied,

    /// <summary>No such process any more.</summary>
    Gone,

    /// <summary>Any other failure.</summary>
    Failed,
}

/// <summary>Reads processes and ends them. The Linux shell reads <c>/proc</c>; tests use a fake. Readers throw <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when <c>/proc</c> cannot be read.</summary>
internal interface IPortsOs
{
    /// <summary>Processes holding <paramref name="port"/>, or every listener when null.</summary>
    Task<IReadOnlyList<ProcRow>> ByPort(int? port, CancellationToken cancellationToken);

    /// <summary>Processes whose name contains <paramref name="needle"/> (lowercase).</summary>
    Task<IReadOnlyList<ProcRow>> ByName(string needle, CancellationToken cancellationToken);

    /// <summary>Ends a process. Never called for a pid below 2.</summary>
    Task<KillResult> Kill(int pid, CancellationToken cancellationToken);
}

/// <summary>What the typed text asks for.</summary>
internal abstract record PortsAsk
{
    /// <summary><c>port</c> (all listeners) or <c>port &lt;n&gt;</c>.</summary>
    public sealed record OnPort(int? Number) : PortsAsk;

    /// <summary><c>proc &lt;name&gt;</c>.</summary>
    public sealed record ByProcessName(string Needle) : PortsAsk;
}

/// <summary>
/// Ports and processes: <c>port 3000</c> and <c>proc &lt;name&gt;</c>, as <c>crates/features/src/ports/mod.rs</c>. <c>query()</c> only parses the text
/// and returns one cheap row; the OS is read in <c>Execute</c>. Ending a process needs a confirm token (3 s, single use) from a first Kill.
/// </summary>
internal sealed class PortsFeature(IPortsOs os, Func<long>? clock = null) : IFeature
{
    private const int MaxRows = 50;
    private const int CmdChars = 80;

    private readonly ConfirmGuard guard = new(clock ?? (() => Environment.TickCount64));
    private ConfigBox? config;

    /// <inheritdoc />
    public string Id => "ports";

    /// <inheritdoc />
    public string Title => "Ports and processes";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "port 3000 shows what holds a port; proc <name> searches processes; Delete ends one after a confirm.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema { get; } = new(
    [
        new Field("show_command_line", "Show command line", new FieldKind.Bool())
        {
            Help = "Add each process's command line to its row.",
            Default = JsonValue.Create(true),
        },
    ]);

    /// <summary>Parses the query text. Pure; no I/O.</summary>
    public static PortsAsk? Parse(string text)
    {
        var typed = text.Trim();
        var cut = Words.FirstWhiteSpace(typed);
        var head = (cut < 0 ? typed : typed[..cut]).ToLowerInvariant();
        var rest = cut < 0 ? string.Empty : typed[cut..].Trim();
        head = Keywords.FuzzyPick(head, ["port", "proc"]) ?? head;
        return head switch
        {
            "port" when rest.Length == 0 => new PortsAsk.OnPort(null),
            "port" => ushort.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? new PortsAsk.OnPort(number) : null,
            "proc" when rest.Length > 0 => new PortsAsk.ByProcessName(rest.ToLowerInvariant()),
            _ => null,
        };
    }

    /// <summary>Title and subtitle of a row. Pure, so it is tested from fake data.</summary>
    public static (string Title, string Subtitle) FormatRow(ProcRow row, bool showCommand)
    {
        List<string> parts = [];
        if (row.Conns.Count > 0)
        {
            parts.Add(string.Join(", ", row.Conns));
        }

        parts.Add(FormatMemory(row.MemBytes));
        parts.Add($"up {FormatUptime(row.UpSecs)}");
        if (showCommand && row.Cmd.Length > 0)
        {
            var runes = row.Cmd.EnumerateRunes().ToList();
            parts.Add(string.Concat(runes.Take(CmdChars)) + (runes.Count > CmdChars ? "…" : string.Empty));
        }

        return ($"{row.Name} · PID {row.Pid}", string.Join(" · ", parts));
    }

    /// <inheritdoc />
    public void Start(FeatureCtx ctx) => config = ctx.Config;

    /// <inheritdoc />
    public void Stop()
    {
        config = null;
        guard.Clear();
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (Parse(input.Text) is not { } ask)
        {
            return [];
        }

        var (id, title, payload) = ask switch
        {
            PortsAsk.OnPort { Number: { } n } => (string.Create(CultureInfo.InvariantCulture, $"ports:port:{n}"), string.Create(CultureInfo.InvariantCulture, $"Show what's on port {n}"), new JsonObject { ["port"] = n }),
            PortsAsk.OnPort => ("ports:port", "Show listening ports", new JsonObject { ["port"] = null }),
            PortsAsk.ByProcessName(var needle) => ($"ports:proc:{needle}", $"Search processes: {needle}", new JsonObject { ["proc"] = needle }),
            _ => throw new InvalidOperationException("unreachable"),
        };
        return
        [
            new Item(id, ItemKind.Command, title, "ports")
            {
                Subtitle = "Ports and processes",
                Score = 1.0f,
                Actions = [ActionKind.Primary],
                Payload = payload,
            },
        ];
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (item.Kind == ItemKind.Process)
        {
            return action.Kind == ActionKind.Kill ? await KillAsync(item, action, cancellationToken).ConfigureAwait(false) : new Outcome.Done();
        }

        var needle = item.Payload?["proc"] is JsonValue name && name.TryGetValue<string>(out var text) ? text : null;
        IReadOnlyList<ProcRow> rows;
        try
        {
            rows = needle is not null
                ? await os.ByName(needle, cancellationToken).ConfigureAwait(false)
                : await os.ByPort(IntOf(item, "port"), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw FeatureException.Other($"Could not read processes: {e.Message}");
        }

        var ordered = needle is not null
            ? rows.OrderByDescending(r => r.MemBytes).ThenBy(r => r.Pid)
            : rows.OrderBy(r => r.Pid);
        var showCommand = ShowCommandLine();
        return new Outcome.ShowItems([.. ordered.Take(MaxRows).Select((row, i) => ProcessItem(row, showCommand, 1.0f - (i / 1000f)))]);
    }

    private static int? IntOf(Item item, string key) => item.Payload?[key] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static Item ProcessItem(ProcRow row, bool showCommand, float score)
    {
        var (title, subtitle) = FormatRow(row, showCommand);
        return new Item(string.Create(CultureInfo.InvariantCulture, $"ports:pid:{row.Pid}"), ItemKind.Process, title, "ports")
        {
            Subtitle = subtitle,
            Score = score,
            Actions = [ActionKind.Kill],
            Payload = new JsonObject { ["pid"] = row.Pid, ["name"] = row.Name },
        };
    }

    private static string FormatMemory(ulong bytes)
    {
        const ulong Mb = 1024 * 1024;
        return bytes >= 1024 * Mb
            ? string.Create(CultureInfo.InvariantCulture, $"{(double)bytes / (1024 * Mb):F1} GB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes / Mb} MB");
    }

    private static string FormatUptime(ulong seconds) => seconds switch
    {
        < 60 => string.Create(CultureInfo.InvariantCulture, $"{seconds} s"),
        < 3600 => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min"),
        < 86400 => string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600} h {seconds % 3600 / 60} min"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{seconds / 86400} d {seconds % 86400 / 3600} h"),
    };

    private bool ShowCommandLine()
    {
        var features = config?.Current.Features;
        return features is null
            || !features.TryGetValue("ports", out var table)
            || !table.TryGetValue("show_command_line", out var value)
            || value is not bool on
            || on;
    }

    private async Task<Outcome> KillAsync(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        if (IntOf(item, "pid") is not { } pid || pid < 2)
        {
            throw FeatureException.Other("missing pid");
        }

        var key = pid.ToString(CultureInfo.InvariantCulture);
        if (!guard.Consume(action.ConfirmToken, key))
        {
            return guard.Issue(key);
        }

        var name = item.Payload?["name"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "the process";
        return await os.Kill(pid, cancellationToken).ConfigureAwait(false) switch
        {
            KillResult.Done => new Outcome.Done(),
            KillResult.Denied => throw FeatureException.Other($"Could not end {name}. It may need admin rights."),
            KillResult.Gone => throw FeatureException.Other($"{name} is no longer running."),
            _ => throw FeatureException.Other($"Could not end {name}."),
        };
    }
}
