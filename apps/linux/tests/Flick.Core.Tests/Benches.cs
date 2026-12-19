namespace Flick;

/// <summary>
/// The timing tests run alone, after every parallel test: on a 4-core runner the other test classes otherwise share the CPU with
/// them and the p95 measures the contention, not the code.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Benches
{
    /// <summary>The collection name.</summary>
    public const string Name = "benches";
}

/// <summary>Tests that change the prefixes in use run alone, so no other test reads a prefix while one is changed.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PrefixCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "prefixes";
}
