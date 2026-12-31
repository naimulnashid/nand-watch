using System.Globalization;
using System.Text.RegularExpressions;

namespace NandWatch.Core.Naming;

/// <summary>
/// A file, folder or package name made to read like an app's name, for what
/// <see cref="AppNames"/> has no entry for: no <c>.exe</c>, version, platform
/// or random folder, and a capital first.
/// </summary>
/// <remarks>
/// <para>SRUM lowercases most paths, so <c>anydesk.exe</c> has lost the capital
/// that would break or join its words. <see cref="Spellings"/> reads them back
/// from the file while it is on the PC; a file already gone gets a capital per
/// word, unless it is listed here or in <see cref="AppNames"/>.</para>
/// <para><b>An installer is "X Setup", one per product</b>: its file name carries
/// the version, so each update used to add an app. It is a member of X only
/// where a family says so.</para>
/// </remarks>
internal static partial class FileNames
{
    /// <summary>Products by <see cref="Letters"/>, where a file or folder does not spell them.</summary>
    private static readonly Dictionary<string, string> Products = new()
    {
        ["bcuninstaller"] = "BCUninstaller",
        ["ciphervault"] = "Cipher Vault",
        ["datausage"] = "Data Usage",
        ["davinciresolve"] = "DaVinci Resolve",
        ["deepseekharness"] = "DeepSeek Harness",
        ["googlecloudsdk"] = "Google Cloud SDK",
        ["handbrake"] = "HandBrake",
        ["hwi64"] = "HWiNFO64",
        ["minimaxcode"] = "MiniMax Code",
        ["musicvault"] = "Music Vault",
        ["nandwatch"] = "NAND Watch",
        ["office"] = "Microsoft Office",
        ["onedrive"] = "OneDrive",
        ["opencodedesktop"] = "OpenCode",
        ["rogliveservice"] = "ROG Live Service",
        ["screentime"] = "Screen Time",
        ["speedmeter"] = "Internet Speed Meter",
        ["squirreltemp"] = "Squirrel",
        ["transcendelite"] = "Transcend Elite",
        ["usagecore"] = "AI Usage",
        ["whatsapp"] = "WhatsApp",
        ["windowsdesktopruntime"] = ".NET Desktop Runtime",
    };

    /// <summary>Folders that say nothing about whose program it is: the one above might.</summary>
    private static readonly HashSet<string> Structural = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "bin", "current", "install", "installer", "setup", "tools", "update", "updates", "x64", "x86", "win64", "win-x64",
    };

    /// <summary>Folders with everyone's programs in: nothing above them names one.</summary>
    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "temp", "tmp", "downloads", "desktop", "users", "program files", "program files (x86)", "programs", "appdata", "local", "roaming",
        "programdata", "windows", "system32", "syswow64", "device",
    };

    [GeneratedRegex(@"([a-z0-9])([A-Z])(?=[a-z])")]
    private static partial Regex WordBreak();

    // A name made up on the spot: a hash, a GUID, an unpacker's temp folder; or an NT volume.
    [GeneratedRegex(@"^(?=[a-z]*\d)[0-9a-f]{8,}$|^\{?[0-9a-f]{8}-[0-9a-f]{4}-|^7z[so][0-9a-f]{6,}$|\.tmp$|_\d{6,}$|^harddiskvolume\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex Random();

    // Where a file name stops being the product and starts being the build.
    [GeneratedRegex(@"^(v?\d+(\.\d+)+\w*|v\d+|\d{3,}|x64|x86|amd64|arm64|win32|win64|windows|win|stable|latest|(?=[a-z]*\d)[0-9a-f]{8,}|setup|install|installer)$", RegexOptions.IgnoreCase)]
    private static partial Regex BuildToken();

    [GeneratedRegex(@"[-_ ]+|\.(?!\d)")]
    private static partial Regex TokenBreak();

    [GeneratedRegex(@"(?<!un)(setup|installer)$", RegexOptions.IgnoreCase)]
    private static partial Regex GluedSetup();

    [GeneratedRegex(@"(\.core)?\.tests$", RegexOptions.IgnoreCase)]
    private static partial Regex TestRunner();

    /// <summary>Letters and digits only, lowercase: the same product however a file spells it.</summary>
    internal static string Letters(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    internal static string Stem(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;

    /// <summary>A product's name from a file or folder stem.</summary>
    public static string Product(string stem) => Listed(stem) ?? Humanise(stem);

    private static string? Listed(string stem) =>
        Products.GetValueOrDefault(Letters(stem)) ?? AppNames.KnownExe(stem.ToLowerInvariant() + ".exe");

    /// <summary>A program's own product name is left as written, unless it has no capital at all.</summary>
    private static string Capital(string name) => name.Any(char.IsUpper) ? name : Humanise(name);

    /// <summary>Word breaks, no underscores, dashes or dots, a capital first.</summary>
    private static string Humanise(string s)
    {
        var words = Regex.Replace(Regex.Replace(s, @"\.(?=\D)", " "), @"[-_ ]+", " ").Trim();
        // Only an all-lowercase name is given capitals: qBittorrent means its own.
        return words.Any(char.IsUpper)
            ? WordBreak().Replace(words, "$1 $2")
            : Regex.Replace(words, @"(?<!\S)\p{Ll}", m => m.Value.ToUpper(CultureInfo.InvariantCulture));
    }

    /// <summary>The nearest folder that names a product, or "" when none does.</summary>
    public static string OwnerFolder(string path)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 2; i >= 0; i--)
        {
            if (Shared.Contains(parts[i]) || Random().IsMatch(parts[i])) return "";
            if (!Structural.Contains(parts[i])) return parts[i];
        }
        return "";
    }

    /// <summary>What a generic basename (<c>update.exe</c>) does for the product whose folder it is in.</summary>
    public static string Generic(string file, string owner)
    {
        var role = Stem(file).ToLowerInvariant() switch
        {
            "setup" or "install" or "installer" => "Setup",
            "uninstall" => "Uninstaller",
            "update" => "Updater",
            var other => Humanise(other),
        };
        return owner.Length == 0 ? role : $"{Product(owner)} {role}";
    }

    /// <summary>
    /// The key and name of a program by its file name alone. The key is the
    /// lowercase basename, as it always was, except for an installer
    /// (<c>setup:product</c>) and a portable program with its version in its name.
    /// </summary>
    /// <remarks>
    /// A version alone is not proof of an installer, since a portable program
    /// carries one too: such a file is a Setup only for a product known to be
    /// installed, or in an updater's folder.
    /// </remarks>
    public static (string Key, string Name) Resolve(string path, string file, Spelling? spelling = null)
    {
        var stem = Stem(spelling?.File ?? file);
        var temp = stem.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
        if (temp) stem = stem[..^4];
        if (temp && stem.TrimStart('_').StartsWith("unins", StringComparison.OrdinalIgnoreCase)) return ("uninstaller.exe", "Uninstaller");
        if (TestRunner().IsMatch(stem)) return (file.ToLowerInvariant(), Product(TestRunner().Replace(stem, "")) + " Tests");

        var plain = (Key: file.ToLowerInvariant(), Name: Listed(stem) ?? (spelling?.Product is { } own ? Capital(own) : Humanise(stem)));
        var tokens = TokenBreak().Split(stem.Replace("x86_64", "x64", StringComparison.OrdinalIgnoreCase)).Where(t => t.Length > 0).ToList();
        var cut = tokens.FindIndex(t => BuildToken().IsMatch(t));
        // "Windows Something" is a name.
        if (cut == 0) cut = -1;
        var product = string.Join(" ", cut < 0 ? tokens : tokens.Take(cut));
        var bare = GluedSetup().Replace(product, "").Trim();
        var says = temp || bare != product || tokens.Skip(Math.Max(cut, 1)).Any(t => t.ToLowerInvariant() is "setup" or "install" or "installer");
        if (cut < 0 && !says) return plain;
        if (bare.Length == 0) return ("setup:", "Setup");

        var name = Product(bare);
        var known = Products.ContainsKey(Letters(bare)) || AppNames.KnownExe(bare.ToLowerInvariant() + ".exe") is not null;
        if (says || known || path.Contains(@"\pending\", StringComparison.OrdinalIgnoreCase)) return ($"setup:{Letters(name)}", name + " Setup");
        // A trailing platform word alone ("Foo Windows") is part of the name.
        return tokens.Skip(cut).Any(t => t.Any(char.IsDigit)) ? ($"{bare.ToLowerInvariant()}.exe", name) : plain;
    }
}
