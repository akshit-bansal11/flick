using Flick.Toml;
using Tomlyn.Model;

namespace Flick;

/// <summary>One model provider entry (<c>[providers.&lt;id&gt;]</c>). No key is ever stored here, only the host a key was entered for.</summary>
internal sealed class ProviderEntry
{
    private TomlTable raw = new();

    /// <summary>Enabled by the user.</summary>
    public bool Enabled { get; set; }

    /// <summary>Wire format: <c>openai</c> or <c>anthropic</c>.</summary>
    public string Wire { get; set; } = "openai";

    /// <summary>Base URL.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Model name.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Extra models besides <see cref="Model"/>, offered as thinking modes. Not written when empty.</summary>
    public List<string> Models { get; set; } = [];

    /// <summary>Host the key was entered for. A null host is not written; an empty one is.</summary>
    public string? KeyHost { get; set; }

    /// <summary>Optional per-provider effort override.</summary>
    public string? Effort { get; set; }

    /// <summary>Supported effort levels per model id, low to max; filled by the model refresh. Not written when empty.</summary>
    public SortedDictionary<string, List<string>> Efforts { get; set; } = new(StringComparer.Ordinal);

    /// <summary>A built-in entry.</summary>
    internal static ProviderEntry Make(string wire, string baseUrl, string? keyHost, string model) =>
        new() { Wire = wire, BaseUrl = baseUrl, KeyHost = keyHost, Model = model };

    internal static ProviderEntry From(TomlReader reader)
    {
        var efforts = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var table = reader.Sub("efforts");
        foreach (var key in table.Source.Keys)
        {
            efforts[key] = table.Strings(key) ?? [];
        }

        return new ProviderEntry
        {
            raw = reader.Source,
            Enabled = reader.Bool("enabled", false),
            Wire = reader.String("wire", "openai"),
            BaseUrl = reader.String("base_url", string.Empty),
            Model = reader.String("model", string.Empty),
            Models = reader.Strings("models") ?? [],
            KeyHost = reader.OptionalString("key_host"),
            Effort = reader.OptionalString("effort"),
            Efforts = efforts,
        };
    }

    internal TomlTable ToTable()
    {
        raw["enabled"] = Enabled;
        raw["wire"] = Wire;
        raw["base_url"] = BaseUrl;
        raw["model"] = Model;
        if (Models.Count > 0)
        {
            raw["models"] = TomlWrite.Strings(Models);
        }
        else
        {
            raw.Remove("models");
        }

        raw.SetOrRemove("key_host", KeyHost);
        raw.SetOrRemove("effort", Effort);
        if (Efforts.Count > 0)
        {
            var table = new TomlTable();
            foreach (var (model, levels) in Efforts)
            {
                table[model] = TomlWrite.Strings(levels);
            }

            raw["efforts"] = table;
        }
        else
        {
            raw.Remove("efforts");
        }

        return raw;
    }
}

/// <summary><c>[providers]</c>: an <c>order</c> list plus one table per provider id. All disabled by default.</summary>
internal sealed class ProvidersConfig
{
    private TomlTable raw = new();

    /// <summary>Fallback order of provider ids.</summary>
    public List<string> Order { get; set; } = [];

    /// <summary>Provider tables by id.</summary>
    public SortedDictionary<string, ProviderEntry> Entries { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The built-in providers: five local or hosted OpenAI-compatible ones, Anthropic and a custom slot.</summary>
    public static ProvidersConfig Defaults()
    {
        (string Id, ProviderEntry Entry)[] table =
        [
            ("ollama", ProviderEntry.Make("openai", "http://localhost:11434/v1", null, string.Empty)),
            ("lmstudio", ProviderEntry.Make("openai", "http://localhost:1234/v1", null, string.Empty)),
            ("llamacpp", ProviderEntry.Make("openai", "http://localhost:8080/v1", null, string.Empty)),
            ("omniroute", ProviderEntry.Make("openai", "http://localhost:20128/v1", null, "auto")),
            ("openrouter", ProviderEntry.Make("openai", "https://openrouter.ai/api/v1", "openrouter.ai", string.Empty)),
            ("anthropic", ProviderEntry.Make("anthropic", "https://api.anthropic.com", "api.anthropic.com", "claude-haiku-5-5")),
            ("openai", ProviderEntry.Make("openai", "https://api.openai.com/v1", "api.openai.com", string.Empty)),
            ("custom", ProviderEntry.Make("openai", string.Empty, string.Empty, string.Empty)),
        ];
        var config = new ProvidersConfig { Order = [.. table.Select(p => p.Id)] };
        foreach (var (id, entry) in table)
        {
            config.Entries[id] = entry;
        }

        return config;
    }

    /// <summary>
    /// The providers of a file: the tables it holds, replacing the built-in ones wholesale as the Windows app does. As on Windows,
    /// <c>order</c> is required and every other key must be a table.
    /// </summary>
    internal static ProvidersConfig From(TomlReader reader)
    {
        var config = new ProvidersConfig
        {
            raw = reader.Source,
            Order = reader.Strings("order") ?? [],
        };
        foreach (var id in reader.KeysExcept("order"))
        {
            config.Entries[id] = ProviderEntry.From(reader.Sub(id));
        }

        reader.Require("order");
        return config;
    }

    internal TomlTable ToTable()
    {
        foreach (var stale in raw.Where(p => p.Value is TomlTable && !Entries.ContainsKey(p.Key)).Select(p => p.Key).ToList())
        {
            raw.Remove(stale);
        }

        raw["order"] = TomlWrite.Strings(Order);
        foreach (var (id, entry) in Entries)
        {
            raw[id] = entry.ToTable();
        }

        return raw;
    }
}

/// <summary>One decision engine entry (<c>[decision.&lt;id&gt;]</c>).</summary>
internal sealed class EngineEntry
{
    private TomlTable raw = new();

    /// <summary>Enabled by the user.</summary>
    public bool Enabled { get; set; }

    /// <summary>Base URL, when the engine is a service.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Host the key was entered for.</summary>
    public string? KeyHost { get; set; }

    /// <summary>Request timeout in milliseconds.</summary>
    public long? TimeoutMs { get; set; }

    internal static EngineEntry From(TomlReader reader) => new()
    {
        raw = reader.Source,
        Enabled = reader.Bool("enabled", false),
        BaseUrl = reader.OptionalString("base_url"),
        KeyHost = reader.OptionalString("key_host"),
        TimeoutMs = reader.OptionalInt64("timeout_ms"),
    };

    internal TomlTable ToTable()
    {
        raw["enabled"] = Enabled;
        raw.SetOrRemove("base_url", BaseUrl);
        raw.SetOrRemove("key_host", KeyHost);
        raw.SetOrRemove("timeout_ms", TimeoutMs);
        return raw;
    }
}

/// <summary><c>[decision]</c>: the engine order, limits and one table per engine. All disabled by default.</summary>
internal sealed class DecisionConfig
{
    private TomlTable raw = new();

    /// <summary>Engine order; the built-in parser always runs first.</summary>
    public List<string> Order { get; set; } = ["laya", "kev", "llm", "jev", "custom"];

    /// <summary>Maximum candidates sent.</summary>
    public uint Candidates { get; set; } = 8;

    /// <summary>Minimum probability to accept an answer.</summary>
    public double Threshold { get; set; } = 0.6;

    /// <summary>Engine tables by id.</summary>
    public SortedDictionary<string, EngineEntry> Engines { get; set; } = DefaultEngines();

    /// <summary>
    /// The decision settings of a file: the engine tables it holds replace the built-in ones wholesale. As on Windows, <c>order</c>,
    /// <c>candidates</c> and <c>threshold</c> are required and every other key must be a table.
    /// </summary>
    internal static DecisionConfig From(TomlReader reader)
    {
        string[] named = ["order", "candidates", "threshold"];
        var engines = new SortedDictionary<string, EngineEntry>(StringComparer.Ordinal);
        foreach (var id in reader.KeysExcept(named))
        {
            engines[id] = EngineEntry.From(reader.Sub(id));
        }

        var config = new DecisionConfig
        {
            raw = reader.Source,
            Order = reader.Strings("order") ?? [],
            Candidates = reader.UInt32("candidates", 0),
            Threshold = reader.Double("threshold", 0),
            Engines = engines,
        };
        foreach (var key in named)
        {
            reader.Require(key);
        }

        return config;
    }

    internal TomlTable ToTable()
    {
        foreach (var stale in raw.Where(p => p.Value is TomlTable && !Engines.ContainsKey(p.Key)).Select(p => p.Key).ToList())
        {
            raw.Remove(stale);
        }

        raw["order"] = TomlWrite.Strings(Order);
        raw["candidates"] = (long)Candidates;
        raw["threshold"] = Threshold;
        foreach (var (id, engine) in Engines)
        {
            raw[id] = engine.ToTable();
        }

        return raw;
    }

    private static SortedDictionary<string, EngineEntry> DefaultEngines() => new(StringComparer.Ordinal)
    {
        ["laya"] = new EngineEntry { BaseUrl = "http://localhost:8000" },
        ["kev"] = new EngineEntry { BaseUrl = string.Empty },
        ["custom"] = new EngineEntry { BaseUrl = string.Empty },
        ["llm"] = new EngineEntry(),
        ["jev"] = new EngineEntry { BaseUrl = "https://api.typesafe.ai", KeyHost = "api.typesafe.ai", TimeoutMs = 4000 },
    };
}
