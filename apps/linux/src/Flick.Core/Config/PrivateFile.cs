using System.Text;

namespace Flick;

/// <summary>Files and folders only the owner can read: 0600 and 0700, written by atomic replace.</summary>
internal static class PrivateFile
{
    /// <summary>The permissions of every file the app creates: its owner reads and writes.</summary>
    public const UnixFileMode FilePermissions = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>The permissions of every folder the app creates: its owner only.</summary>
    public const UnixFileMode FolderPermissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates <paramref name="folder"/> and its parents with <see cref="FolderPermissions"/>. Harmless when it exists.</summary>
    public static void EnsureFolder(string folder) => Directory.CreateDirectory(folder, FolderPermissions);

    /// <summary>
    /// Writes <paramref name="text"/> (UTF-8, no byte order mark) to <paramref name="path"/> so a crash leaves either the old file or the new
    /// one: the text goes to <c>&lt;path&gt;.tmp</c> (created 0600, flushed to disk), which then replaces the file by rename. The folder is created
    /// 0700 when missing. On failure the old file is untouched, the temporary file is removed, and the exception is thrown.
    /// </summary>
    public static void WriteAtomic(string path, string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
        {
            EnsureFolder(folder);
        }

        var temporary = path + ".tmp";
        try
        {
            File.Delete(temporary);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = FilePermissions,
            };
            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(Utf8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The write failure below is the one worth reporting.
            }

            throw;
        }
    }

    /// <summary>
    /// Creates an empty file at <paramref name="path"/> with <see cref="FilePermissions"/> unless one exists, so a library that creates files
    /// itself (SQLite) finds it already private. Creates the folder 0700.
    /// </summary>
    public static void EnsureFile(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
        {
            EnsureFolder(folder);
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.Write,
            Share = FileShare.ReadWrite,
            UnixCreateMode = FilePermissions,
        };
        using var stream = new FileStream(path, options);
    }
}
