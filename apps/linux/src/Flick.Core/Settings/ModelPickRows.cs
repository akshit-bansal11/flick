using System.Globalization;

namespace Flick;

/// <summary>One model in a picker: the <c>provider/model</c> value and the line shown.</summary>
/// <param name="Value">The pick as stored.</param>
/// <param name="Text">Id, price and capability tags.</param>
internal sealed record ModelOption(string Value, string Text);

/// <summary>An enabled provider's indexed models, cheapest first.</summary>
/// <param name="ProviderId">Provider id.</param>
/// <param name="Title">The provider's name.</param>
/// <param name="Fetched">When the list was fetched (RFC 3339), or null.</param>
/// <param name="Models">The picker options.</param>
internal sealed record ModelGroup(string ProviderId, string Title, string? Fetched, IReadOnlyList<ModelOption> Models);

/// <summary>A job a model is picked for, as the Models page lists it.</summary>
/// <param name="Role">The role.</param>
/// <param name="Label">Row label.</param>
/// <param name="Description">What the model does.</param>
internal sealed record RoleRow(ModelRole Role, string Label, string Description);

/// <summary>The Models page's decisions (<c>Models.tsx</c>, <c>modelOptions.ts</c> and <c>apply_pick</c> of the Windows app), kept out of the window.</summary>
internal static class ModelPickRows
{
    /// <summary>The sections of the page, in order: a title and its role rows.</summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<RoleRow> Rows)> Sections { get; } =
    [
        ("Ask (?)", [new RoleRow(ModelRole.Ask, "Ask model", "Answers typed after ? in the bar.")]),
        ("Translate (?=)", [new RoleRow(ModelRole.Translate, "Translate model", "Translates text typed after ?= in the bar.")]),
        ("Snip AI",
        [
            new RoleRow(ModelRole.SnipText, "Text", "Used by Snip functions that send text."),
            new RoleRow(ModelRole.SnipImage, "Image", "Used by Snip functions that send a screenshot."),
            new RoleRow(ModelRole.SnipVideo, "Video", "Used by Snip functions that send a recording."),
        ]),
    ];

    /// <summary>The enabled providers that have indexed models, in provider order, each with its models cheapest first.</summary>
    public static IReadOnlyList<ModelGroup> Groups(AppConfig config, ModelIndex index) =>
    [
        .. ProviderSettings.OrderedIds(config)
            .Where(id => ProviderSettings.Entry(config, id) is { Enabled: true } && index.Providers.ContainsKey(id))
            .Select(id => new ModelGroup(
                id,
                (ProviderPresets.Find(id) ?? ProviderPresets.Find("custom"))!.Title,
                index.Fetched.GetValueOrDefault(id),
                [.. CheapestFirst(index.Providers[id]).Select(record => new ModelOption($"{id}/{record.Id}", OptionText(record)))])),
    ];

    /// <summary>Price per 1M tokens in words; "price unknown" when neither the API nor the catalog gave one.</summary>
    public static string PriceText(ModelCaps caps)
    {
        if (caps.PriceIn is null && caps.PriceOut is null)
        {
            return "price unknown";
        }

        if ((caps.PriceIn ?? 0) + (caps.PriceOut ?? 0) == 0)
        {
            return "free";
        }

        return $"{Usd(caps.PriceIn ?? 0)} in, {Usd(caps.PriceOut ?? 0)} out per 1M tokens";
    }

    /// <summary>The records cheapest first (unknown prices last); equal ranks keep id order.</summary>
    public static IReadOnlyList<ModelRecord> CheapestFirst(IReadOnlyList<ModelRecord> records) =>
        [.. records.OrderBy(r => r.Caps.PriceIn is null && r.Caps.PriceOut is null ? double.PositiveInfinity : (r.Caps.PriceIn ?? 0) + (r.Caps.PriceOut ?? 0)).ThenBy(r => r.Id, StringComparer.Ordinal)];

    /// <summary>Option text: the id, then the price, "img", "video" and the effort levels when present.</summary>
    public static string OptionText(ModelRecord record)
    {
        List<string> tags = [PriceText(record.Caps)];
        if (record.Caps.Image)
        {
            tags.Add("img");
        }

        if (record.Caps.Video)
        {
            tags.Add("video");
        }

        if (record.Caps.Efforts.Count > 0)
        {
            tags.Add("effort " + string.Join('/', record.Caps.Efforts));
        }

        return $"{record.Id} ({string.Join(", ", tags)})";
    }

    /// <summary>What the Auto choice of <paramref name="role"/> is now, or why there is none.</summary>
    public static string AutoText(AppConfig config, ModelIndex index, IReadOnlyList<ModelGroup> groups, ModelRole role)
    {
        if (ModelResolve.Resolve(index, ProviderSettings.EnabledIds(config), role, config.Pick(role)) is not { } resolved)
        {
            return "Auto: none. " + NoneReason(role);
        }

        var title = groups.FirstOrDefault(g => g.ProviderId == resolved.Provider)?.Title ?? resolved.Provider;
        var caps = index.Get(resolved.Provider, resolved.Model);
        return $"Auto: {title} · {resolved.Model}" + (caps is null ? string.Empty : $" ({PriceText(caps)})");
    }

    /// <summary>Why Auto found nothing for <paramref name="role"/>.</summary>
    public static string NoneReason(ModelRole role) => role switch
    {
        ModelRole.SnipImage => "No image-capable model among your providers.",
        ModelRole.SnipVideo => "No video-capable model among your providers.",
        _ => "Add a provider in Providers first.",
    };

    /// <summary>The note under a picker when the chosen model is known and lacks what the role sends; null otherwise.</summary>
    public static string? Warning(ModelRole role, ModelCaps? chosen) => chosen switch
    {
        { Image: false } when role == ModelRole.SnipImage => "This model may not read images. It is sent anyway; failures come from the provider.",
        { Video: false } when role == ModelRole.SnipVideo => "This model may not read video. It is sent anyway; failures come from the provider.",
        _ => null,
    };

    /// <summary>The line under a provider on the Providers page: "N models detected, X read images, Y read video."; null before any list.</summary>
    public static string? DetectionText(IReadOnlyList<ModelRecord>? records) => records is { Count: > 0 }
        ? string.Create(CultureInfo.InvariantCulture, $"{records.Count} models detected, {records.Count(r => r.Caps.Image)} read images, {records.Count(r => r.Caps.Video)} read video.")
        : null;

    /// <summary>The line under a provider on the Models page: how many models and when they were read.</summary>
    public static string Detected(ModelGroup group) =>
        string.Create(CultureInfo.InvariantCulture, $"{group.Models.Count} models") + (group.Fetched is { Length: >= 10 } fetched ? ", updated " + fetched[..10] : string.Empty) + ".";

    /// <summary>
    /// Sets the pick of <paramref name="role"/> (<c>apply_pick</c>); null clears it. The pick must be <c>provider/model</c> of an enabled
    /// provider with that model in the index, else <see cref="FeatureException"/>.
    /// </summary>
    public static void Pick(AppConfig config, ModelIndex index, ModelRole role, string? id)
    {
        if (id is not null)
        {
            if (id.Split('/', 2) is not [{ Length: > 0 } provider, { Length: > 0 } model])
            {
                throw FeatureException.Other("The pick is <provider>/<model>.");
            }

            if (!ProviderSettings.EnabledIds(config).Contains(provider))
            {
                throw FeatureException.Other("That provider is not enabled.");
            }

            if (index.Get(provider, model) is null)
            {
                throw FeatureException.Other("That model is not in the list.");
            }
        }

        config.SetPick(role, id);
    }

    private static string Usd(double value) => "$" + value.ToString("0.###", CultureInfo.InvariantCulture);
}
