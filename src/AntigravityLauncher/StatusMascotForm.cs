using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;

namespace AntigravityLauncher;

internal enum MascotMood
{
    Working,
    Done,
    Alert,
}

internal enum ViewMode
{
    Progress,
    Alert,
    Notice,
    Panel,
}

#if NO_PROXY
internal sealed record PanelSnapshot(
    bool LocInjected,
    bool LocPreferred,
    bool PrismInstalled,
    bool PrismPreferred,
    bool ShortcutReady,
    bool NeedsRepair);
#else
internal sealed record PanelSnapshot(
    bool LocInjected,
    bool LocPreferred,
    bool ProxySynced,
    bool ProxyPreferred,
    string ProxySummary,
    bool PrismInstalled,
    bool PrismPreferred,
    bool ShortcutReady,
    bool NeedsRepair);
#endif

#if NO_PROXY
internal sealed record PanelActions(
    Action ToggleLocalization,
    Action TogglePrism,
    Action RepairShortcut,
    Action RepairAll,
    Action LaunchApp);
#else
internal sealed record PanelActions(
    Action ToggleLocalization,
    Action ToggleProxy,
    Action EditProxy,
    Action TogglePrism,
    Action RepairShortcut,
    Action RepairAll,
    Action LaunchApp);
#endif

/// <summary>Borderless mascot card that narrates the launch pipeline on a white signboard.</summary>
internal sealed class StatusMascotForm : Form
{
    private const int BaseWidth = 800;
    private const int BaseHeight = 450;

    private const double EntranceDurationMs = 260d;
    private const double ProgressEase = 0.22d;

#if NO_PROXY
    private const int PanelRowHeightBase = 52;
    private const int PanelRowStartYBase = 124;
#else
    private const int PanelRowHeightBase = 44;
    private const int PanelRowStartYBase = 122;
#endif
    private const int PanelLabelXBase = 338;
    private const int PanelLabelWidthBase = 76;
    private const int PanelStatusXBase = 420;
    private const int PanelButtonHeightBase = 28;
    private const int PanelSingleButtonWidthBase = 64;
    private const int PanelProxyEditWidthBase = 68;
    private const int PanelProxyToggleWidthBase = 64;
    private const int PanelButtonGapBase = 8;
    private const int PanelButtonRightInsetBase = 4;

#if NO_PROXY
    private static readonly string[] RowLabels = ["中文汉化", "光学美化", "快捷方式"];
#else
    private static readonly string[] RowLabels = ["中文汉化", "透明代理", "光学美化", "快捷方式"];
#endif

    private static readonly Color TitleColor = ColorTranslator.FromHtml("#1A1D2E");
    private static readonly Color BodyColor = ColorTranslator.FromHtml("#4B5270");
    private static readonly Color DividerColor = ColorTranslator.FromHtml("#E6E9F2");
    private static readonly Color AccentStart = Color.FromArgb(34, 211, 238);
    private static readonly Color AccentEnd = Color.FromArgb(139, 92, 246);

    private static readonly Color StatusGreen = ColorTranslator.FromHtml("#059669");
    private static readonly Color StatusGray = ColorTranslator.FromHtml("#6B7280");
    private static readonly Color StatusAmber = ColorTranslator.FromHtml("#D97706");
    private static readonly Color DotGreen = ColorTranslator.FromHtml("#10B981");
    private static readonly Color DotGray = ColorTranslator.FromHtml("#9CA3AF");
    private static readonly Color DotAmber = ColorTranslator.FromHtml("#F59E0B");
    private static readonly Color PillGreenBg = ColorTranslator.FromHtml("#ECFDF5");
    private static readonly Color PillAmberBg = ColorTranslator.FromHtml("#FFFBEB");

    private readonly Dictionary<MascotMood, Image> _mascots = new();

    private float _scale = 1f;
    private int _entranceSlidePx = 14;

    private Font _titleFont = null!;
    private Font _bodyFont = null!;
    private Font _noticeBodyFont = null!;
    private Font _percentFont = null!;
    private Font _buttonFont = null!;
    private Font _panelTitleFont = null!;
    private Font _panelLabelFont = null!;
    private Font _panelStatusFont = null!;
    private Font _panelButtonFont = null!;

    private readonly System.Windows.Forms.Timer _timer;
    private readonly Stopwatch _entranceClock = new();
    private readonly List<PillButton> _panelButtons = new();

    private readonly PillButton _logButton;
    private readonly PillButton _retryButton;
    private readonly PillButton _backButton;
    private readonly PillButton _closeButton;
    private readonly PillButton _confirmButton;

    private ViewMode _view = ViewMode.Progress;
    private MascotMood _mood = MascotMood.Working;
    private string _title = "正在启动…";
    private string _dialogue = "";
    private int _progress;
    private double _displayProgress;
    private string _logPath = "";
    private Action? _retry;
    private Action? _backToPanel;
    private Action? _noticeConfirm;
    private PanelSnapshot? _snapshot;
    private PanelActions? _panelActions;

    private bool _dragging;
    private Point _dragOffset;

    private bool _entranceStarted;
    private bool _entranceRunning;
    private Point _restPosition;

    public StatusMascotForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(18, 20, 32);
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        Opacity = 0d;

        _scale = DetectInitialScale();

        LoadMascots();
        CreateFonts();

        _logButton = new PillButton { Text = "打开日志", Primary = true, Font = _buttonFont };
        _retryButton = new PillButton { Text = "重试", Font = _buttonFont };
        _backButton = new PillButton { Text = "返回面板", Font = _buttonFont };
        _closeButton = new PillButton { Text = "关闭", Font = _buttonFont };
        _confirmButton = new PillButton { Text = "我知道了", Primary = true, Font = _buttonFont };

        _logButton.Click += (_, _) => OpenLog();
        _retryButton.Click += (_, _) => Retry();
        _backButton.Click += (_, _) => BackToPanel();
        _closeButton.Click += (_, _) => Close();
        _confirmButton.Click += (_, _) => ConfirmNotice();

        Controls.AddRange([_logButton, _retryButton, _backButton, _closeButton, _confirmButton]);
        HideActionButtons();

        _timer = new System.Windows.Forms.Timer { Interval = 16 };
        _timer.Tick += OnTimerTick;

        UpdateScaledLayout();

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && (_view == ViewMode.Alert || _view == ViewMode.Panel))
                Close();
        };
    }

    /// <summary>Thread-safe status update; safe to call from a background task.</summary>
    public void SetStatus(MascotMood mood, string title, string dialogue, int progress)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => SetStatus(mood, title, dialogue, progress)); } catch (InvalidOperationException) { }
            return;
        }

        _view = ViewMode.Progress;
        _mood = mood;
        _title = title;
        _dialogue = dialogue;
        _progress = Math.Clamp(progress, 0, 100);
        _retry = null;
        _backToPanel = null;
        _noticeConfirm = null;
        ClearPanelButtons();
        HideActionButtons();
        Invalidate();
    }

    /// <summary>Thread-safe alert view showing the exact failure plus action buttons.</summary>
    public void ShowError(string title, string detail, string logPath, Action? retry = null, Action? backToPanel = null)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ShowError(title, detail, logPath, retry, backToPanel)); } catch (InvalidOperationException) { }
            return;
        }

        _view = ViewMode.Alert;
        _mood = MascotMood.Alert;
        _title = title;
        _dialogue = detail;
        _progress = 0;
        _logPath = logPath;
        _retry = retry;
        _backToPanel = backToPanel;
        _noticeConfirm = null;
        ClearPanelButtons();
        HideActionButtons();

        _logButton.Visible = true;
        _closeButton.Visible = true;
        _retryButton.Visible = retry is not null;
        _backButton.Visible = backToPanel is not null;
        LayoutActionButtons();
        Invalidate();
    }

    /// <summary>Thread-safe notice/tutorial view with a single confirm action.</summary>
    public void ShowNotice(MascotMood mood, string title, string body, Action onConfirm)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ShowNotice(mood, title, body, onConfirm)); } catch (InvalidOperationException) { }
            return;
        }

        _view = ViewMode.Notice;
        _mood = mood;
        _title = title;
        _dialogue = body;
        _progress = 100;
        _displayProgress = 100;
        _noticeConfirm = onConfirm;
        _retry = null;
        _backToPanel = null;
        ClearPanelButtons();
        HideActionButtons();

        _confirmButton.Visible = true;
        LayoutActionButtons();
        Invalidate();
    }

    /// <summary>Thread-safe control panel view rendered inside the signboard content area.</summary>
    public void ShowPanel(PanelSnapshot snapshot, PanelActions actions)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ShowPanel(snapshot, actions)); } catch (InvalidOperationException) { }
            return;
        }

        _view = ViewMode.Panel;
        _snapshot = snapshot;
        _panelActions = actions;
        _mood = snapshot.NeedsRepair ? MascotMood.Alert : MascotMood.Done;
        _title = "Antigravity Suite";
        _dialogue = "";
        _retry = null;
        _backToPanel = null;
        _noticeConfirm = null;
        HideActionButtons();
        BuildPanelButtons(snapshot, actions);
        Invalidate();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        if (!_entranceStarted)
        {
            _entranceStarted = true;
            _restPosition = Location;
            Opacity = 0d;
            Top = _restPosition.Y + _entranceSlidePx;
            _entranceClock.Restart();
            _entranceRunning = true;
        }

        _timer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);

        var scale = Math.Max(1f, e.DeviceDpiNew / 96f);
        if (Math.Abs(scale - _scale) < 0.01f) return;

        _scale = scale;
        CreateFonts();
        _logButton.Font = _buttonFont;
        _retryButton.Font = _buttonFont;
        _backButton.Font = _buttonFont;
        _closeButton.Font = _buttonFont;
        _confirmButton.Font = _buttonFont;
        UpdateScaledLayout();

        if (_view == ViewMode.Panel && _snapshot is not null && _panelActions is not null)
            BuildPanelButtons(_snapshot, _panelActions);
        else if (_view == ViewMode.Alert || _view == ViewMode.Notice)
            LayoutActionButtons();

        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_mascots.TryGetValue(_mood, out var image))
            g.DrawImage(image, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));

        switch (_view)
        {
            case ViewMode.Panel:
                DrawPanel(g);
                break;
            case ViewMode.Notice:
                DrawNotice(g);
                break;
            case ViewMode.Alert:
                DrawAlert(g);
                break;
            default:
                DrawProgress(g);
                break;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            FinishEntrance();
            _dragging = true;
            _dragOffset = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging)
            Location = new Point(Location.X + e.X - _dragOffset.X, Location.Y + e.Y - _dragOffset.Y);
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragging = false;
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Tick -= OnTimerTick;
            _timer.Dispose();

            ClearPanelButtons();
            foreach (var image in _mascots.Values) image.Dispose();
            _mascots.Clear();
            _titleFont?.Dispose();
            _bodyFont?.Dispose();
            _noticeBodyFont?.Dispose();
            _percentFont?.Dispose();
            _buttonFont?.Dispose();
            _panelTitleFont?.Dispose();
            _panelLabelFont?.Dispose();
            _panelStatusFont?.Dispose();
            _panelButtonFont?.Dispose();
            Region = null;
        }
        base.Dispose(disposing);
    }

    // ---------------------------------------------------------------- scaling

    private int S(int v) => (int)Math.Round(v * _scale);

    private Rectangle SRect(int x, int y, int w, int h) => new(S(x), S(y), S(w), S(h));

    private Rectangle ContentBox => SRect(334, 78, 392, 294);

    private static float DetectInitialScale()
    {
        int dpi;
        try
        {
            using var screen = Graphics.FromHwnd(IntPtr.Zero);
            dpi = (int)Math.Round(screen.DpiX);
        }
        catch
        {
            dpi = 96;
        }

        return Math.Max(1f, dpi / 96f);
    }

    private void CreateFonts()
    {
        _titleFont?.Dispose();
        _bodyFont?.Dispose();
        _noticeBodyFont?.Dispose();
        _percentFont?.Dispose();
        _buttonFont?.Dispose();
        _panelTitleFont?.Dispose();
        _panelLabelFont?.Dispose();
        _panelStatusFont?.Dispose();
        _panelButtonFont?.Dispose();

        _titleFont = new Font("Microsoft YaHei UI", 19f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _bodyFont = new Font("Microsoft YaHei UI", 13.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        _noticeBodyFont = new Font("Microsoft YaHei UI", 13.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        _percentFont = new Font("Microsoft YaHei UI", 12f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _buttonFont = new Font("Microsoft YaHei UI", 13f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _panelTitleFont = new Font("Microsoft YaHei UI", 18f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _panelLabelFont = new Font("Microsoft YaHei UI", 14f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _panelStatusFont = new Font("Microsoft YaHei UI", 12.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        _panelButtonFont = new Font("Microsoft YaHei UI", 12f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    private void UpdateScaledLayout()
    {
        ClientSize = new Size(S(BaseWidth), S(BaseHeight));
        _entranceSlidePx = S(14);

        _logButton.Size = new Size(S(96), S(32));
        _retryButton.Size = new Size(S(72), S(32));
        _backButton.Size = new Size(S(88), S(32));
        _closeButton.Size = new Size(S(72), S(32));
        _confirmButton.Size = new Size(S(112), S(32));

        UpdateRoundedRegion();
    }

    // ------------------------------------------------------------------ timer

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing) return;

        if (_entranceRunning)
        {
            var t = Math.Clamp(_entranceClock.Elapsed.TotalMilliseconds / EntranceDurationMs, 0d, 1d);
            var eased = 1d - Math.Pow(1d - t, 3d);
            Opacity = eased;
            Top = _restPosition.Y + (int)Math.Round(_entranceSlidePx * (1d - eased));

            if (t >= 1d)
            {
                _entranceRunning = false;
                Opacity = 1d;
                Top = _restPosition.Y;
            }
        }

        var diff = _progress - _displayProgress;
        if (Math.Abs(diff) > 0.05d)
        {
            _displayProgress += diff * ProgressEase;
            if (Math.Abs(_progress - _displayProgress) < 0.4d)
                _displayProgress = _progress;
            if (_view == ViewMode.Progress)
                Invalidate();
        }
    }

    private void FinishEntrance()
    {
        if (!_entranceRunning) return;
        _entranceRunning = false;
        Opacity = 1d;
        if (_entranceStarted) Top = _restPosition.Y;
    }

    // ------------------------------------------------------------- progress UI

    private void DrawProgress(Graphics g)
    {
        DrawTitleAndBody(g, ContentBox.Bottom - S(50));

        var pct = Math.Clamp((int)Math.Round(_displayProgress), 0, 100);
        var barRect = new Rectangle(ContentBox.X, ContentBox.Bottom - S(18), ContentBox.Width, S(10));
        var percentRect = new Rectangle(ContentBox.Right - S(56), barRect.Y - S(24), S(56), S(18));
        TextRenderer.DrawText(g, $"{pct}%", _percentFont, percentRect, BodyColor,
            TextFormatFlags.Right | TextFormatFlags.NoPrefix);

        using var track = RoundedRect(barRect, barRect.Height / 2);
        using (var trackBrush = new SolidBrush(Color.FromArgb(226, 229, 240)))
            g.FillPath(trackBrush, track);

        var fillWidth = (int)Math.Round(barRect.Width * (pct / 100f));
        if (fillWidth > 1)
        {
            g.SetClip(track);
            using var gradient = new LinearGradientBrush(
                new Rectangle(barRect.X, barRect.Y, barRect.Width, barRect.Height),
                AccentStart, AccentEnd, LinearGradientMode.Horizontal);
            g.FillRectangle(gradient, new Rectangle(barRect.X, barRect.Y, fillWidth, barRect.Height));
            g.ResetClip();
        }
    }

    private void DrawAlert(Graphics g) => DrawTitleAndBody(g, ContentBox.Bottom - S(38));

    private void DrawNotice(Graphics g) => DrawTitleAndBody(g, ContentBox.Bottom - S(40), _noticeBodyFont, S(44));

    private void DrawTitleAndBody(Graphics g, int bodyBottom, Font? bodyFont = null, int? titleHeight = null)
    {
        var th = titleHeight ?? S(56);
        var box = ContentBox;

        var titleRect = new Rectangle(box.X, box.Y, box.Width, th);
        TextRenderer.DrawText(g, _title, _titleFont, titleRect, TitleColor,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        var bodyTop = box.Y + th + S(6);
        var bodyRect = new Rectangle(box.X, bodyTop, box.Width, Math.Max(0, bodyBottom - bodyTop));
        TextRenderer.DrawText(g, _dialogue, bodyFont ?? _bodyFont, bodyRect, BodyColor,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    // ---------------------------------------------------------------- panel UI

    private void DrawPanel(Graphics g)
    {
        if (_snapshot is null) return;

        var box = ContentBox;

        var headerRect = new Rectangle(box.X + S(4), box.Y, box.Width - S(8), S(34));
        TextRenderer.DrawText(g, "Antigravity Suite", _panelTitleFont, headerRect, TitleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        DrawOverallBadge(g, box);

        using var divider = new Pen(DividerColor);
        g.DrawLine(divider, box.X, S(115), box.Right, S(115));

        for (var i = 0; i < RowLabels.Length; i++)
            DrawPanelRow(g, i);

        g.DrawLine(divider, box.X, box.Bottom - S(46), box.Right, box.Bottom - S(46));
    }

    private void DrawOverallBadge(Graphics g, Rectangle box)
    {
        var needsRepair = _snapshot?.NeedsRepair ?? false;
        var text = needsRepair ? "● 需修复" : "● 全部就绪";
        var textColor = needsRepair ? StatusAmber : StatusGreen;
        var fillColor = needsRepair ? PillAmberBg : PillGreenBg;

        var measured = TextRenderer.MeasureText(g, text, _panelStatusFont, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        var pillHeight = S(24);
        var pillWidth = measured.Width + S(20);
        var pill = new Rectangle(box.Right - pillWidth, box.Y + (S(34) - pillHeight) / 2, pillWidth, pillHeight);

        using var path = RoundedRect(pill, pillHeight / 2);
        using var fill = new SolidBrush(fillColor);
        g.FillPath(fill, path);

        TextRenderer.DrawText(g, text, _panelStatusFont, pill, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private void DrawPanelRow(Graphics g, int index)
    {
        if (_snapshot is null) return;

        var rowY = S(PanelRowStartYBase + index * PanelRowHeightBase);
        var rowH = S(PanelRowHeightBase);
        var (_, text, textColor, dotColor) = DescribeRow(index, _snapshot);

        // Column 1 — label
        var labelRect = new Rectangle(S(PanelLabelXBase), rowY, S(PanelLabelWidthBase), rowH);
        TextRenderer.DrawText(g, RowLabels[index], _panelLabelFont, labelRect, TitleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Column 2 — status dot + concise text
        var dotSize = S(7);
        var dotX = S(PanelStatusXBase);
        var centerY = rowY + rowH / 2;
        using (var dotBrush = new SolidBrush(dotColor))
            g.FillEllipse(dotBrush, dotX, centerY - dotSize / 2f, dotSize, dotSize);

        var textLeft = dotX + dotSize + S(8);
        var textRight = RowFirstButtonX(index) - S(PanelButtonGapBase);
        var statusRect = new Rectangle(textLeft, rowY, Math.Max(0, textRight - textLeft), rowH);
        TextRenderer.DrawText(g, text, _panelStatusFont, statusRect, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private static (bool Active, string Text, Color TextColor, Color DotColor) DescribeRow(int index, PanelSnapshot s) => index switch
    {
        0 => s.LocInjected
            ? (true, "已注入", StatusGreen, DotGreen)
            : (false, "未注入", StatusGray, DotGray),
#if NO_PROXY
        1 => s.PrismInstalled
            ? (true, "已挂载", StatusGreen, DotGreen)
            : (false, "已卸载", StatusGray, DotGray),
        _ => s.ShortcutReady
            ? (true, "直启就绪", StatusGreen, DotGreen)
            : (false, "需修复", StatusAmber, DotAmber),
    };
#else
        1 => s.ProxySynced
            ? (true, DescribeProxy(s), StatusGreen, DotGreen)
            : (false, "已停用", StatusGray, DotGray),
        2 => s.PrismInstalled
            ? (true, "已挂载", StatusGreen, DotGreen)
            : (false, "已卸载", StatusGray, DotGray),
        _ => s.ShortcutReady
            ? (true, "直启就绪", StatusGreen, DotGreen)
            : (false, "需修复", StatusAmber, DotAmber),
    };

    private static string DescribeProxy(PanelSnapshot s)
    {
        var summary = (s.ProxySummary ?? "").Trim();
        if (summary.StartsWith("socks5 ", StringComparison.OrdinalIgnoreCase) ||
            summary.StartsWith("http ", StringComparison.OrdinalIgnoreCase))
        {
            var space = summary.IndexOf(' ');
            var rest = summary[(space + 1)..].Trim();
            var tail = rest.IndexOf(' ');
            if (tail > 0) rest = rest[..tail];
            if (rest.Length > 0) return rest;
        }
        return "已启用";
    }
#endif

    private static string ActionText(int index, PanelSnapshot s) => index switch
    {
        0 => s.LocInjected ? "卸载" : "注入",
#if NO_PROXY
        1 => s.PrismInstalled ? "卸载" : "挂载",
        _ => "修复",
#else
        1 => s.ProxySynced ? "卸载" : "注入",
        2 => s.PrismInstalled ? "卸载" : "挂载",
        _ => "修复",
#endif
    };

    private void BuildPanelButtons(PanelSnapshot snapshot, PanelActions actions)
    {
        ClearPanelButtons();
        SuspendLayout();

#if NO_PROXY
        AddPanelButton(ActionText(0, snapshot),
            RowButtonRect(0, S(PanelSingleButtonWidthBase), 0), !snapshot.LocInjected, actions.ToggleLocalization);

        AddPanelButton(ActionText(1, snapshot),
            RowButtonRect(1, S(PanelSingleButtonWidthBase), 0), !snapshot.PrismInstalled, actions.TogglePrism);

        AddPanelButton(ActionText(2, snapshot),
            RowButtonRect(2, S(PanelSingleButtonWidthBase), 0), !snapshot.ShortcutReady, actions.RepairShortcut);
#else
        AddPanelButton(ActionText(0, snapshot),
            RowButtonRect(0, S(PanelSingleButtonWidthBase), 0), !snapshot.LocInjected, actions.ToggleLocalization);

        AddPanelButton("改端口",
            RowButtonRect(1, S(PanelProxyEditWidthBase), S(PanelProxyToggleWidthBase + PanelButtonGapBase)),
            false, actions.EditProxy);
        AddPanelButton(ActionText(1, snapshot),
            RowButtonRect(1, S(PanelProxyToggleWidthBase), 0), !snapshot.ProxySynced, actions.ToggleProxy);

        AddPanelButton(ActionText(2, snapshot),
            RowButtonRect(2, S(PanelSingleButtonWidthBase), 0), !snapshot.PrismInstalled, actions.TogglePrism);

        AddPanelButton(ActionText(3, snapshot),
            RowButtonRect(3, S(PanelSingleButtonWidthBase), 0), !snapshot.ShortcutReady, actions.RepairShortcut);
#endif

        // Bottom centered bar: 112 + 112 + 82 + 12 + 12 = 330 (logical px)
        var barHeight = S(34);
        var barGap = S(12);
        var repairWidth = S(112);
        var launchWidth = S(112);
        var closeWidth = S(82);
        var barY = ContentBox.Bottom - S(38);
        var total = repairWidth + launchWidth + closeWidth + barGap * 2;
        var x = ContentBox.X + (ContentBox.Width - total) / 2;

        AddPanelButton("一键修复", new Rectangle(x, barY, repairWidth, barHeight), true, actions.RepairAll);
        x += repairWidth + barGap;
        AddPanelButton("启动软件", new Rectangle(x, barY, launchWidth, barHeight), false, actions.LaunchApp);
        x += launchWidth + barGap;
        AddPanelButton("关闭", new Rectangle(x, barY, closeWidth, barHeight), false, Close);

        ResumeLayout();
    }

    private void AddPanelButton(string text, Rectangle bounds, bool primary, Action onClick)
    {
        var button = new PillButton
        {
            Text = text,
            Primary = primary,
            Font = _panelButtonFont,
            Bounds = bounds,
        };
        button.Click += (_, _) => BeginInvoke(onClick);
        Controls.Add(button);
        _panelButtons.Add(button);
    }

    private void ClearPanelButtons()
    {
        if (_panelButtons.Count == 0) return;
        foreach (var button in _panelButtons)
        {
            Controls.Remove(button);
            button.Dispose();
        }
        _panelButtons.Clear();
    }

    private Rectangle RowButtonRect(int index, int width, int slotFromRight)
    {
        var rowY = S(PanelRowStartYBase + index * PanelRowHeightBase);
        var rowH = S(PanelRowHeightBase);
        var buttonH = S(PanelButtonHeightBase);
        var x = ContentBox.Right - S(PanelButtonRightInsetBase) - width - slotFromRight;
        return new Rectangle(x, rowY + (rowH - buttonH) / 2, width, buttonH);
    }

    private int RowFirstButtonX(int index)
    {
#if NO_PROXY
        return RowButtonRect(index, S(PanelSingleButtonWidthBase), 0).X;
#else
        return index == 1
            ? RowButtonRect(1, S(PanelProxyEditWidthBase), S(PanelProxyToggleWidthBase + PanelButtonGapBase)).X
            : RowButtonRect(index, S(PanelSingleButtonWidthBase), 0).X;
#endif
    }

    private void LayoutActionButtons()
    {
        if (_view == ViewMode.Notice)
        {
            _confirmButton.Location = new Point(
                ContentBox.X + (ContentBox.Width - _confirmButton.Width) / 2,
                ContentBox.Bottom - S(32));
            return;
        }

        var buttons = new List<Control>();
        if (_logButton.Visible) buttons.Add(_logButton);
        if (_retryButton.Visible) buttons.Add(_retryButton);
        if (_backButton.Visible) buttons.Add(_backButton);
        if (_closeButton.Visible) buttons.Add(_closeButton);
        if (buttons.Count == 0) return;

        var gap = S(10);
        var total = buttons.Sum(b => b.Width) + gap * (buttons.Count - 1);
        var x = ContentBox.X + (ContentBox.Width - total) / 2;
        var y = ContentBox.Bottom - S(32);
        foreach (var button in buttons)
        {
            button.Location = new Point(x, y);
            x += button.Width + gap;
        }
    }

    private void HideActionButtons() =>
        _logButton.Visible = _retryButton.Visible = _backButton.Visible =
        _closeButton.Visible = _confirmButton.Visible = false;

    private void Retry()
    {
        var retry = _retry;
        _retry = null;
        _backToPanel = null;
        HideActionButtons();
        SetStatus(MascotMood.Working, "重新检查中…", "正在重新尝试，请稍候喵~", 2);
        retry?.Invoke();
    }

    private void BackToPanel()
    {
        var back = _backToPanel;
        _backToPanel = null;
        HideActionButtons();
        back?.Invoke();
    }

    private void ConfirmNotice()
    {
        var confirm = _noticeConfirm;
        _noticeConfirm = null;
        HideActionButtons();
        confirm?.Invoke();
    }

    private void OpenLog()
    {
        try
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            if (!File.Exists(_logPath)) File.WriteAllText(_logPath, "");
            Process.Start(new ProcessStartInfo(_logPath) { UseShellExecute = true })?.Dispose();
        }
        catch { }
    }

    private void UpdateRoundedRegion()
    {
        using var path = RoundedRect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), S(28));
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    private void LoadMascots()
    {
        foreach (var mood in Enum.GetValues<MascotMood>())
        {
            var file = mood switch
            {
                MascotMood.Working => "mascot_working.png",
                MascotMood.Done => "mascot_done.png",
                _ => "mascot_alert.png",
            };
            _mascots[mood] = LoadMascot(file);
        }
    }

    private static Image LoadMascot(string file)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var expected = $"{typeof(StatusMascotForm).Namespace}.Assets.{file}";
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.Equals(expected, StringComparison.OrdinalIgnoreCase))
                   ?? assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + file, StringComparison.OrdinalIgnoreCase));
        if (name is null) return new Bitmap(BaseWidth, BaseHeight);

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null) return new Bitmap(BaseWidth, BaseHeight);
        using var source = Image.FromStream(stream);
        return new Bitmap(source);
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        if (diameter <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class PillButton : Button
    {
        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        public bool Primary { get; init; }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            using var path = RoundedRect(new Rectangle(0, 0, Width, Height), Height / 2);
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = RoundedRect(rect, rect.Height / 2);

            if (Primary)
            {
                using var gradient = new LinearGradientBrush(
                    new Rectangle(0, 0, Math.Max(Width, 1), Math.Max(Height, 1)),
                    AccentStart, AccentEnd, LinearGradientMode.Horizontal);
                g.FillPath(gradient, path);
            }
            else
            {
                using var fill = new SolidBrush(Color.FromArgb(236, 239, 249));
                using var border = new Pen(Color.FromArgb(203, 208, 230));
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            TextRenderer.DrawText(g, Text, Font, rect, Primary ? Color.White : TitleColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
