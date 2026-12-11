using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Flick;

/// <summary>One row of a developer utility: what the list shows and what Copy copies.</summary>
internal sealed record DevRow(string Title, string Subtitle, string Value)
{
    /// <summary>A row whose title is its value.</summary>
    public static DevRow Of(string value, string subtitle) => new(value, subtitle, value);
}

/// <summary>
/// After <c>=</c>: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON (<c>crates/features/src/devutils/mod.rs</c>).
/// Rows carry <c>payload.value</c>; on <c>copy_result</c> the shell copies it and <see cref="Execute"/> answers <see cref="Outcome.Copied"/>.
/// </summary>
/// <param name="clock">Unix ms; the system clock when null.</param>
/// <param name="zone">Zone of the "Local time" row; the machine's when null.</param>
internal sealed class DevUtilsFeature(Func<long>? clock = null, TimeZoneInfo? zone = null) : IFeature
{
    private readonly Func<long> now = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    private readonly TimeZoneInfo local = zone ?? TimeZoneInfo.Local;

    /// <inheritdoc />
    public string Id => "devutils";

    /// <inheritdoc />
    public string Title => "Developer utilities";

    /// <inheritdoc />
    public string VersionTag => "v0.0.1";

    /// <inheritdoc />
    public string Summary => "After `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON.";

    /// <inheritdoc />
    public bool DefaultEnabled => true;

    /// <inheritdoc />
    public IReadOnlyList<SearchMode> Modes { get; } = [SearchMode.Calc];

    /// <inheritdoc />
    public SettingsSchema SettingsSchema => SettingsSchema.Empty;

    /// <inheritdoc />
    public void Start(FeatureCtx ctx)
    {
    }

    /// <inheritdoc />
    public void Stop()
    {
    }

    /// <inheritdoc />
    public IReadOnlyList<Item> Query(Input input)
    {
        if (DevCommand.Parse(input.Text) is not { } command)
        {
            return [];
        }

        var rows = Rows(command, now());
        var items = new Item[rows.Count];
        for (var index = 0; index < rows.Count; index++)
        {
            items[index] = new Item("devutils:" + index.ToString(CultureInfo.InvariantCulture), ItemKind.Result, rows[index].Title, "devutils")
            {
                Subtitle = rows[index].Subtitle,
                Score = 1000 - index,
                Actions = [ActionKind.CopyResult],
                Payload = new JsonObject { ["value"] = rows[index].Value },
            };
        }

        return items;
    }

    /// <inheritdoc />
    public Task<Outcome> Execute(Item item, FeatureAction action, CancellationToken cancellationToken) =>
        action.Kind == ActionKind.CopyResult ? Task.FromResult<Outcome>(new Outcome.Copied()) : throw FeatureException.Other("unsupported action");

    /// <summary>Whitespace collapsed, cut to <paramref name="max"/> Unicode scalars (Rust <c>char</c>s) with "...".</summary>
    public static string Preview(string text, int max)
    {
        var one = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var builder = new StringBuilder();
        var count = 0;
        foreach (var rune in one.EnumerateRunes())
        {
            if (count == max)
            {
                return builder.Append("...").ToString();
            }

            builder.Append(rune.ToString());
            count++;
        }

        return one;
    }

    /// <summary>The rows of <paramref name="command"/> at <paramref name="nowMs"/>.</summary>
    public List<DevRow> Rows(DevCommand command, long nowMs)
    {
        var ms = (ulong)Math.Max(nowMs, 0);
        var text = command.Argument ?? string.Empty;
        try
        {
            return command.Op switch
            {
                DevOp.UuidV4 => [DevRow.Of(DevIds.UuidV4(RandomNumberGenerator.GetBytes(16)), "UUID v4")],
                DevOp.UuidV7 => [DevRow.Of(DevIds.UuidV7(ms, RandomNumberGenerator.GetBytes(16)), "UUID v7")],
                DevOp.Ulid => [DevRow.Of(DevIds.Ulid(ms, RandomNumberGenerator.GetBytes(10)), "ULID")],
                DevOp.Password => Password(command.Length),
                DevOp.Base64Encode => [DevRow.Of(DevEncode.Base64Encode(text), "Base64")],
                DevOp.Base64Decode => Failing("Base64 decode failed", () => DevRow.Of(DevEncode.Base64Decode(text), "Base64 decoded")),
                DevOp.UrlEncode => [DevRow.Of(DevEncode.UrlEncode(text), "URL encoded")],
                DevOp.UrlDecode => Failing("URL decode failed", () => DevRow.Of(DevEncode.UrlDecode(text), "URL decoded")),
                DevOp.Sha256 => [DevRow.Of(DevEncode.Sha256(text), "SHA-256")],
                DevOp.Sha512 => [DevRow.Of(DevEncode.Sha512(text), "SHA-512")],
                DevOp.Timestamp => Timestamp(command.Argument, nowMs),
                _ => Failing("Invalid JSON", () =>
                {
                    var pretty = DevJson.Format(text);
                    return new DevRow("Formatted JSON", Preview(pretty, 80), pretty);
                }),
            };
        }
        catch (DevException)
        {
            // Only the timestamp rows throw here; an unreadable timestamp shows no rows, as on Windows.
            return [];
        }
    }

    private static List<DevRow> Password(int length)
    {
        var password = DevPassword.Make(length, RandomNumberGenerator.GetInt32);
        return [DevRow.Of(password, string.Create(CultureInfo.InvariantCulture, $"Password, {password.Length} characters"))];
    }

    private static List<DevRow> Failing(string what, Func<DevRow> row)
    {
        try
        {
            return [row()];
        }
        catch (DevException e)
        {
            return [new DevRow(e.Message, what, e.Message)];
        }
    }

    private List<DevRow> Timestamp(string? argument, long nowMs)
    {
        if (argument is null)
        {
            var seconds = DevTime.FloorDiv(nowMs, 1000);
            var iso = DevTime.Civil(seconds, "T") is { } civil ? civil + "Z" : string.Empty;
            var secondsText = seconds.ToString(CultureInfo.InvariantCulture);
            var msText = nowMs.ToString(CultureInfo.InvariantCulture);
            return [new(secondsText, "Unix seconds, now", secondsText), new(msText, "Unix milliseconds, now", msText), new(iso, "ISO 8601, UTC, now", iso)];
        }

        if (long.TryParse(argument, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return [DevRow.Of(DevTime.Utc(number), "UTC"), DevRow.Of(DevTime.Local(number, local), "Local time")];
        }

        var unix = DevTime.Unix(argument);
        return
        [
            DevRow.Of(unix.ToString(CultureInfo.InvariantCulture), "Unix seconds, read as UTC"),
            DevRow.Of((unix * 1000).ToString(CultureInfo.InvariantCulture), "Unix milliseconds, read as UTC"),
        ];
    }
}
