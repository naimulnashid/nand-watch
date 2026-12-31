namespace NandWatch.Core.Naming;

/// <summary>A logo file, and whether it needs a light plate behind it.</summary>
public sealed record AppIcon(string Path, bool Plate);

/// <summary>
/// App logos: files dropped into the data folder's <c>logos\</c>, matched to
/// display names by file name, ignoring case. <c>Bitwarden.svg</c> finds
/// "Bitwarden" and <c>Nvidia.png</c> finds "NVIDIA" with no code change. An app
/// with no file shows its colour swatch - the normal case, not a gap.
/// </summary>
/// <remarks>
/// <para><see cref="Aliases"/> exists only for names that CANNOT match a file:
/// members ("Claude Code" to the Claude mark), shared marks (two dozen Windows
/// components to <c>Windows.svg</c>), and files named differently from the app.</para>
/// <para><b>Which logos need a light plate cannot be guessed, only
/// measured</b>, and the MARK is measured, not the file: a sparse glyph by its
/// mean luma, a full-bleed tile by whether it carries a light glyph of its own.
/// ASUS (a pure-black wordmark) is plated; Ollama looks as if it should be and
/// must not be (its file is the off-white variant). Cursor and OpenCode were
/// plated until 2026-10-29, when their files were tiles with their own ground
/// (Cursor near-black under a light cube, OpenCode a #F1ECEC frame), and the
/// plate only boxed them in white.</para>
/// </remarks>
public static class AppIcons
{
    public static readonly HashSet<string> Renderable = new(StringComparer.OrdinalIgnoreCase)
    {
        // No SVG: Windows draws only part of the format, and Data Usage's renderer adds 15 MB.
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico",
    };

    public static readonly HashSet<string> PlateStems = new(StringComparer.OrdinalIgnoreCase) { "asus" };

    /// <summary>Display name to file stem.</summary>
    public static readonly Dictionary<string, string> Aliases = new()
    {
        ["ChatGPT"] = "ChatGPT Green",
        [".NET"] = "dotnet",
        ["Google Chrome"] = "Chrome",
        ["Chrome Headless"] = "Chrome",
        ["Microsoft Office"] = "Office",
        ["Microsoft Teams"] = "Teams",
        ["Google Updater"] = "Google",
        ["Android Emulator"] = "Android Studio",
        ["Android SDK Tools"] = "Android Studio",
        ["Android CLI"] = "Android Studio",
        ["Android Debug Bridge"] = "Android Studio",
        ["Git CLI"] = "Git",
        ["Git LFS"] = "Git",
        ["pip"] = "Python",
        ["Python Manager"] = "Python",
        ["Python 3.14"] = "Python",
        ["WSL Host"] = "WSL",
        ["WSL Service"] = "WSL",
        ["C# Language Server"] = "dotnet",
        ["VS Code Extension Signing"] = "VS Code",
        ["Insta360 Exporter"] = "Insta360 Studio",
        ["Insta360 Thumbnails"] = "Insta360 Studio",
        ["Quick Look"] = "Insta360 Studio",
        ["Supabase CLI"] = "Supabase",
        ["Command Prompt"] = "Windows Terminal",
        ["Console Host"] = "Windows Terminal",
        ["ASUS App Version Check"] = "ASUS",
        ["ASUS Framework"] = "ASUS",
        ["ASUS OSD"] = "ASUS",
        ["ASUS Survey"] = "ASUS",
        ["ASUS System Analysis"] = "ASUS",
        ["Armoury Crate Helper"] = "ASUS",
        ["Armoury Crate Socket Server"] = "ASUS",
        ["Office Link Handler"] = "Office",
        ["Office Capture"] = "Office",
        ["Office Licensing"] = "Office",
        ["Outlook (classic)"] = "Office",
        ["Push to Install"] = "Microsoft Store",
        ["GitHub Copilot CLI"] = "GitHub",
        ["GitHub Copilot Runtime"] = "GitHub",

        // Windows components share one mark
        ["System and Windows Update"] = "Windows",
        ["Windows Notifications"] = "Windows",
        ["App Host Verifier"] = "Windows",
        ["AppID Certificate Check"] = "Windows",
        ["Application Information"] = "Windows",
        ["AppX Deployment Service"] = "Windows",
        ["BitLocker Device Encryption"] = "Windows",
        ["Capability Access Manager"] = "Windows",
        ["Cloud Experience Host Broker"] = "Windows",
        ["COM Surrogate"] = "Windows",
        ["Device Association Host"] = "Windows",
        ["Device Setup Manager"] = "Windows",
        ["DHCP Client"] = "Windows",
        ["DNS Client"] = "Windows",
        ["DXGI Adapter Cache"] = "Windows",
        ["File Picker"] = "Windows",
        ["Function Discovery Host"] = "Windows",
        ["Function Discovery Publication"] = "Windows",
        ["Geolocation Service"] = "Windows",
        ["IPv6 Control Message"] = "Windows",
        ["Language Experience Service"] = "Windows",
        ["Local Security Authority"] = "Windows",
        ["Lock Screen"] = "Windows",
        ["Malicious Software Removal Tool"] = "Windows",
        ["Network List Service"] = "Windows",
        ["nslookup"] = "Windows",
        ["Open With"] = "Windows",
        ["SMB"] = "Windows",
        ["SSDP Discovery"] = "Windows",
        ["System"] = "Windows",
        ["UC Configuration Task"] = "Windows",
        ["Web Account Manager"] = "Windows",
        ["Windows Hello Face Uninstaller"] = "Windows",
        ["Windows Host Process"] = "Windows",
        ["Windows Insider Service"] = "Windows",
        ["Windows Installer"] = "Windows",
        ["Windows License Manager"] = "Windows",
        ["Windows Setup"] = "Windows",
        ["Windows Time"] = "Windows",
        ["Windows Update Client"] = "Windows",
        ["Windows Update Interaction"] = "Windows",
        ["Update Medic Agent"] = "Windows",
        ["Windows Search"] = "Windows",
        ["Windows Widgets"] = "Windows",
        ["File Explorer"] = "Windows",
        ["Windows Error Reporting"] = "Windows",
        ["Windows Telemetry"] = "Windows",
        ["Windows Task Host"] = "Windows",
        ["Connected Devices"] = "Windows",
        ["Windows Settings"] = "Windows",
        ["Start Menu"] = "Windows",
        ["Windows Shell"] = "Windows",
        ["Content Delivery Manager"] = "Windows",
        ["Cloud Experience Host"] = "Windows",
        ["Work or School Account"] = "Windows",
        ["Microsoft Account Sign-in"] = "Windows",
        ["Cryptographic Services"] = "Windows",
        ["Connected User Experiences"] = "Windows",
        ["App Installer"] = "Microsoft Store",
        ["Microsoft Store Install Service"] = "Microsoft Store",
        ["Windows SmartScreen"] = "Windows Defender",
        ["Web Threat Defense"] = "Windows Defender",
        ["Microsoft Defender Command Line"] = "Windows Defender",

        // Members, so the Merged apps card is illustrated too
        ["Claude Code"] = "Claude",
        ["Claude Desktop"] = "Claude",
        ["Claude Installer"] = "Claude",
        ["Codex"] = "ChatGPT Green",
        ["Codex Sandbox"] = "ChatGPT Green",
        ["Ollama Desktop"] = "Ollama",
        ["Microsoft Edge WebView2"] = "Microsoft Edge",
        ["Edge Updater"] = "Microsoft Edge",
        ["Brave Updater"] = "Brave",
        ["Bitwarden Installer"] = "Bitwarden",
        ["Bitwarden Setup"] = "Bitwarden",
        ["Android Emulator (QEMU)"] = "Android Studio",
        ["Antigravity IDE"] = "Antigravity",
        ["Antigravity Language Server"] = "Antigravity",
        ["GitHub CLI"] = "GitHub",
        ["GitHub Desktop"] = "GitHub",
        ["GitHub Desktop Updater"] = "GitHub",
        ["GitHub Copilot"] = "GitHub",
        ["Windows PowerShell"] = "Powershell",
        ["PowerShell 7"] = "Powershell",
        ["NVIDIA App"] = "Nvidia",
        ["NVIDIA Container"] = "Nvidia",
        ["NVIDIA Overlay"] = "Nvidia",
        ["NVIDIA Display Container"] = "Nvidia",
        ["NVIDIA DLSS Update"] = "Nvidia",
        ["NVIDIA Installer"] = "Nvidia",
        ["OneDrive Sync"] = "OneDrive",
        ["OneDrive Launcher"] = "OneDrive",
        ["OneDrive Updater"] = "OneDrive",
        ["OneDrive Co-authoring"] = "OneDrive",
        ["Word"] = "Office",
        ["Excel"] = "Office",
        ["PowerPoint"] = "Office",
        ["OneNote"] = "Office",
        ["Office Helper"] = "Office",
        ["Office Hub"] = "Office",
        ["Office Actions"] = "Office",
        ["Office Notifications"] = "Office",
        ["Office Click-to-Run"] = "Office",
        ["ASUS Software Manager"] = "ASUS",
        ["ASUS Software Manager Agent"] = "ASUS",
        ["ASUS Update"] = "ASUS",
        ["ASUS Verify"] = "ASUS",
        ["MyASUS"] = "ASUS",
        ["Armoury Crate"] = "ASUS",
        ["ASUS App Service"] = "ASUS",
        ["ROG Live Service"] = "ASUS",
        ["Delivery Optimisation"] = "Windows",
        ["Background Transfer (BITS)"] = "Windows",
        ["Windows Update"] = "Windows",
        ["Update Orchestrator"] = "Windows",
        ["Update Medic"] = "Windows",
        ["Windows Update Orchestrator"] = "Windows",
        ["Windows Server-Initiated Healing"] = "Windows",
        ["Microsoft Defender Antivirus"] = "Windows Defender",
        ["Microsoft Defender Core"] = "Windows Defender",
        ["Windows Push Notifications"] = "Windows",
        ["Windows Push Notifications (user)"] = "Windows",
        ["Connected Devices Platform"] = "Windows",
        ["Connected Devices Platform (user)"] = "Windows",
        ["Gaming Services"] = "Xbox",
        ["Xbox Game Bar"] = "Xbox",
        ["Xbox Live Auth"] = "Xbox",
    };

    /// <summary>
    /// Every name that resolves to a logo, keyed case-insensitively. File stems
    /// first (any file is reachable by its own name), then aliases (an app's own
    /// file wins over a shared mark, or setting a logo would change nothing), then renames: a renamed app with
    /// no file of its own keeps its original's logo, and a file named for the
    /// new name still wins.
    /// </summary>
    public static Dictionary<string, AppIcon> Map(string? folder, IEnumerable<(string Name, string Base)>? renamed = null)
    {
        var map = new Dictionary<string, AppIcon>(ByKey);
        if (folder is null || !Directory.Exists(folder)) return map;

        var byStem = new Dictionary<string, AppIcon>(ByKey);
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            if (!Renderable.Contains(Path.GetExtension(file))) continue;
            var stem = Path.GetFileNameWithoutExtension(file);
            byStem[stem] = new AppIcon(file, PlateStems.Contains(stem));
        }

        foreach (var (stem, icon) in byStem) map[stem] = icon;
        foreach (var (name, stem) in Aliases)
            if (byStem.TryGetValue(stem, out var icon)) map.TryAdd(name, icon);
        // A logo set before 0.12.0 is named for the raw file ("ssh.exe").
        foreach (var (stem, icon) in byStem)
            if (NameOfExe(stem) is { } name) map.TryAdd(name, icon);
        foreach (var (name, @base) in renamed ?? [])
        {
            if (OwnerOf(@base) is { } owner && map.TryGetValue(owner, out var icon)) map.TryAdd(@base, icon);
            if (Key(name) != Key(@base) && !map.ContainsKey(name) && map.TryGetValue(@base, out var from))
                map[name] = from;
        }
        return map;
    }

    /// <summary>
    /// The app a helper belongs to, by name: "qBittorrent Setup" and "GlideX
    /// Service" wear their app's logo when they have none of their own.
    /// </summary>
    internal static string? OwnerOf(string name)
    {
        foreach (var part in new[] { " Setup", " Updater", " Uninstaller", " Service", " Host", " Tests" })
            if (name.Length > part.Length && name.EndsWith(part, StringComparison.Ordinal)) return name[..^part.Length];
        return null;
    }

    /// <summary>Lowercase, no spaces, dots, dashes or underscores: a logo survives a respelled name.</summary>
    public static string Key(string name) => new string(name.Where(c => !char.IsWhiteSpace(c) && c is not ('.' or '-' or '_')).ToArray()).ToLowerInvariant();

    private static readonly IEqualityComparer<string> ByKey = EqualityComparer<string>.Create((a, b) => Key(a ?? "") == Key(b ?? ""), s => Key(s).GetHashCode());

    private static string? NameOfExe(string stem) =>
        stem.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? AppNames.Resolve(@"\" + stem, "path").DisplayName : null;

    /// <summary>Whether a logo file is this app's own, by its name or by its raw file name.</summary>
    public static bool IsNamedFor(string file, string displayName)
    {
        if (!Renderable.Contains(Path.GetExtension(file))) return false;
        var stem = Path.GetFileNameWithoutExtension(file);
        return Key(stem) == Key(FileStemFor(displayName))
            || (NameOfExe(stem) is { } name && Key(name) == Key(displayName));
    }

    /// <summary>A file name for a logo set from the app: the display name, made safe.</summary>
    public static string FileStemFor(string displayName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = displayName.Select(c => invalid.Contains(c) ? ' ' : c).ToArray();
        return new string(chars).Trim().TrimEnd('.');
    }
}
