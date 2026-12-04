using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AntigravityLauncher;

internal static class Program
{
    private const string NoDir = "未找到 Antigravity 安装目录。";
    private static string Suite = "";
    private static bool Silent;
    private static string Log => Path.Combine(Suite, "launcher.log");
    private static string ConfigPath() => Path.Combine(Suite, "cn", "proxy_config", "config.json");
    private static string DisabledProxyPath() => Path.Combine(Suite, "cn", "proxy_config", ".proxy-disabled");

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Suite = InstallerService.ResolveSuiteRoot();
        Silent = args.Contains("--silent");
        var dir = Arg(args, "--dir") ?? InstallerService.FindAntigravityDir();
        var brand = Arg(args, "--brand-title") ?? "english";
        if (brand is not ("english" or "hidden" or "translated")) brand = "english";
        if (args.Contains("--uninstall")) { RestoreOrUninstall(dir, true); return; }
        if (args.Contains("--restore")) { RestoreOrUninstall(dir, false); return; }
        var defaultSuite = @"C:\AntigravitySuite";
        var runningFromDefault = Path.GetFullPath(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))
            .Equals(Path.GetFullPath(defaultSuite), StringComparison.OrdinalIgnoreCase);
        var autoInstall = !args.Contains("--portable") && !args.Contains("--status") && !args.Contains("--install") &&
            !runningFromDefault && !File.Exists(Path.Combine(defaultSuite, "AntigravityLauncher.exe")) && !Silent &&
            MessageBox.Show($"是否将 Antigravity Suite 安装到 {defaultSuite} 并在桌面创建快捷方式？\n（选「否」将在当前目录便携运行）",
                "Antigravity Suite", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        if (args.Contains("--install") || autoInstall)
        {
            Suite = defaultSuite;
            InstallerService.InstallToSuite(AppContext.BaseDirectory, Suite, Silent);
            InstallerService.EnsurePrismJunction(Suite);
            if (dir is not null) InstallerService.CreateDesktopShortcut(Suite, Path.Combine(dir, "Antigravity.exe"));
            if (args.Contains("--no-launch")) { Info("安装完成。"); return; }
        }
        if (args.Contains("--status")) { Status(dir); return; }
        if (args.Contains("--config") || (dir is not null && !File.Exists(ConfigPath()) && !File.Exists(DisabledProxyPath()) && !Silent)) Configure();
        if (args.Contains("--no-launch")) return;
        if (dir is null) { Info(NoDir); return; }
        Start(dir, brand, args.Contains("--force"));
    }

    private static void RestoreOrUninstall(string? dir, bool uninstall)
    {
        if (dir is null) { Info(NoDir); return; }
        InstallerService.Kill("Antigravity");
        if (uninstall) { InstallerService.Uninstall(Suite, dir, InstallerService.NodeExe(Suite)); Info("已卸载 Antigravity Suite。"); }
        else { RunEngine("--huifu --no-kill"); Info("已还原 Antigravity 原生状态。"); }
    }

    private static void Status(string? dir)
    {
        if (dir is null) { Info(NoDir); return; }
        var prism = File.Exists(Path.Combine(Suite, "prism", "manifest.json"));
        Info($"汉化标记: {(Patched(dir) ? "已注入" : "缺失")}\n代理注入: {(SyncProxy(dir, false) ? "已同步" : "需更新")}\nPrism: {(prism ? "已挂载" : "未安装")}\n客户端: {dir}");
    }

    private static void Configure()
    {
        using var form = new ProxySetupForm(Suite);
        form.ShowDialog();
    }

    private static void Start(string dir, string brand, bool force)
    {
        using var mutex = new Mutex(true, @"Local\AntigravitySuitePatchLock", out var acquired);
        if (!acquired) { Info("Antigravity Suite 正在初始化，请稍候。"); return; }
        var prismOk = File.Exists(Path.Combine(Suite, "prism", "manifest.json"));
        if (force || !Patched(dir) || !SyncProxy(dir, false) || !prismOk)
        {
            InstallerService.Kill("Antigravity");
            if (force || !Patched(dir))
            {
                if (!RunEngine($"--brand-title {brand} --no-kill")) return;
            }
            SyncProxy(dir, true);
            if (!prismOk) InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");
        }
        InstallerService.StartWatcher(Suite);
        Process.Start(new ProcessStartInfo(Path.Combine(dir, "Antigravity.exe"), "--remote-debugging-port=0")
        { WorkingDirectory = dir, UseShellExecute = true })?.Dispose();
    }

    private static bool Patched(string dir)
    {
        var engine = Path.Combine(Suite, "cn", "localization_engine.js");
        if (!File.Exists(engine)) return false;
        var match = Regex.Match(File.ReadAllText(engine), @"SIGNATURE_START\s*[=:]\s*['""]([^'""]+)['""]");
        var asar = Path.Combine(dir, "resources", "app.asar");
        return match.Success && File.Exists(asar) && File.ReadAllBytes(asar).AsSpan().IndexOf(Encoding.UTF8.GetBytes(match.Groups[1].Value)) >= 0;
    }

    private static bool SyncProxy(string dir, bool copy)
    {
        var source = Path.Combine(Suite, "cn", "proxy_config");
        if (!Directory.Exists(source)) return true;
        if (File.Exists(DisabledProxyPath()))
        {
            var dll = Path.Combine(dir, "version.dll");
            if (!File.Exists(dll)) return true;
            if (copy)
            {
                foreach (var name in new[] { "version.dll", "antigravity-proxy.vsix", "config.json" })
                {
                    var p = Path.Combine(dir, name);
                    if (File.Exists(p)) try { File.Delete(p); } catch { }
                }
            }
            return !copy ? false : true;
        }
        var ok = true;
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            if (name.Equals("config.template.json", StringComparison.OrdinalIgnoreCase) || name.StartsWith('.')) continue;
            var target = Path.Combine(dir, name);
            var same = File.Exists(target) && Hash(file).SequenceEqual(Hash(target));
            if (!same && copy) File.Copy(file, target, true);
            ok &= same;
        }
        return ok;
    }

    private static byte[] Hash(string path) => SHA256.HashData(File.ReadAllBytes(path));

    private static bool RunEngine(string arguments)
    {
        var engine = Path.Combine(Suite, "cn", "localization_engine.js");
        if (!File.Exists(engine)) { Info($"缺少汉化引擎文件：{engine}"); return false; }
        try
        {
            var psi = new ProcessStartInfo(InstallerService.NodeExe(Suite), $"\"{engine}\" {arguments}")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(psi)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120_000)) process.Kill(true);
            process.WaitForExit();
            File.AppendAllText(Log, $"[{DateTime.Now:O}] {arguments}\n{output.Result}{errors.Result}\n");
            if (process.ExitCode != 0)
            {
                Info($"汉化引擎执行失败 (退出码 {process.ExitCode})，详情见日志：\n{Log}");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Info($"无法启动汉化引擎：{ex.Message}");
            return false;
        }
    }

    private static void Info(string message)
    {
        try { File.AppendAllText(Log, $"[{DateTime.Now:O}] {message}\n"); } catch { }
        if (!Silent) MessageBox.Show(message, "Antigravity Suite", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string? Arg(string[] args, string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
}
