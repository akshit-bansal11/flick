namespace Flick;

/// <summary>One page of the Settings window, in sidebar order (<c>PAGES</c> in <c>apps/desktop/src/settings/Nav.tsx</c>).</summary>
internal enum SettingsPage
{
    /// <summary>The launcher hotkey, startup, where Find looks.</summary>
    General,

    /// <summary>Colour scheme and themes.</summary>
    Appearance,

    /// <summary>Each prefix with its modules and their options.</summary>
    Prefixes,

    /// <summary>The Snip switch, hotkeys and language.</summary>
    Snip,

    /// <summary>AI providers and their keys.</summary>
    Providers,

    /// <summary>The model of each job: Ask, Translate and Snip, with the Ask keys.</summary>
    Models,

    /// <summary>Decision engines.</summary>
    Engine,

    /// <summary>Quick capture targets and webhooks.</summary>
    Integrations,

    /// <summary>Version, licence and links.</summary>
    About,
}

/// <summary>Names, groups and navigation of <see cref="SettingsPage"/>.</summary>
internal static class SettingsPages
{
    /// <summary>Every page, in sidebar order.</summary>
    public static IReadOnlyList<SettingsPage> All { get; } = Enum.GetValues<SettingsPage>();

    /// <summary>The section string that names the page (<c>open_settings</c> payloads, <c>OpenSettings</c> effects).</summary>
    public static string Id(this SettingsPage page) => page switch
    {
        SettingsPage.General => "general",
        SettingsPage.Appearance => "appearance",
        SettingsPage.Prefixes => "prefixes",
        SettingsPage.Snip => "snip",
        SettingsPage.Providers => "providers",
        SettingsPage.Models => "models",
        SettingsPage.Engine => "engine",
        SettingsPage.Integrations => "integrations",
        _ => "about",
    };

    /// <summary>The sidebar label.</summary>
    public static string Label(this SettingsPage page) => page switch
    {
        SettingsPage.General => "General",
        SettingsPage.Appearance => "Appearance",
        SettingsPage.Prefixes => "Prefixes",
        SettingsPage.Snip => "Snip",
        SettingsPage.Providers => "Providers",
        SettingsPage.Models => "Models",
        SettingsPage.Engine => "Decision engine",
        SettingsPage.Integrations => "Integrations",
        _ => "About",
    };

    /// <summary>The sidebar group caption; null for About, which sits at the bottom.</summary>
    public static string? Group(this SettingsPage page) => page switch
    {
        SettingsPage.General or SettingsPage.Appearance or SettingsPage.Prefixes or SettingsPage.Snip => "Launcher",
        SettingsPage.Providers or SettingsPage.Models or SettingsPage.Engine => "AI",
        SettingsPage.Integrations => "Connect",
        _ => null,
    };

    /// <summary>
    /// The page a section string names (<c>resolveView</c> of SettingsApp.tsx): a leading <c>#</c> is dropped, <c>ai-providers</c> is
    /// Providers and <c>features</c> is Prefixes; an unknown or missing section keeps <paramref name="current"/>.
    /// </summary>
    public static SettingsPage Resolve(string? section, SettingsPage current)
    {
        var name = section is ['#', .. var rest] ? rest : section;
        return name switch
        {
            "ai-providers" => SettingsPage.Providers,
            "features" => SettingsPage.Prefixes,
            _ => All.FirstOrDefault(page => page.Id() == name, current),
        };
    }

    /// <summary>The page <paramref name="delta"/> steps away in sidebar order, wrapping (Ctrl+Tab, Ctrl+Shift+Tab).</summary>
    public static SettingsPage Step(this SettingsPage page, int delta)
    {
        var count = All.Count;
        return All[((((int)page + delta) % count) + count) % count];
    }
}

/// <summary>A section of the Prefixes page (<c>prefixGroups.ts</c>): a launcher prefix with its mode switch and its modules.</summary>
/// <param name="Id">Stable id.</param>
/// <param name="Mode">The prefix it belongs to; null for a group without one.</param>
/// <param name="Title">The heading.</param>
/// <param name="Summary">One line under the heading.</param>
/// <param name="Toggle"><c>find</c> or <c>query</c> when the group starts with that mode's switch; else null.</param>
/// <param name="ToggleLabel">The switch's label.</param>
/// <param name="Features">Feature ids, in display order.</param>
internal sealed record PrefixGroup(string Id, Mode? Mode, string Title, string Summary, string? Toggle, string ToggleLabel, IReadOnlyList<string> Features);

/// <summary>The Prefixes page layout, with Linux wording (no programs; desktop settings pages).</summary>
internal static class PrefixGroups
{
    /// <summary>The groups in prefix order. <c>files</c> is not listed: the Files and folders switch governs it.</summary>
    public static IReadOnlyList<PrefixGroup> All { get; } =
    [
        new("find", Mode.Find, Mode.Find.Label(), "Apps, recent files, files and folders", "find", "Files and folders", ["apps", "nlfind", "recent"]),
        new("commands", Mode.Commands, Mode.Commands.Label(), "System, desktop settings, web shortcuts, media, ports and capture", null, string.Empty, ["syscmd", "web", "media", "ports", "capture", "links", "syssettings"]),
        new("calc", Mode.Calc, Mode.Calc.Label(), "Math, units, currency, time zones and developer tools", null, string.Empty, ["math", "devutils"]),
        new("query", Mode.Query, Mode.Query.Label(), "Your AI providers", "query", "Ask", ["explain"]),
        new("translate", Mode.Translate, Mode.Translate.Label(), "Text into your language, with your AI providers", null, string.Empty, ["translate"]),
        new("windows", Mode.Windows, Mode.Windows.Label(), "Open windows", null, string.Empty, ["windows"]),
        new("snippets", Mode.Snippets, Mode.Snippets.Label(), "Saved text snippets", null, string.Empty, ["snippets"]),
        new("clipboard", Mode.Clipboard, Mode.Clipboard.Label(), "Clipboard history", null, string.Empty, ["clipboard"]),
        new("emoji", Mode.Emoji, Mode.Emoji.Label(), "Emojis and symbols", null, string.Empty, ["emoji"]),
        new("everywhere", null, "Everywhere", "Applies to every search", null, string.Empty, ["frecency"]),
    ];

    /// <summary>Features with a page or switch of their own; the Prefixes page leaves them out.</summary>
    public static IReadOnlyList<string> Elsewhere { get; } = ["snip", "files"];

    /// <summary>The group that collects features no other group lists, so a new feature never disappears.</summary>
    public static PrefixGroup Other { get; } = new("other", null, "Other", "Modules without a prefix", null, string.Empty, []);

    /// <summary>The groups to show with their features, in order. A group with no feature and no switch is left out.</summary>
    public static IReadOnlyList<(PrefixGroup Group, IReadOnlyList<FeatureView> Features)> Layout(IReadOnlyList<FeatureView> views)
    {
        var listed = All.SelectMany(group => group.Features).Concat(Elsewhere).ToHashSet(StringComparer.Ordinal);
        List<FeatureView> rest = [.. views.Where(view => !listed.Contains(view.Id))];
        IReadOnlyList<PrefixGroup> groups = rest.Count > 0 ? [.. All, Other] : All;
        var layout = new List<(PrefixGroup, IReadOnlyList<FeatureView>)>();
        foreach (var group in groups)
        {
            List<FeatureView> features = group == Other ? rest : [.. group.Features.Select(id => views.FirstOrDefault(view => view.Id == id)).OfType<FeatureView>()];
            if (features.Count > 0 || group.Toggle is not null)
            {
                layout.Add((group, features));
            }
        }

        return layout;
    }
}
