using System.Diagnostics;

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
        var prism = Path.Combine(suiteRoot, "prism");
        Directory.CreateDirectory(prism);
        if (Directory.Exists(PrismSource) && !IsJunction(PrismSource))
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
        if (Directory.Exists(PrismSource)) return;
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{PrismSource}\" \"{prism}\"")
        { UseShellExecute = false, CreateNoWindow = true });
        process?.WaitForExit();
    }

    public static void CreateDesktopShortcut(string suiteRoot, string antigravityExe)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic link = shell.CreateShortcut(Path.Combine(Desktop, "Antigravity.lnk"));
        link.TargetPath = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
        link.IconLocation = $"{antigravityExe},0";
        link.WorkingDirectory = suiteRoot;
        link.Save();
    }

    public static void InstallToSuite(string sourceDir, string suiteRoot, bool silent)
    {
        Directory.CreateDirectory(suiteRoot);
        CopyTree(Path.Combine(sourceDir, "runtime"), Path.Combine(suiteRoot, "runtime"), []);
        CopyTree(Path.Combine(sourceDir, "cn"), Path.Combine(suiteRoot, "cn"), ["proxy_config\\config.json"]);
        CopyTree(Path.Combine(sourceDir, "prism"), Path.Combine(suiteRoot, "prism"), ["config.json"]);
        var exe = Path.Combine(sourceDir, "AntigravityLauncher.exe");
        var dest = Path.Combine(suiteRoot, "AntigravityLauncher.exe");
        if (File.Exists(exe) && !Path.GetFullPath(exe).Equals(Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) File.Copy(exe, dest, true);
    }

    public static void Uninstall(string suiteRoot, string antigravityDir, string nodeExe)
    {
        Run(nodeExe, $"\"{Path.Combine(suiteRoot, "cn", "localization_engine.js")}\" --huifu --no-kill", antigravityDir);
        var prism = Path.Combine(suiteRoot, "prism", "obsidian-prism-installer.exe");
        if (File.Exists(prism)) Run(prism, "--uninstall --silent", Path.GetDirectoryName(prism)!);
        var shortcut = Path.Combine(Desktop, "Antigravity.lnk");
        if (File.Exists(shortcut)) File.Delete(shortcut);
    }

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

    private static void CopyTree(string source, string dest, string[] keepExisting)
    {
        if (!Directory.Exists(source)) return;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(dest, relative);
            if (Path.GetFullPath(file).Equals(Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) continue;
            if (keepExisting.Contains(relative, StringComparer.OrdinalIgnoreCase) && File.Exists(target)) continue;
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
}
