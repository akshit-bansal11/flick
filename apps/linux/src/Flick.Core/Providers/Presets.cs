namespace Flick;

/// <summary>Where a preset runs.</summary>
internal enum ProviderGroup
{
    /// <summary>A server on this machine.</summary>
    Local,

    /// <summary>A free hosted gateway.</summary>
    FreeGateway,

    /// <summary>A vendor API the user brings a key for.</summary>
    OwnKey,
}

/// <summary>One built-in provider preset (<c>Preset</c> in <c>crates/providers/src/presets.rs</c>). None is enabled by default (ADR-006).</summary>
/// <param name="Id">Stable id, also the config table name.</param>
/// <param name="Title">Display title.</param>
/// <param name="Group">Group in the picker.</param>
/// <param name="Wire">Wire protocol.</param>
/// <param name="DefaultBaseUrl">Default base URL; empty for custom.</param>
/// <param name="KeyRequired">Whether a key is required.</param>
/// <param name="SupportsEffort">Whether an effort level may be sent.</param>
internal sealed record ProviderPreset(string Id, string Title, ProviderGroup Group, WireKind Wire, string DefaultBaseUrl, bool KeyRequired, bool SupportsEffort);

/// <summary>The preset table, pinned by <c>vectors/presets.txt</c>.</summary>
internal static class ProviderPresets
{
    /// <summary>All presets, in display and default fallback order.</summary>
    public static IReadOnlyList<ProviderPreset> All { get; } =
    [
        new("ollama", "Ollama", ProviderGroup.Local, WireKind.OpenAi, "http://localhost:11434/v1", false, false),
        new("lmstudio", "LM Studio", ProviderGroup.Local, WireKind.OpenAi, "http://localhost:1234/v1", false, false),
        new("llamacpp", "llama.cpp", ProviderGroup.Local, WireKind.OpenAi, "http://localhost:8080/v1", false, false),
        new("omniroute", "OmniRoute", ProviderGroup.FreeGateway, WireKind.OpenAi, "http://localhost:20128/v1", false, false),
        new("openrouter", "OpenRouter", ProviderGroup.FreeGateway, WireKind.OpenAi, "https://openrouter.ai/api/v1", true, false),
        new("anthropic", "Anthropic", ProviderGroup.OwnKey, WireKind.Anthropic, "https://api.anthropic.com", true, true),
        new("openai", "OpenAI", ProviderGroup.OwnKey, WireKind.OpenAi, "https://api.openai.com/v1", true, true),
        new("gemini", "Gemini", ProviderGroup.OwnKey, WireKind.OpenAi, "https://generativelanguage.googleapis.com/v1beta/openai", true, true),
        new("groq", "Groq", ProviderGroup.OwnKey, WireKind.OpenAi, "https://api.groq.com/openai/v1", true, true),
        new("custom", "Custom", ProviderGroup.OwnKey, WireKind.OpenAi, string.Empty, false, false),
    ];

    /// <summary>The preset <paramref name="id"/>, or null.</summary>
    public static ProviderPreset? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
