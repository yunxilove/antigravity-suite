using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace AntigravityLauncher;

internal static class Program
{
    private const string NoDir = "未找到 Antigravity 安装目录。";
    private static string Suite = "";
    private static bool Silent;
    private static string Log => Path.Combine(Suite, "launcher.log");
#if !NO_PROXY
    private static string ConfigPath() => Path.Combine(Suite, "cn", "proxy_config", "config.json");
    private static string DisabledProxyPath() => Path.Combine(Suite, "cn", "proxy_config", ".proxy-disabled");
#endif
    private static string PrismManifest() => Path.Combine(Suite, "prism", "manifest.json");

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Suite = InstallerService.ResolveSuiteRoot();
        Silent = args.Contains("--silent");
        var dir = Arg(args, "--dir") ?? InstallerService.FindAntigravityDir();
        var force = args.Contains("--force");
        var patchOnly = args.Contains("--patch-only");
        var noLaunch = args.Contains("--no-launch");

        if (args.Contains("--uninstall")) { RestoreOrUninstall(dir, true); return; }
        if (args.Contains("--restore")) { RestoreOrUninstall(dir, false); return; }
        if (args.Contains("--finalize-install")) { FinalizeInstall(dir); return; }

        // Only an explicit --install copies into C:\AntigravitySuite. Portable ZIP runs in place,
        // and Setup EXE installs (any custom directory) finalize via --finalize-install instead.
        if (args.Contains("--install"))
        {
            Suite = @"C:\AntigravitySuite";
            InstallerService.InstallToSuite(AppContext.BaseDirectory, Suite, Silent);
            InstallerService.EnsurePrismJunction(Suite);
            InstallerService.CreateSuiteShortcut(Suite);
            InstallerService.RegisterUninstallEntry(Suite);
            var installState = SuiteState.Load(Suite);
            if (dir is not null)
            {
                var exe = Path.Combine(dir, "Antigravity.exe");
                if (installState.PrismEnabled) InstallerService.RepairOfficialShortcuts(exe);
                else InstallerService.StripDebugPortFromOfficialShortcuts(exe);
            }
            if (noLaunch) { Info("安装完成。"); return; }
        }

        var state = SuiteState.Load(Suite);
        var explicitBrand = Arg(args, "--brand-title");
        if (explicitBrand is not null)
        {
            state.BrandTitle = NormalizeBrand(explicitBrand);
            state.Save(Suite);
        }
        else
        {
            state.BrandTitle = NormalizeBrand(state.BrandTitle);
        }

        if (args.Contains("--status")) { Status(dir, state); return; }
#if !NO_PROXY
        if (args.Contains("--config") || (dir is not null && !File.Exists(ConfigPath()) && !File.Exists(DisabledProxyPath()) && !Silent)) Configure();
#endif
        if (noLaunch) return;
        if (dir is null) { Info(NoDir); return; }

        if (Silent) { RunSilent(dir, state, force, patchOnly); return; }

        using var form = new StatusMascotForm();
        form.Shown += (_, _) => _ = ShowInitialScanAndPanelAsync(form, dir, state);
        Application.Run(form);
    }

    private static async Task ShowInitialScanAndPanelAsync(StatusMascotForm form, string dir, SuiteState state)
    {
        try
        {
            var firstRun = !SuiteState.Exists(Suite);
            var snapshot = await Task.Run(async () =>
            {
                form.SetStatus(MascotMood.Working, "正在检查环境…", "让我看看客户端有没有更新呀~", 15);
                await Task.Delay(120);

                if (firstRun)
                {
                    form.SetStatus(MascotMood.Working, "正在完成首次配置…", "正在按偏好注入汉化、代理与美化~", 35);
                    ApplyPreferencesCore(form, dir, state);
                }
                else
                {
                    form.SetStatus(MascotMood.Working, "正在读取模块状态…", "检查汉化、代理与美化配置…", 55);
                }
                await Task.Delay(110);

                var built = BuildSnapshot(dir, state);
                form.SetStatus(MascotMood.Working, "正在准备控制面板…", "马上就好~", 90);
                await Task.Delay(110);
                return built;
            });

            form.ShowPanel(snapshot, CreatePanelActions(form, dir, state));
        }
        catch (Exception ex)
        {
            form.ShowError("初始化失败", ex.Message, Log, null, () => _ = ShowInitialScanAndPanelAsync(form, dir, state));
        }
    }

    private static void RunSilent(string dir, SuiteState state, bool force, bool patchOnly)
    {
        try
        {
            using var mutex = new Mutex(true, @"Local\AntigravitySuitePatchLock", out var acquired);
            if (!acquired) { Info("Antigravity Suite 正在初始化，请稍候。"); return; }

            var prismInstalled = File.Exists(PrismManifest());

            if (state.LocalizationEnabled && (force || !Patched(dir)))
            {
                InstallerService.Kill("Antigravity");
                if (!RunEngine($"--brand-title {state.BrandTitle} --no-kill", out var error)) { Info(error); return; }
#if NO_PROXY
                InstallerService.RemoveProxyFilesFromClient(dir);
#else
                // The localization engine can drop version.dll into the client; clear it when proxy is off.
                if (!state.ProxyEnabled) InstallerService.RemoveProxyFilesFromClient(dir);
#endif
            }

#if NO_PROXY
            InstallerService.RemoveProxyFilesFromClient(dir);
#else
            if (state.ProxyEnabled)
            {
                if (!InstallerService.SyncProxyFilesToClient(Suite, dir, false))
                {
                    InstallerService.Kill("Antigravity");
                    InstallerService.SyncProxyFilesToClient(Suite, dir, true);
                }
            }
            else
            {
                InstallerService.RemoveProxyFilesFromClient(dir);
            }
#endif

            if (state.PrismEnabled && !prismInstalled)
                InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");

            var exe = Path.Combine(dir, "Antigravity.exe");
            if (state.PrismEnabled)
            {
                InstallerService.RepairOfficialShortcuts(exe);
                InstallerService.StartWatcher(Suite);
            }
            else
            {
                InstallerService.StripDebugPortFromOfficialShortcuts(exe);
            }
            InstallerService.CreateSuiteShortcut(Suite);

            if (!patchOnly) Launch(dir, state.PrismEnabled);
        }
        catch (Exception ex)
        {
            Info($"执行异常：{ex.Message}");
        }
    }

    private static void Launch(string dir, bool prism) =>
        Process.Start(new ProcessStartInfo(
            Path.Combine(dir, "Antigravity.exe"),
            prism ? "--remote-debugging-port=0" : "")
        { WorkingDirectory = dir, UseShellExecute = true })?.Dispose();

    private static void RestoreOrUninstall(string? dir, bool uninstall)
    {
        if (dir is null) { Info(NoDir); return; }
        InstallerService.Kill("Antigravity");

        if (uninstall)
        {
            InstallerService.Uninstall(Suite, dir, InstallerService.NodeExe(Suite));
            try { File.Delete(Path.Combine(Suite, "asar-cache.txt")); } catch { }
            var state = SuiteState.Load(Suite);
            state.LocalizationEnabled = false;
#if !NO_PROXY
            state.ProxyEnabled = false;
#else
            InstallerService.RemoveProxyFilesFromClient(dir);
#endif
            state.PrismEnabled = false;
            state.Save(Suite);
            Info("已卸载 Antigravity Suite。");
            return;
        }

        if (!RunEngine("--huifu --no-kill", out var error)) { Info(error); return; }
        try { File.Delete(Path.Combine(Suite, "asar-cache.txt")); } catch { }
        var restored = SuiteState.Load(Suite);
        restored.LocalizationEnabled = false;
        restored.Save(Suite);
        Info("已还原 Antigravity 原生状态。");
    }

    /// <summary>
    /// Called by Setup.exe after extracting into a custom directory: junction, shortcuts and the
    /// HKCU uninstall entry are all created here so Setup needs no COM/registry/junction code.
    /// Never launches Antigravity.
    /// </summary>
    private static void FinalizeInstall(string? dir)
    {
        InstallerService.EnsurePrismJunction(Suite);
        InstallerService.CreateSuiteShortcut(Suite);
        InstallerService.RegisterUninstallEntry(Suite);

        if (dir is not null)
        {
            var exe = Path.Combine(dir, "Antigravity.exe");
            if (SuiteState.Load(Suite).PrismEnabled) InstallerService.RepairOfficialShortcuts(exe);
            else InstallerService.StripDebugPortFromOfficialShortcuts(exe);
        }

        Info("安装完成。");
    }

    private static void Status(string? dir, SuiteState state)
    {
        if (dir is null) { Info(NoDir); return; }
        var prism = File.Exists(PrismManifest());
#if !NO_PROXY
        var proxy = state.ProxyEnabled
            ? (InstallerService.SyncProxyFilesToClient(Suite, dir, false) ? "已同步" : "需更新")
            : "已停用 (保留配置)";
        Info($"汉化标记: {(Patched(dir) ? "已注入" : "缺失")} (偏好: {(state.LocalizationEnabled ? "启用" : "停用")})\n" +
             $"代理注入: {proxy}\n" +
             $"Prism: {(prism ? "已挂载" : "未安装")} (偏好: {(state.PrismEnabled ? "启用" : "停用")})\n" +
             $"客户端: {dir}");
#else
        Info($"汉化标记: {(Patched(dir) ? "已注入" : "缺失")} (偏好: {(state.LocalizationEnabled ? "启用" : "停用")})\n" +
             $"Prism: {(prism ? "已挂载" : "未安装")} (偏好: {(state.PrismEnabled ? "启用" : "停用")})\n" +
             $"客户端: {dir}");
#endif
    }

#if !NO_PROXY
    private static void Configure()
    {
        using var form = new ProxySetupForm(Suite);
        form.ShowDialog();
    }
#endif

    // ---- Interactive control panel ----

#if NO_PROXY
    private static PanelActions CreatePanelActions(StatusMascotForm form, string dir, SuiteState state) => new(
        ToggleLocalization: () => ToggleLocalization(form, dir, state),
        TogglePrism: () => TogglePrism(form, dir, state),
        RepairShortcut: () => RepairShortcut(form, dir, state),
        RepairAll: () => RepairAll(form, dir, state),
        LaunchApp: () => LaunchApp(form, dir, state));
#else
    private static PanelActions CreatePanelActions(StatusMascotForm form, string dir, SuiteState state) => new(
        ToggleLocalization: () => ToggleLocalization(form, dir, state),
        ToggleProxy: () => ToggleProxy(form, dir, state),
        EditProxy: () => EditProxy(form, dir, state),
        TogglePrism: () => TogglePrism(form, dir, state),
        RepairShortcut: () => RepairShortcut(form, dir, state),
        RepairAll: () => RepairAll(form, dir, state),
        LaunchApp: () => LaunchApp(form, dir, state));
#endif

    private static void RefreshPanel(StatusMascotForm form, string dir, SuiteState state)
    {
        if (form.IsDisposed) return;
        form.ShowPanel(BuildSnapshot(dir, state), CreatePanelActions(form, dir, state));
    }

    private static void RunBusyAction(StatusMascotForm form, string dir, SuiteState state,
        string title, string dialogue, Action work)
    {
        form.SetStatus(MascotMood.Working, title, dialogue, 20);
        _ = Task.Run(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                form.ShowError("操作失败", ex.Message, Log, null, () => RefreshPanel(form, dir, state));
            }
        });
    }

    private static void ToggleLocalization(StatusMascotForm form, string dir, SuiteState state)
    {
        var injected = Patched(dir);
        RunBusyAction(form, dir, state,
            injected ? "正在卸载汉化…" : "正在注入汉化…",
            injected ? "正在恢复官方原版 app.asar，稍等~" : "正在把界面变成熟悉的中文，稍等几秒！",
            () =>
            {
                if (injected)
                {
                    InstallerService.Kill("Antigravity");
                    form.SetStatus(MascotMood.Working, "正在还原官方文件…", "马上就好~", 55);
                    if (!RunEngine("--huifu --no-kill", out var error))
                        throw new InvalidOperationException(error);
                    try { File.Delete(Path.Combine(Suite, "asar-cache.txt")); } catch { }
                    state.LocalizationEnabled = false;
                    state.Save(Suite);

                    if (File.Exists(PrismManifest()))
                    {
                        form.ShowNotice(MascotMood.Done, "汉化包已卸载（附黑曜石设置教程）",
                            "已恢复官方原版 app.asar。注意：黑曜石自带前端汉化可能会继续接管界面。\n" +
                            "• 若想恢复纯英文：在 Antigravity 打开 Prism 设置 → 外观 → 「界面汉化（内置简体中文）」→ 选「原生英文」（插件语言也可切为 English）。\n" +
                            "• 若想改用黑曜石自带汉化：保持「智能礼让」或选「启用汉化」即可。",
                            () => RefreshPanel(form, dir, state));
                    }
                    else
                    {
                        RefreshPanel(form, dir, state);
                    }
                    return;
                }

                InstallerService.Kill("Antigravity");
                form.SetStatus(MascotMood.Working, "正在注入中文汉化…", "正在把界面变成熟悉的中文，稍等几秒！", 55);
                if (!RunEngine($"--brand-title {state.BrandTitle} --no-kill", out var injectError))
                    throw new InvalidOperationException(injectError);
#if NO_PROXY
                InstallerService.RemoveProxyFilesFromClient(dir);
#else
                if (!state.ProxyEnabled) InstallerService.RemoveProxyFilesFromClient(dir);
#endif
                state.LocalizationEnabled = true;
                state.Save(Suite);
                RefreshPanel(form, dir, state);
            });
    }

#if !NO_PROXY
    private static void ToggleProxy(StatusMascotForm form, string dir, SuiteState state)
    {
        var synced = state.ProxyEnabled && InstallerService.SyncProxyFilesToClient(Suite, dir, false);
        RunBusyAction(form, dir, state,
            synced ? "正在卸载透明代理…" : "正在注入透明代理…",
            synced ? "正在移除客户端代理文件（保留配置）…" : "正在同步透明代理 DLL 与插件…",
            () =>
            {
                if (synced)
                {
                    InstallerService.Kill("Antigravity");
                    form.SetStatus(MascotMood.Working, "正在移除代理文件…", "代理配置会保留，随时可以重新注入~", 55);
                    InstallerService.RemoveProxyFilesFromClient(dir);
                    state.ProxyEnabled = false;
                    state.Save(Suite);
                    RefreshPanel(form, dir, state);
                    return;
                }

                if (!File.Exists(ConfigPath()))
                {
                    var ok = PromptProxySetup(form);
                    if (ok != true && !File.Exists(ConfigPath()))
                    {
                        RefreshPanel(form, dir, state);
                        return;
                    }
                }

                InstallerService.Kill("Antigravity");
                form.SetStatus(MascotMood.Working, "正在注入透明代理…", "透明代理 DLL 注入中，网络马上畅通~", 55);
                // Flip state (and clear the legacy marker) before syncing, otherwise the sync sees ".proxy-disabled".
                state.ProxyEnabled = true;
                state.Save(Suite);
                InstallerService.SyncProxyFilesToClient(Suite, dir, true);
                RefreshPanel(form, dir, state);
            });
    }

    private static void EditProxy(StatusMascotForm form, string dir, SuiteState state)
    {
        if (PromptProxySetup(form) != true)
        {
            RefreshPanel(form, dir, state);
            return;
        }

        var enabled = !File.Exists(DisabledProxyPath());
        state.ProxyEnabled = enabled;
        state.Save(Suite);

        RunBusyAction(form, dir, state,
            enabled ? "正在应用代理设置…" : "正在停用透明代理…",
            enabled ? "正在同步新的代理配置到客户端…" : "正在移除客户端代理文件（保留原配置）…",
            () =>
            {
                InstallerService.Kill("Antigravity");
                form.SetStatus(MascotMood.Working, enabled ? "正在同步代理…" : "正在移除代理文件…", "马上就好~", 55);
                if (enabled) InstallerService.SyncProxyFilesToClient(Suite, dir, true);
                else InstallerService.RemoveProxyFilesFromClient(dir);
                RefreshPanel(form, dir, state);
            });
    }
#endif

    private static void TogglePrism(StatusMascotForm form, string dir, SuiteState state)
    {
        var installed = File.Exists(PrismManifest());
        RunBusyAction(form, dir, state,
            installed ? "正在卸载光学美化…" : "正在挂载光学美化…",
            installed ? "正在卸载 Obsidian Prism（保留配置）…" : "正在安装并校准 Obsidian Prism…",
            () =>
            {
                var exe = Path.Combine(dir, "Antigravity.exe");
                if (installed)
                {
                    InstallerService.Kill("Antigravity");
                    form.SetStatus(MascotMood.Working, "正在卸载 Prism…", "配置与壁纸会保留~", 50);
                    InstallerService.UninstallPrism(Suite, dir);
                    InstallerService.StripDebugPortFromOfficialShortcuts(exe);
                    state.PrismEnabled = false;
                    state.Save(Suite);
                }
                else
                {
                    form.SetStatus(MascotMood.Working, "正在挂载 Prism…", "正在建立目录联接~", 35);
                    InstallerService.EnsurePrismJunction(Suite);
                    form.SetStatus(MascotMood.Working, "正在安装 Prism…", "正在校准光学美化，稍等几秒！", 60);
                    InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");
                    InstallerService.RepairOfficialShortcuts(exe);
                    InstallerService.StartWatcher(Suite);
                    state.PrismEnabled = true;
                    state.Save(Suite);
                }
                RefreshPanel(form, dir, state);
            });
    }

    private static void RepairShortcut(StatusMascotForm form, string dir, SuiteState state)
    {
        RunBusyAction(form, dir, state, "正在修复快捷方式…", "正在确保桌面图标可直启~", () =>
        {
            form.SetStatus(MascotMood.Working, "正在修复快捷方式…", "正在写入官方快捷方式参数…", 55);
            var exe = Path.Combine(dir, "Antigravity.exe");
            if (state.PrismEnabled) InstallerService.RepairOfficialShortcuts(exe);
            else InstallerService.StripDebugPortFromOfficialShortcuts(exe);
            InstallerService.CreateSuiteShortcut(Suite);
            RefreshPanel(form, dir, state);
        });
    }

    /// <summary>
    /// Applies every enabled module, ensures the Prism junction and rewrites shortcuts.
    /// Shared by first-run setup and "Repair all" so patching logic exists in exactly one place.
    /// </summary>
    private static void ApplyPreferencesCore(StatusMascotForm form, string dir, SuiteState state)
    {
        state.Save(Suite); // normalizes the legacy ".proxy-disabled" marker
        InstallerService.EnsurePrismJunction(Suite);
        InstallerService.Kill("Antigravity");

        if (state.LocalizationEnabled)
        {
            form.SetStatus(MascotMood.Working, "正在重新注入汉化…", "正在写入中文补丁…", 35);
            if (!RunEngine($"--brand-title {state.BrandTitle} --no-kill", out var error))
                throw new InvalidOperationException(error);
#if !NO_PROXY
            if (!state.ProxyEnabled) InstallerService.RemoveProxyFilesFromClient(dir);
#endif
        }

#if NO_PROXY
        InstallerService.RemoveProxyFilesFromClient(dir);
#else
        if (state.ProxyEnabled)
        {
            form.SetStatus(MascotMood.Working, "正在同步透明代理…", "正在写入代理文件…", 60);
            InstallerService.SyncProxyFilesToClient(Suite, dir, true);
        }
        else
        {
            InstallerService.RemoveProxyFilesFromClient(dir);
        }
#endif

        var exe = Path.Combine(dir, "Antigravity.exe");
        if (state.PrismEnabled)
        {
            form.SetStatus(MascotMood.Working, "正在校准光学美化…", "正在检查 Prism 与守护进程~", 80);
            if (!File.Exists(PrismManifest()))
                InstallerService.RunPrism(Suite, "--install --silent --no-relaunch-prompt");
            InstallerService.RepairOfficialShortcuts(exe);
            InstallerService.StartWatcher(Suite);
        }
        else
        {
            InstallerService.StripDebugPortFromOfficialShortcuts(exe);
        }
        InstallerService.CreateSuiteShortcut(Suite);
    }

    private static void RepairAll(StatusMascotForm form, string dir, SuiteState state)
    {
        RunBusyAction(form, dir, state, "正在按偏好修复全部模块…", "正在重新校准汉化、代理与美化~", () =>
        {
            ApplyPreferencesCore(form, dir, state);

            form.SetStatus(MascotMood.Done, "全部修复完成！", "所有模块都已按你的偏好就绪~", 100);
            Thread.Sleep(1500);
            RefreshPanel(form, dir, state);
        });
    }

    private static void LaunchApp(StatusMascotForm form, string dir, SuiteState state)
    {
        try
        {
            if (state.PrismEnabled) InstallerService.StartWatcher(Suite);
            Launch(dir, state.PrismEnabled);
            form.Close();
        }
        catch (Exception ex)
        {
            form.ShowError("启动失败", ex.Message, Log, null, () => RefreshPanel(form, dir, state));
        }
    }

#if !NO_PROXY
    private static bool? PromptProxySetup(StatusMascotForm form)
    {
        if (form.IsDisposed) return null;
        try
        {
            var result = DialogResult.Cancel;
            form.Invoke(() =>
            {
                using var setup = new ProxySetupForm(Suite);
                result = setup.ShowDialog(form);
            });
            return result == DialogResult.OK;
        }
        catch (ObjectDisposedException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
#endif

    // ---- Snapshot & helpers ----

    private static PanelSnapshot BuildSnapshot(string dir, SuiteState state)
    {
        var prismInstalled = File.Exists(PrismManifest());
        var locInjected = Patched(dir);
        var shortcutReady = ShortcutReady(state.PrismEnabled);
#if NO_PROXY
        var needsRepair = locInjected != state.LocalizationEnabled ||
                          prismInstalled != state.PrismEnabled ||
                          !shortcutReady;

        return new PanelSnapshot(
            LocInjected: locInjected,
            LocPreferred: state.LocalizationEnabled,
            PrismInstalled: prismInstalled,
            PrismPreferred: state.PrismEnabled,
            ShortcutReady: shortcutReady,
            NeedsRepair: needsRepair);
#else
        var proxyInSync = InstallerService.SyncProxyFilesToClient(Suite, dir, false);
        var needsRepair = locInjected != state.LocalizationEnabled ||
                          proxyInSync != state.ProxyEnabled ||
                          prismInstalled != state.PrismEnabled ||
                          !shortcutReady;

        return new PanelSnapshot(
            LocInjected: locInjected,
            LocPreferred: state.LocalizationEnabled,
            ProxySynced: state.ProxyEnabled && proxyInSync,
            ProxyPreferred: state.ProxyEnabled,
            ProxySummary: InstallerService.GetProxySummary(Suite),
            PrismInstalled: prismInstalled,
            PrismPreferred: state.PrismEnabled,
            ShortcutReady: shortcutReady,
            NeedsRepair: needsRepair);
#endif
    }

    private static bool ShortcutReady(bool prism)
    {
        var link = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Antigravity.lnk");
        if (!File.Exists(link)) return false;
        if (!prism) return true;

        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(link);
            var target = (string)shortcut.TargetPath ?? "";
            var arguments = (string)shortcut.Arguments ?? "";
            return string.Equals(Path.GetFileName(target), "Antigravity.exe", StringComparison.OrdinalIgnoreCase) &&
                   arguments.Contains("--remote-debugging-port=0", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string NormalizeBrand(string? brand) =>
        brand is "english" or "hidden" or "translated" ? brand : "english";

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
