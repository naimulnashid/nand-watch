using System.Diagnostics;

namespace NandWatch.Core.Naming;

/// <summary>How a program spells itself.</summary>
/// <param name="File">Its file name with its real capitals.</param>
/// <param name="Product">Its product name, when that is the file name written properly ("Data Usage" for <c>datausage.exe</c>); else null.</param>
public sealed record Spelling(string File, string? Product);

/// <summary>
/// What a program's own file calls it, looked at once, when the program is
/// first seen: the file is often gone by its next update.
/// </summary>
/// <remarks>
/// Only a product name with the SAME LETTERS as the file name is used. Others
/// name a suite or a sentence ("Microsoft Windows Operating System"), not the program.
/// </remarks>
public static class Spellings
{
    internal static Spelling? Look(string path)
    {
        try
        {
            // The directory listing has the real capitals; the path asked for does not.
            var file = new DirectoryInfo(Path.GetDirectoryName(path)!).EnumerateFiles(Path.GetFileName(path)).FirstOrDefault()?.Name;
            if (file is null) return null;
            var v = FileVersionInfo.GetVersionInfo(path);
            return new(file, ProductFor(file, v.ProductName, v.FileDescription));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The name written with the same letters as the file, one with word breaks first.</summary>
    internal static string? ProductFor(string file, params string?[] names)
    {
        var letters = FileNames.Letters(FileNames.Stem(file));
        return names
            .Select(n => (n ?? "").Replace("\u00ae", "").Replace("\u2122", "").Trim())
            .Where(n => n.Length is > 0 and <= 60 && letters.Length > 0 && FileNames.Letters(n) == letters
                && !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !n.Contains('.') && !n.Contains('_'))
            .OrderByDescending(n => n.Contains(' '))
            .FirstOrDefault();
    }
}
