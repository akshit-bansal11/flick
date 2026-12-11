namespace Flick;

/// <summary>Why a clipboard change is not stored (<c>Reason</c> of <c>crates/features/src/clipboard/filter.rs</c>).</summary>
internal enum ClipSkip
{
    /// <summary>The copying app marked it concealed (password managers) or it is Flick's own copy.</summary>
    Excluded,

    /// <summary>History is paused.</summary>
    Paused,

    /// <summary>The copying app is in the ignored-apps list.</summary>
    IgnoredApp,

    /// <summary>No text, or only white space.</summary>
    Empty,

    /// <summary>Longer than the stored maximum.</summary>
    TooLong,

    /// <summary>Looks like a secret or API key (the detector Explain this uses).</summary>
    Secret,
}

/// <summary>Whether one clipboard change may be stored, as <c>decide</c> in <c>filter.rs</c>. Pure, so every skip reason is tested.</summary>
internal static class ClipFilter
{
    /// <summary>
    /// Null when <paramref name="text"/> copied from <paramref name="app"/> is stored, else why not. <paramref name="excluded"/> is the
    /// concealed-content check of the clipboard; <paramref name="max"/> is the longest stored text in characters.
    /// </summary>
    public static ClipSkip? Decide(string text, string app, bool excluded, bool paused, IReadOnlyList<string> ignored, int max)
    {
        if (excluded)
        {
            return ClipSkip.Excluded;
        }

        if (paused)
        {
            return ClipSkip.Paused;
        }

        if (IgnoredApp(app, ignored))
        {
            return ClipSkip.IgnoredApp;
        }

        if (text.Trim().Length == 0)
        {
            return ClipSkip.Empty;
        }

        if (text.Length > max && text.EnumerateRunes().Count() > max)
        {
            return ClipSkip.TooLong;
        }

        return SecretDetector.Find(text) is not null ? ClipSkip.Secret : null;
    }

    // Whether the app matches an ignored entry, with or without ".exe", ignoring case and surrounding space.
    private static bool IgnoredApp(string app, IReadOnlyList<string> ignored)
    {
        var name = Stem(app);
        if (name.Length == 0)
        {
            return false;
        }

        foreach (var entry in ignored)
        {
            var stem = Stem(entry);
            if (stem.Length > 0 && stem == name)
            {
                return true;
            }
        }

        return false;
    }

    private static string Stem(string name)
    {
        var lower = name.Trim().ToLowerInvariant();
        return lower.EndsWith(".exe", StringComparison.Ordinal) ? lower[..^4] : lower;
    }
}
