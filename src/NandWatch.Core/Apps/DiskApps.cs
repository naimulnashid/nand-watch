using NandWatch.Core.Naming;

namespace NandWatch.Core.Apps;

/// <summary>
/// Which app a program that works on disks, and hardly on a network, belongs
/// to: build tools, shell commands, Windows' own parts. Data Usage never meets
/// most of them, so <see cref="AppNames"/> has no rule for them. A group's
/// programs are still listed one by one on its page.
/// </summary>
public static class DiskApps
{
    /// <param name="Key">The app's key; Data Usage's where it has that app, so the two stay one.</param>
    /// <param name="Files">Its programs, without .exe.</param>
    private sealed record Group(string Key, string Name, string Files);

    private static readonly Group Dotnet = new("dotnet.exe", ".NET", "vbcscompiler csc cvtres msbuild crossgen2 xamlcompiler testhost");
    private static readonly Group GitBash = new("git-bash", "Git Bash",
        "bash sh grep sed awk gawk find xargs rm cp mv ls cat cut tr wc head tail sort uniq diff date env echo seq sleep dirname basename mkdir rmdir touch tee uname cygpath sha256sum md5sum ps tar gzip less");
    private static readonly Group Asus = new("asus", "ASUS", "acpowernotification get-appxversion rogliveservice");
    private static readonly Group PowerToys = new("powertoys.exe", "PowerToys", "microsoft.cmdpal.ext.powertoys");
    private static readonly Group GlideX = new("appx:b9eced6f.glidex", "GlideX", "");
    private static readonly Group Emulator = new("android-emulator", "Android Emulator", "emulator");

    private static readonly Group[] Groups =
    [
        Dotnet, GitBash, Asus, PowerToys, GlideX, Emulator,
        new("nandwatch.exe", "NAND Watch", "nandwatch nandwatchcli nandwatchcollector nandwatchrstreader nandwatchapptracer"),
        new("git", "Git", "git git-remote-https git-credential-manager git-lfs"),
        new("android.exe", "Android SDK Tools", "android adb aapt2"),
        new("windows-sdk", "Windows SDK", "makepri makeappx signtool mt"),
        new("ffmpeg.exe", "FFmpeg", "ffmpeg ffprobe"),
        new("powershell", "PowerShell", "pwsh"),
        new("python", "Python", "conda"),
        new("edge", "Microsoft Edge", "pwahelper identity_helper"),
        new("windows-defender", "Windows Defender", "mpdefendercoreservice"),
        new("windows-update", "System and Windows Update", "usoclient"),
        new("xbox", "Xbox", "xboxservice gameinputredistservice"),
        new("appx:dolbylaboratories.dolbyaccess", "Dolby Access", "dax3api"),
        new("appx:microsoft.desktopappinstaller", "App Installer", "windowspackagemanagerserver"),
        new("appx:microsoftwindows.client.webexperience", "Windows Widgets", "widgetservice"),
        new("svc:wslservice", "WSL Service", "wslservice"),
        new("svc:winmgmt", "Windows Management Instrumentation", "wmiprvse wmiapsrv unsecapp"),
        new("svc:microsoft.windows.startmenuexperiencehost", "Start Menu", "startmenuexperiencehost"),
        new("svc:microsoft.windows.shellexperiencehost", "Windows Shell", "shellexperiencehost shellhost textinputhost sihost ctfmon appactions"),
        new("windows-system", "Windows System",
            "services csrss dwm conhost fontdrvhost aggregatorhost audiodg sppsvc spoolsv vmcompute comppkgsrv sdbinst wsqmcons wscript cscript tasklist taskkill tzutil netstat"),
        // One program each, whose file name says little.
        new("wudfhost.exe", "Windows Driver Host", "wudfhost"),
        new("rtkauduservice64.exe", "Realtek Audio", "rtkauduservice64"),
        new("ipf_helper.exe", "Intel Platform Framework", "ipf_helper"),
        new("esbuild.exe", "esbuild", "esbuild"),
    ];

    private static readonly Dictionary<string, Group> ByFile = Groups
        .SelectMany(g => g.Files.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f => (File: f + ".exe", Group: g)))
        .ToDictionary(x => x.File, x => x.Group, StringComparer.OrdinalIgnoreCase);

    /// <summary>Services as Windows' own Services window calls them, by service name.</summary>
    private static readonly Dictionary<string, string> Services = new(StringComparer.OrdinalIgnoreCase)
    {
        ["inventorysvc"] = "Inventory and Compatibility Appraisal",
        ["eventlog"] = "Windows Event Log",
        ["dps"] = "Diagnostic Policy Service",
        ["sysmain"] = "SysMain (app preloading)",
        ["schedule"] = "Task Scheduler",
        ["staterepository"] = "State Repository Service",
        ["netsetupsvc"] = "Network Setup Service",
        ["winmgmt"] = "Windows Management Instrumentation",
        ["clipsvc"] = "Client License Service",
        ["pcasvc"] = "Program Compatibility Assistant",
        ["bdesvc"] = "BitLocker Drive Encryption",
        ["fontcache"] = "Windows Font Cache",
        ["wuqisvc"] = "Microsoft Usage and Quality Insights",
        ["wdisystemhost"] = "Diagnostic System Host",
        ["wfdsconmgrsvc"] = "Wi-Fi Direct Connection Manager",
        ["nsi"] = "Network Store Interface",
        ["dssvc"] = "Data Sharing Service",
        ["iphlpsvc"] = "IP Helper",
        ["deviceassociationservice"] = "Device Association Service",
        ["lsm"] = "Local Session Manager",
        ["whesvc"] = "Windows Health and Optimized Experiences",
        ["usermanager"] = "User Manager",
        ["shellhwdetection"] = "Shell Hardware Detection",
        ["audioendpointbuilder"] = "Windows Audio Endpoint Builder",
        ["wlansvc"] = "WLAN AutoConfig",
        ["textinputmanagementservice"] = "Text Input Management",
        ["qwave"] = "Quality Windows Audio Video Experience",
        ["displayenhancementservice"] = "Display Enhancement Service",
        ["cbdhsvc"] = "Clipboard User Service",
        ["udkusersvc"] = "Udk User Service",
    };

    /// <summary>Whose logo an app wears when it has no file of its own, over <see cref="AppIcons.Aliases"/>.</summary>
    private static readonly Dictionary<string, string> Logos = Services.Values
        .Concat(["Windows System", "Windows SDK", "Windows Driver Host", "Runtime Broker", "Background Task Host", "Service Host", "Robocopy", "COM Surrogate"])
        .Distinct().Select(n => (Name: n, Logo: "Windows"))
        .Concat([("Git Bash", "Git"), ("Internet Speed Meter", "Speed Meter"), ("WSL Service", "WSL")])
        .ToDictionary(x => x.Item1, x => x.Item2);

    /// <summary>The service by its own name; null when Data Usage's rules have it, or nobody does.</summary>
    public static string? ServiceName(string key) =>
        key.StartsWith("svc:", StringComparison.Ordinal) ? Services.GetValueOrDefault(key[4..]) : null;

    /// <summary>The app a program is part of, as (key, name); null when it is an app of its own.</summary>
    /// <param name="path">Its whole path, or the bare file name when that is all the trace had.</param>
    public static (string Key, string Name)? Of(string path)
    {
        var file = path[(path.LastIndexOf('\\') + 1)..];
        bool In(string folder) => path.Contains(folder, StringComparison.OrdinalIgnoreCase);
        bool Starts(string with) => file.StartsWith(with, StringComparison.OrdinalIgnoreCase);

        // Windows has a find, a sort, a tar and a timeout of its own.
        var group = In(@"\Windows\") && GitBash.Files.Split(' ').Contains(AppIdentity.Bare(file), StringComparer.OrdinalIgnoreCase) ? null
            : In(@"\Git\usr\bin\") ? GitBash
            : ByFile.GetValueOrDefault(file)
            ?? (file.EndsWith(".Tests.exe", StringComparison.OrdinalIgnoreCase) ? Dotnet
            : Starts("asus") || Starts("armoury") ? Asus
            : Starts("powertoys.") ? PowerToys
            : Starts("glidex") ? GlideX
            : In(@"\Sdk\emulator\") ? Emulator
            : null);
        return group is null ? null : (group.Key, group.Name);
    }

    /// <summary>Every app's logo by the name shown: a file of its own, else the ones above. One renamed keeps its first name's.</summary>
    public static Dictionary<string, AppIcon> LogoMap(string? folder, IReadOnlyCollection<(string Name, string Base)> apps)
    {
        var map = AppIcons.Map(folder, apps);
        foreach (var (name, of) in Logos)
            if (map.TryGetValue(of, out var icon)) map.TryAdd(name, icon);
        foreach (var (name, first) in apps)
            if (map.TryGetValue(first, out var icon)) map.TryAdd(name, icon);
        return map;
    }
}
