namespace Flick;

/// <summary>A Snip function (<c>SnipFn</c> of <c>crates/features/src/snip.rs</c>): what happens once the area is chosen.</summary>
internal enum SnipFn
{
    /// <summary>Read the text and copy it.</summary>
    Text,

    /// <summary>Copy the image and save it to the capture folder.</summary>
    Shot,

    /// <summary>Copy a pixel's colour.</summary>
    Colour,

    /// <summary>Record the screen to the capture folder until stopped.</summary>
    Record,

    /// <summary>Read the text and send it with a prompt to the Snip text model.</summary>
    AiText,

    /// <summary>Send the image with a prompt to the Snip image model.</summary>
    AiShot,

    /// <summary>Record the screen, then send the finished file with a prompt to the Snip video model.</summary>
    AiVideo,
}

/// <summary>Which part of the screen a screenshot starts with (<c>Area</c> of <c>snip.rs</c>).</summary>
internal enum SnipArea
{
    /// <summary>A dragged rectangle.</summary>
    Rectangle,

    /// <summary>The window under the pointer.</summary>
    Window,

    /// <summary>The whole monitor under the pointer, at once and without the overlay.</summary>
    Screen,
}

/// <summary>Names and order of <see cref="SnipFn"/> and <see cref="SnipArea"/>, as on Windows.</summary>
internal static class SnipFns
{
    /// <summary>Every function in row order.</summary>
    public static IReadOnlyList<SnipFn> All { get; } = [SnipFn.Text, SnipFn.Shot, SnipFn.Colour, SnipFn.Record, SnipFn.AiText, SnipFn.AiShot, SnipFn.AiVideo];

    /// <summary>The function's id: the prefix of its option keys, its row's id and its <c>flick --snip</c> argument.</summary>
    public static string Id(this SnipFn fn) => fn switch
    {
        SnipFn.Text => "text",
        SnipFn.Shot => "shot",
        SnipFn.Colour => "colour",
        SnipFn.Record => "record",
        SnipFn.AiText => "ai_text",
        SnipFn.AiShot => "ai_shot",
        _ => "ai_video",
    };

    /// <summary>The function with this id, or null.</summary>
    public static SnipFn? FromId(string id)
    {
        foreach (var fn in All)
        {
            if (fn.Id() == id)
            {
                return fn;
            }
        }

        return null;
    }

    /// <summary>Name of the function in Settings, on the overlay and in clash messages.</summary>
    public static string Label(this SnipFn fn) => fn switch
    {
        SnipFn.Text => "Copy text",
        SnipFn.Shot => "Screenshot",
        SnipFn.Colour => "Copy colour",
        SnipFn.Record => "Record",
        SnipFn.AiText => "Text to AI",
        SnipFn.AiShot => "Screenshot to AI",
        _ => "Recording to AI",
    };

    /// <summary>True for the functions that send to an AI provider; they are off until switched on.</summary>
    public static bool IsAi(this SnipFn fn) => fn is SnipFn.AiText or SnipFn.AiShot or SnipFn.AiVideo;

    /// <summary>The prompt an AI function sends when its own is empty (<c>default_prompt</c>); <c>{language}</c> is the target language. Empty for the others.</summary>
    public static string DefaultPrompt(this SnipFn fn) => fn switch
    {
        SnipFn.AiText => "Translate the following text into {language}. Reply with only the translation.",
        SnipFn.AiShot => "Translate the text in this image into {language}. Reply with only the translation.",
        SnipFn.AiVideo => "Describe this video.",
        _ => string.Empty,
    };

    /// <summary>The area's option value.</summary>
    public static string Id(this SnipArea area) => area switch
    {
        SnipArea.Window => "window",
        SnipArea.Screen => "screen",
        _ => "rectangle",
    };

    /// <summary>The area named <paramref name="id"/> (exact, lower case), or null.</summary>
    public static SnipArea? AreaFromId(string id) => id switch
    {
        "rectangle" => SnipArea.Rectangle,
        "window" => SnipArea.Window,
        "screen" => SnipArea.Screen,
        _ => null,
    };
}
