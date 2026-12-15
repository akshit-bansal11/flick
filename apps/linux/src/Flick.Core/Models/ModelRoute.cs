namespace Flick;

/// <summary>
/// Which model a role asks (<c>Route</c> in <c>commands/models.rs</c>): the one the user picked and nothing else (<see cref="Pinned"/>), the
/// cheapest capable one tried first with the other providers behind it (<see cref="Auto"/>), or no indexed model, so the plain provider
/// order (<see cref="None"/>).
/// </summary>
internal abstract record ModelRoute
{
    private ModelRoute()
    {
    }

    /// <summary><c>provider/model</c> of the route; null when there is none.</summary>
    public string? Id => this switch
    {
        Pinned pinned => $"{pinned.Provider}/{pinned.Model}",
        Auto auto => $"{auto.Provider}/{auto.Model}",
        _ => null,
    };

    /// <summary>The route of <paramref name="role"/>. <paramref name="bar"/> is the model chosen on the bar with Ctrl+T: it counts only when it is not the automatic one, so leaving the bar on auto never pins it.</summary>
    public static ModelRoute For(AppConfig config, ModelIndex index, ModelRole role, string? bar)
    {
        var enabled = ProviderSettings.EnabledIds(config);
        var auto = ModelResolve.Resolve(index, enabled, role, null);
        var chosen = bar is not null && bar != (auto is null ? null : $"{auto.Provider}/{auto.Model}") ? bar : null;
        return ModelResolve.Resolve(index, enabled, role, chosen ?? config.Pick(role)) switch
        {
            { Auto: true } found => new Auto(found.Provider, found.Model),
            { } found => new Pinned(found.Provider, found.Model),
            _ => new None(),
        };
    }

    /// <summary>Exactly this model: no fallback.</summary>
    internal sealed record Pinned(string Provider, string Model) : ModelRoute;

    /// <summary>This model first, then the other providers.</summary>
    internal sealed record Auto(string Provider, string Model) : ModelRoute;

    /// <summary>No indexed model: the providers in order.</summary>
    internal sealed record None : ModelRoute;
}
