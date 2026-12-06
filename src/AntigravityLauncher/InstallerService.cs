using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace AntigravityLauncher;

internal static class InstallerService
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static readonly string PrismSource = Path.Combine(LocalAppData, "obsidian-prism");

    public static string ResolveSuiteRoot()
    {
        var exeDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        return File.Exists(Path.Combine(exeDir, "cn", "localization_engine.js")) ? exeDir : @"C:\AntigravitySuite";
    }

    public static string? FindAntigravityDir()
    {
        string[] candidates =
        [
            Path.Combine(LocalAppData, "Programs", "Antigravity"),
            Path.Combine(LocalAppData, "Programs", "antigravity"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Antigravity"),
        ];
        return candidates.FirstOrDefault(dir =>
            File.Exists(Path.Combine(dir, "Antigravity.exe")) &&
            File.Exists(Path.Combine(dir, "resources", "app.asar")));
    }

    public static void EnsurePrismJunction(string suiteRoot)
    {
        var prism = TrimTrailingSeparators(Path.GetFullPath(Path.Combine(suiteRoot, "prism")));
        Directory.CreateDirectory(prism);

        if (Directory.Exists(PrismSource))
        {
            if (!IsJunction(PrismSource))
            {
                Kill("obsidian-prism-watcher");
                foreach (var item in Directory.EnumerateFileSystemEntries(PrismSource))
                {
                    var target = Path.Combine(prism, Path.GetFileName(item));
                    if (File.Exists(target) || Directory.Exists(target)) continue;
                    if (Directory.Exists(item)) Directory.Move(item, target);
                    else File.Move(item, target);
                }
                try { Directory.Delete(PrismSource, true); } catch { return; }
            }
            else
            {
                // A junction may point at a stale suite root (e.g. Portable folder -> custom Setup folder).
                // Resolve it and only recreate the link when it points somewhere else.
                var target = new DirectoryInfo(PrismSource).ResolveLinkTarget(false)?.FullName;
                if (target is not null &&
                    string.Equals(TrimTrailingSeparators(Path.GetFullPath(target)), prism, StringComparison.OrdinalIgnoreCase))
                    return;

                RemoveJunctionLink(PrismSource);
            }
        }

        if (Directory.Exists(PrismSource)) return;
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{PrismSource}\" \"{prism}\"")
        { UseShellExecute = false, CreateNoWindow = true });
        process?.WaitForExit();
    }

    /// <summary>Deletes only the junction reparse point; never touches the link target's contents.</summary>
    private static void RemoveJunctionLink(string path)
    {
        // Directory.Delete(path, recursive: false) removes the reparse point itself, not the target.
        try { Directory.Delete(path, false); } catch { }
        if (!Directory.Exists(path)) return;

        try
        {
            using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c rmdir \"{path}\"")
            { UseShellExecute = false, CreateNoWindow = true });
            process?.WaitForExit();
        }
        catch { }
    }

    private static string TrimTrailingSeparators(string path) =>
        path.Length > 3 ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;

    /// <summary>Creates "Antigravity Suite.lnk" on the desktop, pointing at the patcher/launcher.</summary>
    public static void CreateSuiteShortcut(string suiteRoot)
    {
        var exe = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
        if (!File.Exists(exe)) return;
        SaveShortcut(Path.Combine(Desktop, "Antigravity Suite.lnk"), exe, "", $"{exe},0", suiteRoot);
    }

    /// <summary>Restores the official shortcuts to launch Antigravity directly with the debug port.</summary>
    public static void RepairOfficialShortcuts(string antigravityExe)
    {
        if (!File.Exists(antigravityExe)) return;
        var workDir = Path.GetDirectoryName(antigravityExe) ?? "";
        var icon = $"{antigravityExe},0";

        var desktopLink = Path.Combine(Desktop, "Antigravity.lnk");
        SaveShortcut(desktopLink, antigravityExe, "--remote-debugging-port=0", icon, workDir);

        var startMenuLink = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs", "Antigravity", "Antigravity.lnk");
        if (File.Exists(startMenuLink))
            SaveShortcut(startMenuLink, antigravityExe, "--remote-debugging-port=0", icon, workDir);
    }

    private static void SaveShortcut(string path, string target, string arguments, string icon, string workDir)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = target;
        link.Arguments = arguments;
        link.IconLocation = icon;
        link.WorkingDirectory = workDir;
        link.Save();
    }

    public static void InstallToSuite(string sourceDir, string suiteRoot, bool silent)
    {
        Directory.CreateDirectory(suiteRoot);
        CopyTree(Path.Combine(sourceDir, "runtime"), Path.Combine(suiteRoot, "runtime"), []);
#if NO_PROXY
        CopyTree(Path.Combine(sourceDir, "cn"), Path.Combine(suiteRoot, "cn"), []);
        try
        {
            var proxyConfig = Path.Combine(suiteRoot, "cn", "proxy_config");
            if (Directory.Exists(proxyConfig)) Directory.Delete(proxyConfig, true);
        }
        catch { }
#else
        CopyTree(Path.Combine(sourceDir, "cn"), Path.Combine(suiteRoot, "cn"), ["proxy_config\\config.json"]);
#endif
        CopyTree(Path.Combine(sourceDir, "prism"), Path.Combine(suiteRoot, "prism"), ["config.json"], ["wallpapers\\"]);
        var exe = Path.Combine(sourceDir, "AntigravityLauncher.exe");
        var dest = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
        if (File.Exists(exe) && !Path.GetFullPath(exe).Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) File.Copy(exe, dest, true);

        // Per-install state must survive an update: seed it only when the destination has none yet.
        foreach (var name in new[] { "suite-state.json", "asar-cache.txt" })
        {
            var source = Path.Combine(sourceDir, name);
            var target = Path.Combine(suiteRoot, name);
            if (!File.Exists(source) || File.Exists(target)) continue;
            if (Path.GetFullPath(source).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(source, target);
        }
    }

    public static void Uninstall(string suiteRoot, string antigravityDir, string nodeExe)
    {
        Run(nodeExe, $"\"{Path.Combine(suiteRoot, "cn", "localization_engine.js")}\" --huifu --no-kill", antigravityDir);
        var prism = Path.Combine(suiteRoot, "prism", "obsidian-prism-installer.exe");
        if (File.Exists(prism)) Run(prism, "--uninstall --silent", Path.GetDirectoryName(prism)!);

        var suiteShortcut = Path.Combine(Desktop, "Antigravity Suite.lnk");
        if (File.Exists(suiteShortcut)) try { File.Delete(suiteShortcut); } catch { }

        var official = Path.Combine(Desktop, "Antigravity.lnk");
        if (File.Exists(official)) CleanOfficialShortcut(official, suiteRoot);

        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false); } catch { }
    }

    private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AntigravitySuite";

    /// <summary>Registers the suite in HKCU Add/Remove Programs (used by custom-directory Setup installs).</summary>
    public static void RegisterUninstallEntry(string suiteRoot)
    {
        var exe = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath);
            if (key is null) return;
            key.SetValue("DisplayName", "Antigravity Suite");
            key.SetValue("InstallLocation", suiteRoot);
            key.SetValue("DisplayIcon", $"{exe},0");
            key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    private static void CleanOfficialShortcut(string path, string suiteRoot)
    {
        if (!File.Exists(path)) return;

        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is not null)
            {
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic link = shell.CreateShortcut(path);
                var launcher = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
                if (string.Equals((string)link.TargetPath, launcher, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(path); // legacy launcher shortcut
                    return;
                }
            }
        }
        catch { }

        StripDebugPort(path);
    }

    /// <summary>Removes the debug-port argument when Prism is gone but localization/proxy remain.</summary>
    public static void StripDebugPortFromOfficialShortcuts(string antigravityExe)
    {
        if (!File.Exists(antigravityExe)) return;
        StripDebugPort(Path.Combine(Desktop, "Antigravity.lnk"));
        StripDebugPort(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs", "Antigravity", "Antigravity.lnk"));
    }

    private static void StripDebugPort(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            var arguments = (string)link.Arguments;
            if (arguments.Contains("--remote-debugging-port=0"))
            {
                link.Arguments = arguments.Replace("--remote-debugging-port=0", "").Trim();
                link.Save();
            }
        }
        catch { }
    }

    /// <summary>Deletes injected proxy files from the client; never touches SuiteRoot\cn\proxy_config.</summary>
    public static void RemoveProxyFilesFromClient(string antigravityDir)
    {
        foreach (var name in new[] { "version.dll", "antigravity-proxy.vsix", "config.json", "config.template.json" })
        {
            var file = Path.Combine(antigravityDir, name);
            if (File.Exists(file)) try { File.Delete(file); } catch { }
        }
    }

    /// <summary>Compares client proxy files by SHA-256; optionally copies them. Returns true when fully in sync.</summary>
#if !NO_PROXY
    public static bool SyncProxyFilesToClient(string suiteRoot, string antigravityDir, bool copy)
    {
        var source = Path.Combine(suiteRoot, "cn", "proxy_config");
        if (!Directory.Exists(source)) return true;

        if (File.Exists(Path.Combine(source, ".proxy-disabled")))
        {
            var present = new[] { "version.dll", "antigravity-proxy.vsix", "config.json", "config.template.json" }
                .Any(name => File.Exists(Path.Combine(antigravityDir, name)));
            if (!present) return true;
            if (copy) RemoveProxyFilesFromClient(antigravityDir);
            return copy;
        }

        var inSync = true;
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("config.template.json", StringComparison.OrdinalIgnoreCase) || name.StartsWith('.')) continue;

            var target = Path.Combine(antigravityDir, name);
            var same = File.Exists(target) && Hash(file).SequenceEqual(Hash(target));
            if (same) continue;

            if (copy) File.Copy(file, target, true);
            else inSync = false;
        }
        return inSync;
    }
#endif

    /// <summary>Uninstalls Prism without --purge-data, preserving config.json and wallpapers/.</summary>
    public static void UninstallPrism(string suiteRoot, string antigravityDir)
    {
        Kill("obsidian-prism-watcher");
        RunPrism(suiteRoot, "--uninstall --silent");
        Kill("obsidian-prism-watcher");
        StripDebugPortFromOfficialShortcuts(Path.Combine(antigravityDir, "Antigravity.exe"));
    }

    /// <summary>Returns e.g. "socks5 127.0.0.1:7897", or "未配置" when no usable config exists.</summary>
#if !NO_PROXY
    public static string GetProxySummary(string suiteRoot)
    {
        var path = Path.Combine(suiteRoot, "cn", "proxy_config", "config.json");
        try
        {
            if (!File.Exists(path)) return "未配置";
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("proxy", out var proxy) &&
                proxy.TryGetProperty("type", out var type) &&
                proxy.TryGetProperty("host", out var host) &&
                proxy.TryGetProperty("port", out var port) &&
                type.GetString() is { Length: > 0 } typeName &&
                host.GetString() is { Length: > 0 } hostName &&
                port.TryGetInt32(out var portNumber))
            {
                return $"{typeName} {hostName}:{portNumber}";
            }
        }
        catch { }
        return "未配置";
    }
#endif

    public static string NodeExe(string suiteRoot)
    {
        var local = Path.Combine(suiteRoot, "runtime", "node.exe");
        return File.Exists(local) ? local : "node";
    }

    public static void Kill(string name)
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            try { process.Kill(true); process.WaitForExit(3000); } catch { }
            process.Dispose();
        }
    }

    public static void RunPrism(string suiteRoot, string arguments)
    {
        var installer = Path.Combine(suiteRoot, "prism", "obsidian-prism-installer.exe");
        if (File.Exists(installer)) Run(installer, arguments, Path.GetDirectoryName(installer)!);
    }

    public static void StartWatcher(string suiteRoot)
    {
        var watcher = Path.Combine(suiteRoot, "prism", "obsidian-prism-watcher.exe");
        if (!File.Exists(watcher) || Process.GetProcessesByName("obsidian-prism-watcher").Length > 0) return;
        Process.Start(new ProcessStartInfo(watcher)
        { WorkingDirectory = Path.GetDirectoryName(watcher)!, UseShellExecute = false, CreateNoWindow = true })?.Dispose();
    }

    private static void CopyTree(string source, string dest, string[] keepExisting, string[]? keepExistingPrefixes = null)
    {
        if (!Directory.Exists(source)) return;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(dest, relative);
            if (Path.GetFullPath(file).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(target) &&
                (keepExisting.Contains(relative, StringComparer.OrdinalIgnoreCase) ||
                 (keepExistingPrefixes?.Any(p => relative.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ?? false))) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private static void Run(string exe, string args, string workDir)
    {
        using var process = Process.Start(new ProcessStartInfo(exe, args)
        { WorkingDirectory = workDir, UseShellExecute = false, CreateNoWindow = true });
        process?.WaitForExit();
    }

    private static bool IsJunction(string path) =>
        (new DirectoryInfo(path).Attributes & FileAttributes.ReparsePoint) != 0;

    private static byte[] Hash(string path) => SHA256.HashData(File.ReadAllBytes(path));
}
