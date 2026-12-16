namespace Flick;

/// <summary>Which sources the bar offers (<c>live_sources</c> in <c>window.rs</c>): Ask and Translate need a provider that is on.</summary>
internal static class LiveSources
{
    /// <summary>
    /// The running features, without Translate when no provider is on, plus <c>ask</c> when the Ask mode is on and a provider is. Without
    /// a provider the <c>?</c> and <c>?=</c> prefixes do nothing, so they are not offered.
    /// </summary>
    public static IReadOnlyList<string> Of(AppConfig config, IReadOnlyList<string> running)
    {
        var hasProvider = HasProvider(config);
        List<string> sources = [.. running.Where(id => hasProvider || id != "translate")];
        if (hasProvider && config.Modes.Query.Enabled)
        {
            sources.Add("ask");
        }

        return sources;
    }

    /// <summary>Whether any provider is switched on.</summary>
    public static bool HasProvider(AppConfig config) => config.Providers.Entries.Values.Any(e => e.Enabled);
}
