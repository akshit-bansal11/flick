using System.Text.Json.Nodes;

namespace Flick;

/// <summary>Runs system commands. The Linux shell implements it over logind, NetworkManager, BlueZ and <c>gio</c>; tests use a fake.</summary>
internal interface ISysExec
{
    /// <summary>The ids of the commands that work on this machine (logind's <c>Can*</c> answers, the radios present, <c>gio</c> installed). Asked once per start.</summary>
    IReadOnlySet<string> Probe();

    /// <summary>Runs the command with this id. Null when it worked, else a sentence for the user.</summary>
    Task<string?> Run(string id, CancellationToken cancellationToken);
}

/// <summary>
/// System commands (lock, sleep, restart, shut down, sign out, Empty Trash, Wi-Fi, Bluetooth) with the double-Enter guard, as
/// <c>crates/features/src/syscmd/mod.rs</c>. A command the machine cannot do is not offered. <c>query()</c> reads memory only.
/// </summary>
internal sealed class SysCmdFeature(ISysExec exec, Func<long>? clock = null) : IFeature
{
    private static readonly Cmd[] Commands =
    [
        new("lock", "Lock", ["lock"], false),
        new("sleep", "Sleep", ["sleep"], false),
        new("hibernate", "Hibernate", ["hibernate"], false),
        new("restart", "Restart", ["restart", "reboot"], true),
        new("shutdown", "Shut down", ["shut down", "shutdown", "power off"], true),
        new("sign_out", "Sign out", ["sign out", "log off", "logout"], true),
        new("empty_trash", "Empty Trash", ["empty trash", "empty bin"], true),
        new("wifi_on", "Wi-Fi on", ["wifi on", "wi-fi on"], false),
        new("wifi_off", "Wi-Fi off", ["wifi off", "wi-fi off"], false),
        new("bluetooth_on", "Bluetooth on", ["bluetooth on", "bt on"], false),
        new("bluetooth_off", "Bluetooth off", ["bluetooth off", "bt off"], false),
    ];

    private readonly ConfirmGuard guard = new(clock ?? (() => Environment.TickCount64));
    private IReadOnlySet<string>? supported;

    /// <inheritdoc />
    public string Id => "syscmd";

    /// <inheritdoc />
    public string Title => "System commands";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "Lock, sleep, restart, shut down, Wi-Fi and Bluetooth toggles and more.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Command];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx) => Volatile.Write(ref supported, exec.Probe());

    /// <inheritdoc />
    public void Stop()
    {
        Volatile.Write(ref supported, null);
        guard.Clear();
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        var text = input.Text.Trim();
        if (text.Length == 0 || Volatile.Read(ref supported) is not { } offered)
        {
            return [];
        }

        List<Item> rows = [];
        foreach (var command in Commands)
        {
            if (!offered.Contains(command.Id))
            {
                continue;
            }

            var best = 0f;
            foreach (var alias in command.Aliases)
            {
                if (Keywords.Score(text, alias) is { } score && score > best)
                {
                    best = score;
                }
            }

            if (best > 0f)
            {
                rows.Add(new Item($"syscmd:{command.Id}", ItemKind.Command, command.Title, "syscmd")
                {
                    Subtitle = command.Guarded ? "Press Enter twice to confirm" : "System command",
                    Score = best,
                    Actions = [ActionKind.Primary],
                    Payload = new JsonObject { ["command_id"] = command.Id },
                });
            }
        }

        return rows;
    }

    /// <inheritdoc />
    public async Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken)
    {
        var id = item.Payload?["command_id"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        var command = Commands.FirstOrDefault(c => c.Id == id) ?? throw FeatureException.Other("unknown command");
        if (Volatile.Read(ref supported) is not { } offered || !offered.Contains(command.Id))
        {
            throw FeatureException.Other($"{command.Title} is not available on this computer");
        }

        if (command.Guarded && !guard.Consume(action.ConfirmToken, command.Id))
        {
            return guard.Issue(command.Id);
        }

        var error = await exec.Run(command.Id, cancellationToken).ConfigureAwait(false);
        return error is null ? new Outcome.HideLauncher() : throw FeatureException.Other(error);
    }

    private sealed record Cmd(string Id, string Title, string[] Aliases, bool Guarded);
}
