namespace Flick;

/// <summary>Small text helpers shared by the features that split typed text into a keyword and the rest.</summary>
internal static class Words
{
    /// <summary>The index of the first Unicode white-space character, or -1.</summary>
    public static int FirstWhiteSpace(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
