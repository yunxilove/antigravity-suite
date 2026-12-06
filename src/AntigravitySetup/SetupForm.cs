using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AntigravitySetup
{
    internal sealed class SetupForm : Form
    {
        private const string PayloadResourceName = "AntigravitySuite.payload.zip";
        private const string PayloadRootPrefix = "AntigravitySuite/";
        private const string PayloadSkipPrefix = "!便携版中的内容不可以删除/";

        private static readonly Color CardColor = ColorTranslator.FromHtml("#F6F8FC");
        private static readonly Color TextColor = ColorTranslator.FromHtml("#1B2236");
        private static readonly Color MutedColor = ColorTranslator.FromHtml("#5A647E");
        private static readonly Color AccentColor = ColorTranslator.FromHtml("#6A5AE0");
        private static readonly Color AccentHoverColor = ColorTranslator.FromHtml("#5B4BD0");
        private static readonly Color BorderColor = ColorTranslator.FromHtml("#E2E8F0");
        private static readonly Color DangerColor = ColorTranslator.FromHtml("#C0392B");
        private static readonly Color SuccessColor = ColorTranslator.FromHtml("#1E8E5A");
        private static readonly Color HintColor = ColorTranslator.FromHtml("#8A93A8");

        private readonly string _prefillDir;

        private float _scale;
        private int _lastReportedPercent;
        private bool _installing;
        private bool _completed;

        private TextBox _txtDir;
        private Button _btnBrowse;
        private Button _btnInstall;
        private Button _btnCancel;
        private CheckBox _chkLaunch;
        private ProgressBar _progress;
        private Label _lblStatus;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public SetupForm(string prefillDir)
        {
            _prefillDir = prefillDir == null ? "" : prefillDir;

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Antigravity Suite 安装向导";
            BackColor = CardColor;
            DoubleBuffered = true;

            InitializeScale();

            ClientSize = new Size(S(640), S(390));
            Font = new Font("Microsoft YaHei UI", Sf(14f), FontStyle.Regular, GraphicsUnit.Pixel);

            TrySetWindowIcon();
            BuildUi();
        }

        #region DPI helpers

        private int S(int px)
        {
            return (int)Math.Round(px * _scale);
        }

        private float Sf(float px)
        {
            return px * _scale;
        }

        private void InitializeScale()
        {
            float dpi = 96f;

            try
            {
                IntPtr hwnd = this.Handle;
                uint value = GetDpiForWindow(hwnd);
                if (value >= 48 && value <= 480)
                {
                    dpi = value;
                }
            }
            catch (Exception)
            {
                dpi = 0f;
            }

            if (dpi < 48f || dpi > 480f)
            {
                try
                {
                    using (Graphics g = CreateGraphics())
                    {
                        dpi = g.DpiX;
                    }
                }
                catch (Exception)
                {
                    dpi = 96f;
                }
            }

            if (dpi <= 0f)
            {
                dpi = 96f;
            }

            _scale = dpi / 96f;
        }

        private Font MakeFont(float pixelSize, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", Sf(pixelSize), style, GraphicsUnit.Pixel);
        }

        #endregion

        #region UI construction

        private void TrySetWindowIcon()
        {
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null)
                {
                    this.Icon = icon;
                }
            }
            catch (Exception)
            {
                // Icon is optional; never block the installer for it.
            }
        }

        private Image LoadMascotImage()
        {
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream stream = assembly.GetManifestResourceStream("AntigravitySuite.mascot.png"))
                {
                    if (stream == null)
                    {
                        return null;
                    }

                    using (Image image = Image.FromStream(stream))
                    {
                        return new Bitmap(image);
                    }
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private void BuildUi()
        {
            Panel header = new Panel();
            header.BackColor = Color.White;
            header.Location = new Point(0, 0);
            header.Size = new Size(ClientSize.Width, S(110));
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(BorderColor))
                {
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
                }
            };
            Controls.Add(header);

            MascotBox mascot = new MascotBox();
            mascot.MascotImage = LoadMascotImage();
            mascot.Location = new Point(S(24), S(15));
            mascot.Size = new Size(S(80), S(80));
            header.Controls.Add(mascot);

            Label title = new Label();
            title.AutoSize = true;
            title.Text = "Antigravity Suite 安装向导";
            title.ForeColor = TextColor;
            title.Font = MakeFont(24f, FontStyle.Bold);
            title.Location = new Point(S(124), S(22));
            header.Controls.Add(title);

            Label subtitle = new Label();
            subtitle.AutoSize = true;
#if NO_PROXY
            subtitle.Text = "纯净二合一版（无透明代理）· 安装完成后可删除本安装包";
#else
            subtitle.Text = "三合一桌面端套件 · 安装完成后可删除本安装包";
#endif
            subtitle.ForeColor = MutedColor;
            subtitle.Font = MakeFont(13f, FontStyle.Regular);
            subtitle.Location = new Point(S(126), S(64));
            header.Controls.Add(subtitle);

            Label section = new Label();
            section.AutoSize = true;
            section.Text = "安装目录";
            section.ForeColor = TextColor;
            section.Font = MakeFont(14f, FontStyle.Bold);
            section.Location = new Point(S(24), S(124));
            Controls.Add(section);

            _txtDir = new TextBox();
            _txtDir.Font = MakeFont(14f, FontStyle.Regular);
            _txtDir.BackColor = Color.White;
            _txtDir.ForeColor = TextColor;
            _txtDir.BorderStyle = BorderStyle.FixedSingle;
            _txtDir.Location = new Point(S(24), S(148));
            _txtDir.Size = new Size(S(464), S(30));
            _txtDir.Text = string.IsNullOrWhiteSpace(_prefillDir) ? @"C:\AntigravitySuite" : _prefillDir.Trim();
            Controls.Add(_txtDir);

            _btnBrowse = new Button();
            _btnBrowse.Text = "浏览…";
            _btnBrowse.Font = MakeFont(14f, FontStyle.Regular);
            _btnBrowse.FlatStyle = FlatStyle.Flat;
            _btnBrowse.UseVisualStyleBackColor = false;
            _btnBrowse.BackColor = Color.White;
            _btnBrowse.ForeColor = TextColor;
            _btnBrowse.FlatAppearance.BorderColor = BorderColor;
            _btnBrowse.FlatAppearance.BorderSize = 1;
            _btnBrowse.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#EEF2F9");
            _btnBrowse.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#E2E8F0");
            _btnBrowse.Location = new Point(S(500), S(148));
            _btnBrowse.Size = new Size(S(116), S(30));
            _btnBrowse.Click += OnBrowseClick;
            Controls.Add(_btnBrowse);

            Label hint = new Label();
            hint.AutoSize = true;
            hint.Text = "支持覆盖升级：已有的账号配置、壁纸与缓存会被自动保留。";
            hint.ForeColor = HintColor;
            hint.Font = MakeFont(12f, FontStyle.Regular);
            hint.Location = new Point(S(24), S(184));
            Controls.Add(hint);

            _chkLaunch = new CheckBox();
            _chkLaunch.Text = "安装完成后立即打开控制面板并自动完成注入";
            _chkLaunch.Checked = true;
            _chkLaunch.AutoSize = true;
            _chkLaunch.BackColor = CardColor;
            _chkLaunch.ForeColor = TextColor;
            _chkLaunch.Font = MakeFont(13.5f, FontStyle.Regular);
            _chkLaunch.Location = new Point(S(22), S(212));
            Controls.Add(_chkLaunch);

            _progress = new ProgressBar();
            _progress.Minimum = 0;
            _progress.Maximum = 100;
            _progress.Value = 0;
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Location = new Point(S(24), S(248));
            _progress.Size = new Size(S(592), S(12));
            Controls.Add(_progress);

            _lblStatus = new Label();
            _lblStatus.AutoSize = false;
            _lblStatus.Text = "准备就绪，请选择安装目录";
            _lblStatus.ForeColor = MutedColor;
            _lblStatus.Font = MakeFont(13f, FontStyle.Regular);
            _lblStatus.TextAlign = ContentAlignment.TopLeft;
            _lblStatus.Location = new Point(S(24), S(268));
            _lblStatus.Size = new Size(S(592), S(44));
            Controls.Add(_lblStatus);

            _btnInstall = new Button();
            _btnInstall.Text = "开始安装";
            _btnInstall.Font = MakeFont(14f, FontStyle.Bold);
            _btnInstall.FlatStyle = FlatStyle.Flat;
            _btnInstall.UseVisualStyleBackColor = false;
            _btnInstall.BackColor = AccentColor;
            _btnInstall.ForeColor = Color.White;
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.FlatAppearance.MouseOverBackColor = AccentHoverColor;
            _btnInstall.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#4F3FBE");
            _btnInstall.Location = new Point(S(388), S(328));
            _btnInstall.Size = new Size(S(132), S(38));
            _btnInstall.Click += OnInstallClick;
            Controls.Add(_btnInstall);

            _btnCancel = new Button();
            _btnCancel.Text = "取消";
            _btnCancel.Font = MakeFont(14f, FontStyle.Regular);
            _btnCancel.FlatStyle = FlatStyle.Flat;
            _btnCancel.UseVisualStyleBackColor = false;
            _btnCancel.BackColor = Color.White;
            _btnCancel.ForeColor = TextColor;
            _btnCancel.FlatAppearance.BorderColor = BorderColor;
            _btnCancel.FlatAppearance.BorderSize = 1;
            _btnCancel.FlatAppearance.MouseOverBackColor = ColorTranslator.FromHtml("#EEF2F9");
            _btnCancel.FlatAppearance.MouseDownBackColor = ColorTranslator.FromHtml("#E2E8F0");
            _btnCancel.Location = new Point(S(532), S(328));
            _btnCancel.Size = new Size(S(84), S(38));
            _btnCancel.Click += OnCancelClick;
            Controls.Add(_btnCancel);

            AcceptButton = _btnInstall;
            CancelButton = _btnCancel;
        }

        #endregion

        #region Header mascot

        private sealed class MascotBox : Control
        {
            private Image _mascotImage;

            public MascotBox()
            {
                SetStyle(
                    ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.UserPaint |
                    ControlStyles.ResizeRedraw |
                    ControlStyles.SupportsTransparentBackColor,
                    true);
                BackColor = Color.Transparent;
            }

            public Image MascotImage
            {
                get { return _mascotImage; }
                set
                {
                    _mascotImage = value;
                    Invalidate();
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                Rectangle bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
                int radius = Math.Max(6, Width / 6);

                using (GraphicsPath path = CreateRoundRect(bounds, radius))
                {
                    using (SolidBrush background = new SolidBrush(Color.White))
                    {
                        g.FillPath(background, path);
                    }

                    using (Pen border = new Pen(BorderColor, Math.Max(1f, Width / 64f)))
                    {
                        g.DrawPath(border, path);
                    }

                    GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(path);

                        if (_mascotImage != null)
                        {
                            int pad = Math.Max(4, Width / 10);
                            Rectangle target = new Rectangle(
                                pad,
                                pad,
                                Math.Max(1, Width - pad * 2),
                                Math.Max(1, Height - pad * 2));

                            float ratio = Math.Min(
                                (float)target.Width / _mascotImage.Width,
                                (float)target.Height / _mascotImage.Height);
                            int drawWidth = Math.Max(1, (int)Math.Round(_mascotImage.Width * ratio));
                            int drawHeight = Math.Max(1, (int)Math.Round(_mascotImage.Height * ratio));
                            Rectangle drawBounds = new Rectangle(
                                target.X + (target.Width - drawWidth) / 2,
                                target.Y + (target.Height - drawHeight) / 2,
                                drawWidth,
                                drawHeight);

                            g.DrawImage(_mascotImage, drawBounds);
                        }
                        else
                        {
                            using (Font font = new Font(
                                "Microsoft YaHei UI",
                                Math.Max(10f, Height * 0.30f),
                                FontStyle.Bold,
                                GraphicsUnit.Pixel))
                            using (SolidBrush brush = new SolidBrush(AccentColor))
                            using (StringFormat format = new StringFormat())
                            {
                                format.Alignment = StringAlignment.Center;
                                format.LineAlignment = StringAlignment.Center;
                                g.DrawString("AG", font, brush, new RectangleF(0, 0, Width, Height), format);
                            }
                        }
                    }
                    finally
                    {
                        g.Restore(state);
                    }
                }
            }

            private static GraphicsPath CreateRoundRect(Rectangle bounds, int radius)
            {
                GraphicsPath path = new GraphicsPath();

                if (radius <= 0)
                {
                    path.AddRectangle(bounds);
                    return path;
                }

                int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
                path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
                path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
                return path;
            }
        }

        #endregion

        #region UI events

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "请选择 Antigravity Suite 的安装位置";
                dialog.ShowNewFolderButton = true;

                string current = _txtDir.Text.Trim().Trim('"');
                if (current.Length > 0)
                {
                    try
                    {
                        string full = Path.GetFullPath(current);
                        if (Directory.Exists(full))
                        {
                            dialog.SelectedPath = full;
                        }
                        else
                        {
                            string parent = Path.GetDirectoryName(full);
                            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                            {
                                dialog.SelectedPath = parent;
                            }
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore pre-selection problems; the dialog still works.
                    }
                }

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                string selected = dialog.SelectedPath;
                if (string.IsNullOrEmpty(selected))
                {
                    return;
                }

                string trimmed = selected.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string leaf = Path.GetFileName(trimmed);
                if (!string.Equals(leaf, "AntigravitySuite", StringComparison.OrdinalIgnoreCase))
                {
                    selected = Path.Combine(selected, "AntigravitySuite");
                }

                _txtDir.Text = selected;
                _txtDir.Focus();
                _txtDir.SelectionStart = _txtDir.Text.Length;
            }
        }

        private void OnCancelClick(object sender, EventArgs e)
        {
            if (_installing)
            {
                return;
            }

            Close();
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            if (_completed)
            {
                Close();
                return;
            }

            if (_installing)
            {
                return;
            }

            string error = ValidateInstallDir(_txtDir.Text);
            if (error != null)
            {
                ShowValidationError(error);
                return;
            }

            string installRoot;
            try
            {
                installRoot = Path.GetFullPath(_txtDir.Text.Trim().Trim('"'));
            }
            catch (Exception)
            {
                ShowValidationError("安装目录格式不正确。");
                return;
            }

            BeginInstall(installRoot);
        }

        private void ShowValidationError(string message)
        {
            _lblStatus.ForeColor = DangerColor;
            _lblStatus.Text = message;
            _txtDir.Focus();
            MessageBox.Show(this, message, "安装目录无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        #endregion

        #region Validation

        private static string ValidateInstallDir(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "请选择安装目录。";
            }

            string path = raw.Trim().Trim('"');
            if (path.Length == 0)
            {
                return "请选择安装目录。";
            }

            if (path.EndsWith(":", StringComparison.Ordinal))
            {
                return "不能直接安装到磁盘根目录，请改用子目录。";
            }

            char[] invalidChars = Path.GetInvalidPathChars();
            if (path.IndexOfAny(invalidChars) >= 0)
            {
                return "安装目录包含非法字符。";
            }

            if (!Path.IsPathRooted(path))
            {
                return "请输入完整的绝对路径，例如 D:\\AntigravitySuite。";
            }

            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return "安装目录格式不正确。";
            }

            string trimmedFull = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root))
            {
                string trimmedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(trimmedFull, trimmedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return "不能直接安装到磁盘根目录，请改用子目录。";
                }
            }

            string windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string[] guarded = new string[] { windowsDir, systemDir };

            for (int i = 0; i < guarded.Length; i++)
            {
                if (string.IsNullOrEmpty(guarded[i]))
                {
                    continue;
                }

                string guardedFull;
                try
                {
                    guardedFull = Path.GetFullPath(guarded[i]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                catch (Exception)
                {
                    continue;
                }

                if (string.Equals(trimmedFull, guardedFull, StringComparison.OrdinalIgnoreCase) ||
                    trimmedFull.StartsWith(guardedFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return "不能安装到 Windows 系统目录，请更换目录。";
                }
            }

            try
            {
                Directory.CreateDirectory(full);

                string probe = Path.Combine(full, ".antigravity_write_test_" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream stream = new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.WriteByte(0);
                }
                File.Delete(probe);
            }
            catch (UnauthorizedAccessException)
            {
                return "没有写入权限，请更换目录或以管理员身份运行安装程序。";
            }
            catch (IOException)
            {
                return "该目录无法写入，请更换目录后重试。";
            }
            catch (Exception ex)
            {
                return "无法使用该目录：" + ex.Message;
            }

            return null;
        }

        #endregion

        #region Installation

        private void BeginInstall(string installRoot)
        {
            _installing = true;
            _completed = false;
            _lastReportedPercent = -1;
            _progress.Value = 0;
            _lblStatus.ForeColor = MutedColor;
            _lblStatus.Text = "正在准备安装…";
            SetInputsEnabled(false);
            _btnInstall.Text = "安装中…";

            Thread worker = new Thread(delegate() { InstallWorker(installRoot); });
            worker.IsBackground = true;
            worker.Start();
        }

        private void InstallWorker(string installRoot)
        {
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();

                using (Stream stream = assembly.GetManifestResourceStream(PayloadResourceName))
                {
                    if (stream == null)
                    {
                        throw new InvalidOperationException("安装包缺少内置资源 " + PayloadResourceName);
                    }

                    using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                    {
                        int total = CountExtractableEntries(archive);
                        if (total <= 0)
                        {
                            throw new InvalidOperationException("内置安装包为空或格式不正确。");
                        }

                        string rootFull = Path.GetFullPath(installRoot);
                        string rootWithSeparator = rootFull + Path.DirectorySeparatorChar;
                        int done = 0;

                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string relativePath = NormalizeRelativePath(entry.FullName);
                            if (relativePath == null)
                            {
                                continue;
                            }

                            string destination = Path.Combine(rootFull, relativePath);
                            string destinationFull = Path.GetFullPath(destination);

                            if (!destinationFull.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new InvalidOperationException("安装包包含非法路径：" + entry.FullName);
                            }

                            done++;

                            if (ShouldPreserveExisting(relativePath) && File.Exists(destinationFull))
                            {
                                ReportProgress(done, total, relativePath);
                                continue;
                            }

                            string directory = Path.GetDirectoryName(destinationFull);
                            if (!string.IsNullOrEmpty(directory))
                            {
                                Directory.CreateDirectory(directory);
                            }

                            entry.ExtractToFile(destinationFull, true);
                            ReportProgress(done, total, relativePath);
                        }
                    }
                }

#if NO_PROXY
                try
                {
                    string proxyConfigDir = Path.Combine(installRoot, "cn", "proxy_config");
                    if (Directory.Exists(proxyConfigDir))
                    {
                        Directory.Delete(proxyConfigDir, true);
                    }
                }
                catch (Exception)
                {
                    // The proxy module is disabled; leftover proxy files never block installation.
                }
#endif

                Post(delegate()
                {
                    _progress.Value = 95;
                    _lblStatus.ForeColor = MutedColor;
                    _lblStatus.Text = "正在完成安装并创建快捷方式…";
                });

                string launcherPath = Path.Combine(installRoot, "AntigravityLauncher.exe");
                if (File.Exists(launcherPath))
                {
                    ProcessStartInfo finalizeInfo = new ProcessStartInfo(
                        launcherPath,
                        "--finalize-install --silent");
                    finalizeInfo.UseShellExecute = false;
                    finalizeInfo.CreateNoWindow = true;
                    finalizeInfo.WorkingDirectory = installRoot;

                    using (Process process = Process.Start(finalizeInfo))
                    {
                        if (process != null)
                        {
                            process.WaitForExit();
                        }
                    }
                }

                Post(delegate() { OnInstallCompleted(installRoot); });
            }
            catch (Exception ex)
            {
                Post(delegate() { OnInstallFailed(ex); });
            }
        }

        private static int CountExtractableEntries(ZipArchive archive)
        {
            int count = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (NormalizeRelativePath(entry.FullName) != null)
                {
                    count++;
                }
            }
            return count;
        }

        private static string NormalizeRelativePath(string entryFullName)
        {
            if (string.IsNullOrEmpty(entryFullName))
            {
                return null;
            }

            string name = entryFullName.Replace('\\', '/');

            if (name.StartsWith(PayloadRootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(PayloadRootPrefix.Length);
            }
            else if (string.Equals(name.TrimEnd('/'), "AntigravitySuite", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (name.Length == 0)
            {
                return null;
            }

            if (name.EndsWith("/", StringComparison.Ordinal))
            {
                return null;
            }

            if (name.StartsWith(PayloadSkipPrefix, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, PayloadSkipPrefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            name = name.Replace('/', '\\').TrimStart('\\');
            if (name.Length == 0)
            {
                return null;
            }

            return name;
        }

        private static bool ShouldPreserveExisting(string relativePath)
        {
            string path = relativePath.Replace('/', '\\').TrimStart('\\');

            if (string.Equals(path, "suite-state.json", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(path, "asar-cache.txt", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

#if !NO_PROXY
            if (string.Equals(path, @"cn\proxy_config\config.json", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
#endif

            if (string.Equals(path, @"prism\config.json", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (path.StartsWith(@"prism\wallpapers\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        private void ReportProgress(int done, int total, string relativePath)
        {
            int percent = total <= 0 ? 0 : (int)Math.Floor(90.0 * done / total);
            if (percent < 0)
            {
                percent = 0;
            }
            if (percent > 90)
            {
                percent = 90;
            }

            if (percent == _lastReportedPercent)
            {
                return;
            }

            _lastReportedPercent = percent;

            string fileName = relativePath;
            int value = percent;

            Post(delegate()
            {
                _progress.Value = value;
                _lblStatus.ForeColor = MutedColor;
                _lblStatus.Text = "正在释放：" + fileName;
            });
        }

        private void OnInstallCompleted(string installRoot)
        {
            _installing = false;
            _completed = true;
            _progress.Value = 100;
            SetInputsEnabled(true);
            _btnInstall.Enabled = true;
            _btnInstall.Text = "完成";
            _btnCancel.Visible = false;

            if (_chkLaunch.Checked)
            {
                string launcherPath = Path.Combine(installRoot, "AntigravityLauncher.exe");
                try
                {
                    ProcessStartInfo launchInfo = new ProcessStartInfo(launcherPath);
                    launchInfo.UseShellExecute = true;
                    launchInfo.WorkingDirectory = installRoot;
                    Process.Start(launchInfo);

                    _lblStatus.ForeColor = SuccessColor;
                    _lblStatus.Text = "安装完成，正在启动控制面板…";
                    Close();
                }
                catch (Exception ex)
                {
                    _lblStatus.ForeColor = DangerColor;
                    _lblStatus.Text = "安装完成，但无法自动启动控制面板：" + ex.Message;
                }
            }
            else
            {
                _lblStatus.ForeColor = SuccessColor;
                _lblStatus.Text = "安装完成！桌面已创建快捷方式，本安装包已可安全删除。";
            }
        }

        private void OnInstallFailed(Exception ex)
        {
            _installing = false;
            _completed = false;
            SetInputsEnabled(true);
            _btnInstall.Enabled = true;
            _btnInstall.Text = "开始安装";

            string message = ex is UnauthorizedAccessException
                ? "没有权限写入目标目录，请更换目录或以管理员身份运行。"
                : ex.Message;

            _lblStatus.ForeColor = DangerColor;
            _lblStatus.Text = "安装失败：" + message;

            MessageBox.Show(
                this,
                "安装失败：" + Environment.NewLine + message,
                "Antigravity Suite",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        private void SetInputsEnabled(bool enabled)
        {
            _txtDir.Enabled = enabled;
            _btnBrowse.Enabled = enabled;
            _chkLaunch.Enabled = enabled;
            _btnCancel.Enabled = enabled;
            _btnInstall.Enabled = enabled;
        }

        private void Post(MethodInvoker action)
        {
            if (IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke(action);
            }
            catch (ObjectDisposedException)
            {
                // Form already disposed.
            }
            catch (InvalidOperationException)
            {
                // Form is shutting down.
            }
        }

        #endregion

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing)
            {
                e.Cancel = true;
                MessageBox.Show(
                    this,
                    "正在安装，请稍候…",
                    "Antigravity Suite",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            base.OnFormClosing(e);
        }
    }
}
