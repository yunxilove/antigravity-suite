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
        var force = args.Contains("--force");
        var patchOnly = args.Contains("--patch-only");
        var noLaunch = args.Contains("--no-launch");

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
            InstallerService.CreateSuiteShortcut(Suite);
            if (dir is not null) InstallerService.RepairOfficialShortcuts(Path.Combine(dir, "Antigravity.exe"));
            if (noLaunch) { Info("安装完成。"); return; }
        }
        if (args.Contains("--status")) { Status(dir); return; }
        if (args.Contains("--config") || (dir is not null && !File.Exists(ConfigPath()) && !File.Exists(DisabledProxyPath()) && !Silent)) Configure();
        if (noLaunch) return;
        if (dir is null) { Info(NoDir); return; }

        if (Silent) { RunSilent(dir, brand, force, patchOnly); return; }

        using var form = new StatusMascotForm();
        form.Shown += (_, _) => _ = RunPipelineAsync(form, dir, brand, force, patchOnly);
        Application.Run(form);
    }

    private static async Task RunPipelineAsync(StatusMascotForm form, string dir, string brand, bool force, bool patchOnly)
    {
        try
        {
            using var mutex = new Mutex(true, @"Local\AntigravitySuitePatchLock", out var acquired);
            if (!acquired)
            {
                form.ShowError("Antigravity Suite 正在运行", "另一个实例正在初始化，请稍候再试。", Log);
                return;
            }

            var prismOk = File.Exists(Path.Combine(Suite, "prism", "manifest.json"));
            var needPatch = false;
            var ok = await Task.Run(() =>
            {
                form.SetStatus(MascotMood.Working, "检查环境中…", "让我看看客户端有没有更新呀~", 15);
                needPatch = force || !Patched(dir) || !SyncProxy(dir, false) || !prismOk;

                if (needPatch)
                {
                    form.SetStatus(MascotMood.Working, "准备写入补丁…", "正在关闭旧客户端释放文件锁~", 30);
                    InstallerService.Kill("Antigravity");

                    form.SetStatus(MascotMood.Working, "注入中文汉化…", "正在把界面变成熟悉的中文，稍等几秒！", 55);
                    if (!RunEngine($"--brand-title {brand} --no-kill", out var error))
                    {
                        form.ShowError("汉化注入失败", error, Log, () => _ = RunPipelineAsync(form, dir, brand, force, patchOnly));
                        return false;
                    }

                    form.SetStatus(MascotMood.Working, "注入透明代理…", "透明代理 DLL 注入中，网络马上畅通~", 75);
                    SyncProxy(dir, true);

                    form.SetStatus(MascotMood.Working, "校准光学美化…", "正在校准 Obsidian Prism 与守护进程~", 85);
                    if (!prismOk) InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");
                }

                form.SetStatus(MascotMood.Working, "修复官方快捷方式…", "正在确保桌面 Antigravity 图标可直启~", 92);
                InstallerService.RepairOfficialShortcuts(Path.Combine(dir, "Antigravity.exe"));
                InstallerService.CreateSuiteShortcut(Suite);
                InstallerService.StartWatcher(Suite);
                return true;
            });

            if (!ok) return;

            form.SetStatus(MascotMood.Done,
                needPatch ? "全部注入完成！" : "一切均已就绪！",
                patchOnly
                    ? "以后平时直接双击桌面 Antigravity 就可以啦~"
                    : needPatch
                        ? "已全部注入完毕，这就帮你打开 Antigravity~"
                        : "汉化、代理与美化都正常，直接打开 Antigravity~",
                100);

            await Task.Delay(needPatch ? 900 : 500);
            if (!patchOnly) Launch(dir);
            form.BeginInvoke(form.Close);
        }
        catch (Exception ex)
        {
            form.ShowError("执行异常", ex.Message, Log, () => _ = RunPipelineAsync(form, dir, brand, force, patchOnly));
        }
    }

    private static void RunSilent(string dir, string brand, bool force, bool patchOnly)
    {
        try
        {
            using var mutex = new Mutex(true, @"Local\AntigravitySuitePatchLock", out var acquired);
            if (!acquired) { Info("Antigravity Suite 正在初始化，请稍候。"); return; }

            var prismOk = File.Exists(Path.Combine(Suite, "prism", "manifest.json"));
            if (force || !Patched(dir) || !SyncProxy(dir, false) || !prismOk)
            {
                InstallerService.Kill("Antigravity");
                if (!RunEngine($"--brand-title {brand} --no-kill", out var error)) { Info(error); return; }
                SyncProxy(dir, true);
                if (!prismOk) InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");
            }

            InstallerService.RepairOfficialShortcuts(Path.Combine(dir, "Antigravity.exe"));
            InstallerService.CreateSuiteShortcut(Suite);
            InstallerService.StartWatcher(Suite);

            if (!patchOnly) Launch(dir);
        }
        catch (Exception ex)
        {
            Info($"执行异常：{ex.Message}");
        }
    }

    private static void Launch(string dir) =>
        Process.Start(new ProcessStartInfo(Path.Combine(dir, "Antigravity.exe"), "--remote-debugging-port=0")
        { WorkingDirectory = dir, UseShellExecute = true })?.Dispose();

    private static void RestoreOrUninstall(string? dir, bool uninstall)
    {
        if (dir is null) { Info(NoDir); return; }
        InstallerService.Kill("Antigravity");
        if (uninstall) { InstallerService.Uninstall(Suite, dir, InstallerService.NodeExe(Suite)); Info("已卸载 Antigravity Suite。"); }
        else { RunEngine("--huifu --no-kill", out _); Info("已还原 Antigravity 原生状态。"); }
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

    private static bool Patched(string dir)
    {
        var engine = Path.Combine(Suite, "cn", "localization_engine.js");
        if (!File.Exists(engine)) return false;
        var match = Regex.Match(File.ReadAllText(engine), @"SIGNATURE_START\s*[=:]\s*['""]([^'""]+)['""]");
        if (!match.Success) return false;
        var signature = match.Groups[1].Value;

        var asar = Path.Combine(dir, "resources", "app.asar");
        if (!File.Exists(asar)) return false;
        var info = new FileInfo(asar);
        var cachePath = Path.Combine(Suite, "asar-cache.txt");

        // Fast path: unchanged app.asar with the same active signature needs no 7.7MB read.
        if (File.Exists(cachePath))
        {
            try
            {
                var parts = File.ReadAllText(cachePath).Trim().Split('|');
                if (parts.Length == 3 &&
                    long.TryParse(parts[0], out var length) &&
                    long.TryParse(parts[1], out var ticks) &&
                    parts[2] == signature &&
                    info.Length == length &&
                    info.LastWriteTimeUtc.Ticks == ticks)
                    return true;
            }
            catch { }
        }

        var patched = File.ReadAllBytes(asar).AsSpan().IndexOf(Encoding.UTF8.GetBytes(signature)) >= 0;
        try
        {
            if (patched)
                File.WriteAllText(cachePath, $"{info.Length}|{info.LastWriteTimeUtc.Ticks}|{signature}");
            else
                File.Delete(cachePath);
        }
        catch { }
        return patched;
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

    private static bool RunEngine(string arguments, out string error)
    {
        error = "";
        var engine = Path.Combine(Suite, "cn", "localization_engine.js");
        if (!File.Exists(engine)) { error = $"缺少汉化引擎文件：{engine}"; return false; }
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
                error = $"汉化引擎执行失败 (退出码 {process.ExitCode})，详情见日志：\n{Log}";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = $"无法启动汉化引擎：{ex.Message}";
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
