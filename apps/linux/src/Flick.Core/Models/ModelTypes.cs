namespace Flick;

/// <summary>What one model can do and what it costs (<c>ModelCaps</c> in <c>crates/launcher-core/src/models.rs</c>). A null price is unknown and ranks last.</summary>
/// <param name="Efforts">Effort levels the model accepts, low to max; empty when it has none.</param>
/// <param name="Image">Accepts image input.</param>
/// <param name="Video">Accepts video input.</param>
/// <param name="PriceIn">USD per 1M input tokens.</param>
/// <param name="PriceOut">USD per 1M output tokens.</param>
internal sealed record ModelCaps(IReadOnlyList<string> Efforts, bool Image, bool Video, double? PriceIn, double? PriceOut)
{
    /// <summary>Text only, no effort, price unknown: what a model nothing is known about gets.</summary>
    public static ModelCaps Unknown { get; } = new([], false, false, null, null);

    /// <summary>The rank key: input plus output price; null when either is unknown.</summary>
    public double? Rank => PriceIn is { } input && PriceOut is { } output ? input + output : null;
}

/// <summary>One model id with its capabilities.</summary>
/// <param name="Id">The model id as the provider names it.</param>
/// <param name="Caps">What it can do.</param>
internal sealed record ModelRecord(string Id, ModelCaps Caps);

/// <summary>One model as a provider's list reports it (<c>ModelInfo</c> in <c>crates/providers/src/types.rs</c>). A null field means the API said nothing.</summary>
/// <param name="Id">The model id.</param>
/// <param name="Efforts">Effort levels, low to max; an empty list means none.</param>
/// <param name="Image">Accepts image input.</param>
/// <param name="Video">Accepts video input.</param>
/// <param name="PriceIn">USD per 1M input tokens.</param>
/// <param name="PriceOut">USD per 1M output tokens.</param>
internal sealed record ModelInfo(string Id, IReadOnlyList<string>? Efforts = null, bool? Image = null, bool? Video = null, double? PriceIn = null, double? PriceOut = null);

/// <summary>What a model is picked for.</summary>
internal enum ModelRole
{
    /// <summary>The Ask prefix.</summary>
    Ask,

    /// <summary>The Translate prefix.</summary>
    Translate,

    /// <summary>Snip text to AI.</summary>
    SnipText,

    /// <summary>Snip screenshot to AI.</summary>
    SnipImage,

    /// <summary>Snip recording to AI.</summary>
    SnipVideo,
}

/// <summary>A resolved provider and model.</summary>
/// <param name="Provider">Provider id.</param>
/// <param name="Model">Model id.</param>
/// <param name="Auto">True when the cheapest rule chose it, false for the user's own pick (pinned).</param>
internal sealed record ResolvedModel(string Provider, string Model, bool Auto);

/// <summary>Names and needs of <see cref="ModelRole"/>.</summary>
internal static class ModelRoles
{
    /// <summary>Every role, in the order the Models page lists them.</summary>
    public static IReadOnlyList<ModelRole> All { get; } = Enum.GetValues<ModelRole>();

    /// <summary>The stable name used in config and IPC.</summary>
    public static string Name(this ModelRole role) => role switch
    {
        ModelRole.Ask => "ask",
        ModelRole.Translate => "translate",
        ModelRole.SnipText => "snip_text",
        ModelRole.SnipImage => "snip_image",
        _ => "snip_video",
    };

    /// <summary>The role a name stands for, or null.</summary>
    public static ModelRole? Parse(string name) => All.Where(role => role.Name() == name).Select(role => (ModelRole?)role).FirstOrDefault();

    /// <summary>Whether a model with <paramref name="caps"/> can serve the role: the screenshot role needs images, the recording role video.</summary>
    public static bool Accepts(this ModelRole role, ModelCaps caps) => role switch
    {
        ModelRole.SnipImage => caps.Image,
        ModelRole.SnipVideo => caps.Video,
        _ => true,
    };
}
