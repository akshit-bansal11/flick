using Tomlyn.Model;

namespace Flick.Toml;

/// <summary>Helpers for writing model values into a <see cref="TomlTable"/>.</summary>
internal static class TomlWrite
{
    /// <summary>A TOML array of strings.</summary>
    public static TomlArray Strings(IEnumerable<string> items)
    {
        var array = new TomlArray();
        foreach (var item in items)
        {
            array.Add(item);
        }

        return array;
    }

    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/>, or removes it when the value is null.</summary>
    public static void SetOrRemove(this TomlTable table, string key, object? value)
    {
        if (value is null)
        {
            table.Remove(key);
        }
        else
        {
            table[key] = value;
        }
    }
}
