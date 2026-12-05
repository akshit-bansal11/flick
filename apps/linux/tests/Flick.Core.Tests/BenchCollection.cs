namespace Flick;

/// <summary>
/// The timing tests run alone, after every parallel test: on a 4-core runner the other test classes otherwise share the CPU with
/// them and the p95 measures the contention, not the code.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "benches";
}
