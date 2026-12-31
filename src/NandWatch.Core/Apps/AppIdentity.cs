using NandWatch.Core.Naming;

namespace NandWatch.Core.Apps;

/// <summary>
/// The app a person knows, from what the app tracer called it. The rules are
/// Data Usage Native's (<see cref="AppNames"/>, copied), so one app has one
/// name in both; what is here is what only a disk trace meets.
/// </summary>
public static class AppIdentity
{
    /// <summary>As NandWatch.AppTracer's Tally writes it: the file system, the registry, and what no program could be named for.</summary>
    public const string Windows = "sys:windows";

    private const string Exe = "exe:", Service = "svc:", StoreFolder = @"\WindowsApps\";

    /// <summary>Programs that work on disks far more than on a network, given to the app they are part of.</summary>
    private static readonly Dictionary<string, (string Raw, string Kind)> PartOf = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msmpeng.exe"] = ("windefend", "service"),
        ["nissrv.exe"] = ("windefend", "service"),
        ["searchindexer.exe"] = ("microsoftwindows.client.cbs", "appx"),
        ["searchhost.exe"] = ("microsoftwindows.client.cbs", "appx"),
        ["searchprotocolhost.exe"] = ("microsoftwindows.client.cbs", "appx"),
        ["searchfilterhost.exe"] = ("microsoftwindows.client.cbs", "appx"),
        ["tiworker.exe"] = ("wuauserv", "service"),
        ["trustedinstaller.exe"] = ("wuauserv", "service"),
    };

    /// <summary>Programs whose file name is not their app's, that Data Usage never meets.</summary>
    private static readonly Dictionary<string, string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["7z.exe"] = "7-Zip",
        ["7zg.exe"] = "7-Zip",
        ["7zfm.exe"] = "7-Zip",
    };

    /// <summary>The program's file, or null for a service, for Windows, and for one known only by its name.</summary>
    public static string? PathOf(string identity) =>
        identity.StartsWith(Exe, StringComparison.Ordinal) && identity.Contains('\\') ? identity[Exe.Length..] : null;

    public static ResolvedApp Resolve(string identity, string? product = null)
    {
        if (identity.StartsWith(Service, StringComparison.Ordinal)) return AppNames.Resolve(identity[Service.Length..], "service");
        if (!identity.StartsWith(Exe, StringComparison.Ordinal)) return new(Windows, "Windows", "system", Windows, "Windows");

        var path = identity[Exe.Length..];
        var file = path[(path.LastIndexOf('\\') + 1)..];
        if (PartOf.TryGetValue(file, out var part)) return AppNames.Resolve(part.Raw, part.Kind);

        if (Named.TryGetValue(file, out var name)) return new(name, name, "path", file.ToLowerInvariant(), name);

        // A Store app's folder is its package, version and all.
        var store = path.IndexOf(StoreFolder, StringComparison.OrdinalIgnoreCase);
        if (store >= 0) return AppNames.Resolve(path[(store + StoreFolder.Length)..].Split('\\')[0], "appx");

        // The naming rules are written for SRUM's lowercase paths; the capitals are given back by the spelling.
        var spelling = new Spelling(file, product);
        return AppNames.Resolve(path.Contains('\\') ? path.ToLowerInvariant() : @"\" + path.ToLowerInvariant(), "path",
            new Dictionary<string, Spelling> { [file.ToLowerInvariant()] = spelling });
    }
}
