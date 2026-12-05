using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary>Why a pin change was refused. The text is shown to the user, see <see cref="HomeConfig.Message"/>.</summary>
internal enum PinError
{
    /// <summary>Only apps and files can be pinned, and the id must fit <see cref="HomeConfig.MaxPinLength"/>.</summary>
    Invalid,

    /// <summary>The item is not in the current results, so it cannot be pinned.</summary>
    Unavailable,

    /// <summary><see cref="HomeConfig.MaxPins"/> items are already pinned.</summary>
    Full,
}

/// <summary>The outcome of <see cref="HomeConfig.Toggle"/>: whether the item is now pinned, or why the change was refused.</summary>
internal readonly record struct PinResult(bool Pinned, PinError? Error);

/// <summary><c>[home]</c>: the pinned items of the home list.</summary>
internal sealed class HomeConfig
{
    /// <summary>Most ids <c>[home] pins</c> may hold.</summary>
    public const int MaxPins = 24;

    /// <summary>Longest pin id, in characters (code points).</summary>
    public const int MaxPinLength = 1024;

    private TomlTable raw = new();

    /// <summary>Pinned item ids (<c>app:</c> or <c>file:</c> keys), in pin order.</summary>
    public List<string> Pins { get; set; } = [];

    /// <summary>Whether <paramref name="id"/> may be pinned: an <c>app:</c> or <c>file:</c> key of at most <see cref="MaxPinLength"/> characters.</summary>
    public static bool IsValidPin(string id) =>
        (id.StartsWith("app:", StringComparison.Ordinal) || id.StartsWith("file:", StringComparison.Ordinal))
        && id.EnumerateRunes().Count() <= MaxPinLength;

    /// <summary>Drops invalid and repeated ids and cuts the list to <see cref="MaxPins"/>, keeping order. Used on load so an old or hand-edited config still opens.</summary>
    public static List<string> Sanitize(IEnumerable<string> pins)
    {
        var result = new List<string>();
        foreach (var pin in pins)
        {
            if (IsValidPin(pin) && !result.Contains(pin, StringComparer.Ordinal) && result.Count < MaxPins)
            {
                result.Add(pin);
            }
        }

        return result;
    }

    /// <summary>The message shown to the user for <paramref name="error"/>.</summary>
    public static string Message(PinError error) => error switch
    {
        PinError.Invalid => "only apps and files can be pinned",
        PinError.Unavailable => "that result is no longer available to pin",
        PinError.Full => $"you can pin at most {MaxPins} items; unpin one first",
        _ => throw new ArgumentOutOfRangeException(nameof(error)),
    };

    /// <summary>
    /// Unpins <paramref name="id"/> when pinned, else pins it. <paramref name="known"/> says whether the id is in the current results;
    /// an unknown id can only be unpinned.
    /// </summary>
    public PinResult Toggle(string id, bool known)
    {
        var index = Pins.IndexOf(id);
        if (index >= 0)
        {
            Pins.RemoveAt(index);
            return new PinResult(false, null);
        }

        if (!IsValidPin(id))
        {
            return new PinResult(false, PinError.Invalid);
        }

        if (!known)
        {
            return new PinResult(false, PinError.Unavailable);
        }

        if (Pins.Count >= MaxPins)
        {
            return new PinResult(false, PinError.Full);
        }

        Pins.Add(id);
        return new PinResult(true, null);
    }

    internal static HomeConfig From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Pins = reader.Strings("pins") ?? [],
    };

    internal TomlTable ToTable()
    {
        raw["pins"] = TomlWrite.Strings(Pins);
        return raw;
    }
}
