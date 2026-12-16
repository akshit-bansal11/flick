using System.Buffers.Binary;
using System.Globalization;
using Tomlyn.Model;

namespace Flick;

/// <summary>
/// Capture files (<c>crates/snip/src/files.rs</c>, <c>encode.rs</c> and the Windows <c>snip_files</c> commands): the image formats Linux
/// writes, unique names that never overwrite, and the capture-folder rules. Paths are POSIX and compared case-sensitively.
/// </summary>
internal static class SnipFiles
{
    /// <summary>Name stems tried per second: the bare stem, then <c>-1</c> to <c>-99</c>.</summary>
    public const int MaxTries = 100;

    /// <summary>What Settings says about a capture folder inside the app's install folder.</summary>
    public const string InsideInstall = "This folder is inside the app's install folder. Uninstalling deletes it with your captures.";

    /// <summary>
    /// The image formats Linux writes with no new library: PNG (<see cref="SnipPng"/>) and 24-bit BMP (<see cref="SnipBmp"/>). Avalonia's
    /// own encoder writes PNG only, so JPEG and WebP are not offered (owner answer, 2026-12-15).
    /// </summary>
    public static IReadOnlyList<string> Formats { get; } = ["png", "bmp"];

    /// <summary>The format a screenshot is written in: <paramref name="stored"/> when Linux writes it, else PNG.</summary>
    public static string Writable(string stored) => Formats.Contains(stored) ? stored : Formats[0];

    /// <summary>The file extension of a <c>shot_format</c> or <c>record_format</c> value (<c>mp4-hevc</c> is still an <c>mp4</c> file).</summary>
    public static string Extension(string format) => format == "mp4-hevc" ? "mp4" : format;

    /// <summary><paramref name="rgba"/> encoded as <paramref name="format"/> (one of <see cref="Formats"/>; anything else is PNG).</summary>
    public static byte[] Encode(string format, ReadOnlySpan<byte> rgba, int width, int height) =>
        format == "bmp" ? SnipBmp.Encode(rgba, width, height) : SnipPng.Encode(rgba, width, height);

    /// <summary><c>YYYYMMDD-HHMMSS</c> of <paramref name="at"/>.</summary>
    public static string Stamp(DateTime at) => at.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Creates <c>dir/stem.ext</c>, or <c>dir/stem-1.ext</c> to <c>dir/stem-99.ext</c> when taken, and returns the path with the open
    /// file. Never overwrites (<see cref="FileMode.CreateNew"/>). All 100 taken throws <see cref="IOException"/>.
    /// </summary>
    public static (string Path, FileStream File) UniqueFile(string dir, string stem, string ext)
    {
        for (var i = 0; i < MaxTries; i++)
        {
            var path = Path.Combine(dir, i == 0 ? stem + "." + ext : string.Create(CultureInfo.InvariantCulture, $"{stem}-{i}.{ext}"));
            try
            {
                return (path, new FileStream(path, FileMode.CreateNew, FileAccess.Write));
            }
            catch (IOException) when (File.Exists(path) || Directory.Exists(path))
            {
                // Taken: try the next name.
            }
        }

        throw new IOException("too many captures saved this second");
    }

    /// <summary>
    /// True when <paramref name="folder"/> is <paramref name="other"/> or inside it, with <c>.</c> and <c>..</c> resolved. Case-sensitive,
    /// as Linux file systems are.
    /// </summary>
    // ponytail: links are not followed and a case-insensitive mount is compared case-sensitively; resolve both when that matters.
    public static bool IsInside(string folder, string other)
    {
        if (other.Trim().Length == 0 || folder.Trim().Length == 0)
        {
            return false;
        }

        var (inner, outer) = (Parts(folder), Parts(other));
        return inner.Length >= outer.Length && inner.AsSpan(0, outer.Length).SequenceEqual(outer);
    }

    /// <summary>The default capture folder: <paramref name="pictures"/>/<c>&lt;App&gt;</c>.</summary>
    public static string DefaultDir(string pictures) => Path.Combine(pictures, Brand.DisplayName);

    /// <summary>The capture folder: <paramref name="folder"/> (the <c>folder</c> option), or <see cref="DefaultDir"/> when it is blank.</summary>
    public static string Resolve(string folder, string pictures) => folder.Trim().Length == 0 ? DefaultDir(pictures) : folder.Trim();

    /// <summary>
    /// Checks a <c>folder</c> option before it is saved: empty (the default) or an absolute folder that exists or can be created (it is
    /// created). Returns why it cannot be used, or null.
    /// </summary>
    public static string? Check(string folder)
    {
        var trimmed = folder.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            return "Pick a full folder path, for example /home/you/Pictures/Captures.";
        }

        try
        {
            Directory.CreateDirectory(trimmed);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "Could not use " + trimmed + " as the capture folder: " + e.Message;
        }
    }

    /// <summary>Stores <paramref name="folder"/> as <c>[features.snip] folder</c>, keeping the table's other keys.</summary>
    public static void SetFolder(AppConfig config, string folder)
    {
        var table = config.Features.TryGetValue("snip", out var existing) ? existing : new TomlTable();
        table["folder"] = folder.Trim();
        config.Features["snip"] = table;
    }

    private static string[] Parts(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }

        return [.. parts];
    }
}

/// <summary>A 24-bit, bottom-up BMP writer (BITMAPINFOHEADER), the second format Linux saves without a library.</summary>
internal static class SnipBmp
{
    private const int HeaderSize = 54;

    /// <summary>Encodes <paramref name="rgba"/> (4 bytes a pixel) as a 24-bit BMP; alpha is dropped.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        var stride = ((width * 3) + 3) & ~3;
        var size = HeaderSize + (stride * height);
        var bmp = new byte[size];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), size);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34), stride * height);

        // 2835 pixels a metre is 72 dpi, what most writers put here.
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(38), 2835);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(42), 2835);
        for (var y = 0; y < height; y++)
        {
            // Rows are stored bottom to top, each pixel blue, green, red.
            var row = bmp.AsSpan(HeaderSize + ((height - 1 - y) * stride), width * 3);
            var source = rgba.Slice(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                row[x * 3] = source[(x * 4) + 2];
                row[(x * 3) + 1] = source[(x * 4) + 1];
                row[(x * 3) + 2] = source[x * 4];
            }
        }

        return bmp;
    }
}
