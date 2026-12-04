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

/// <summary>Borderless mascot card that narrates the launch pipeline on a white signboard.</summary>
internal sealed class StatusMascotForm : Form
{
    private const int CardWidth = 800;
    private const int CardHeight = 450;
    private static readonly Rectangle BoardBox = new(330, 82, 390, 280);
    private static readonly Rectangle ContentBox = new(356, 104, 338, 234);

    private static readonly Color TitleColor = ColorTranslator.FromHtml("#1A1D2E");
    private static readonly Color BodyColor = ColorTranslator.FromHtml("#4B5270");
    private static readonly Color AccentStart = Color.FromArgb(34, 211, 238);
    private static readonly Color AccentEnd = Color.FromArgb(139, 92, 246);

    private readonly Dictionary<MascotMood, Image> _mascots = new();
    private readonly Font _titleFont = new("Microsoft YaHei UI", 15f, FontStyle.Bold);
    private readonly Font _bodyFont = new("Microsoft YaHei UI", 11f);
    private readonly Font _percentFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private readonly Font _buttonFont = new("Microsoft YaHei UI", 9.5f, FontStyle.Bold);

    private readonly PillButton _logButton;
    private readonly PillButton _retryButton;
    private readonly PillButton _closeButton;

    private MascotMood _mood = MascotMood.Working;
    private string _title = "正在启动…";
    private string _dialogue = "";
    private int _progress;
    private string _logPath = "";
    private Action? _retry;
    private bool _dragging;
    private Point _dragOffset;

    public StatusMascotForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(CardWidth, CardHeight);
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(18, 20, 32);
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;

        LoadMascots();

        _logButton = new PillButton { Text = "打开日志", Primary = true, Font = _buttonFont, Size = new Size(108, 32) };
        _retryButton = new PillButton { Text = "重试", Font = _buttonFont, Size = new Size(78, 32) };
        _closeButton = new PillButton { Text = "关闭", Font = _buttonFont, Size = new Size(78, 32) };
        _logButton.Click += (_, _) => OpenLog();
        _retryButton.Click += (_, _) => Retry();
        _closeButton.Click += (_, _) => Close();
        Controls.AddRange([_logButton, _retryButton, _closeButton]);
        HideActionButtons();

        UpdateRoundedRegion();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && _mood == MascotMood.Alert) Close(); };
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
        _mood = mood;
        _title = title;
        _dialogue = dialogue;
        _progress = Math.Clamp(progress, 0, 100);
        _retry = null;
        HideActionButtons();
        Invalidate();
    }

    /// <summary>Thread-safe alert view showing the exact failure plus action buttons.</summary>
    public void ShowError(string title, string detail, string logPath, Action? retry = null)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(() => ShowError(title, detail, logPath, retry)); } catch (InvalidOperationException) { }
            return;
        }
        _mood = MascotMood.Alert;
        _title = title;
        _dialogue = detail;
        _progress = 0;
        _logPath = logPath;
        _retry = retry;
        _logButton.Visible = true;
        _closeButton.Visible = true;
        _retryButton.Visible = retry is not null;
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

        DrawBoardContent(g);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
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
            foreach (var image in _mascots.Values) image.Dispose();
            _mascots.Clear();
            _titleFont.Dispose();
            _bodyFont.Dispose();
            _percentFont.Dispose();
            _buttonFont.Dispose();
            Region = null;
        }
        base.Dispose(disposing);
    }

    private void DrawBoardContent(Graphics g)
    {
        var titleRect = new Rectangle(ContentBox.X, ContentBox.Y, ContentBox.Width, 56);
        TextRenderer.DrawText(g, _title, _titleFont, titleRect, TitleColor,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        var bodyTop = ContentBox.Y + 62;
        var bodyBottom = _mood == MascotMood.Alert ? ContentBox.Bottom - 38 : ContentBox.Bottom - 50;
        var bodyRect = new Rectangle(ContentBox.X, bodyTop, ContentBox.Width, bodyBottom - bodyTop);
        TextRenderer.DrawText(g, _dialogue, _bodyFont, bodyRect, BodyColor,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

        if (_mood == MascotMood.Alert) return;

        var barRect = new Rectangle(ContentBox.X, ContentBox.Bottom - 18, ContentBox.Width, 10);
        var percentRect = new Rectangle(ContentBox.Right - 56, barRect.Y - 24, 56, 18);
        TextRenderer.DrawText(g, $"{_progress}%", _percentFont, percentRect, BodyColor,
            TextFormatFlags.Right | TextFormatFlags.NoPrefix);

        using var track = RoundedRect(barRect, barRect.Height / 2);
        using (var trackBrush = new SolidBrush(Color.FromArgb(226, 229, 240)))
            g.FillPath(trackBrush, track);

        var fillWidth = (int)Math.Round(barRect.Width * (_progress / 100f));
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

    private void LayoutActionButtons()
    {
        var buttons = new List<Control>();
        if (_logButton.Visible) buttons.Add(_logButton);
        if (_retryButton.Visible) buttons.Add(_retryButton);
        if (_closeButton.Visible) buttons.Add(_closeButton);
        if (buttons.Count == 0) return;

        const int gap = 12;
        var total = buttons.Sum(b => b.Width) + gap * (buttons.Count - 1);
        var x = ContentBox.X + (ContentBox.Width - total) / 2;
        var y = ContentBox.Bottom - 32;
        foreach (var button in buttons)
        {
            button.Location = new Point(x, y);
            x += button.Width + gap;
        }
    }

    private void HideActionButtons() =>
        _logButton.Visible = _retryButton.Visible = _closeButton.Visible = false;

    private void Retry()
    {
        var retry = _retry;
        _retry = null;
        HideActionButtons();
        SetStatus(MascotMood.Working, "重新检查中…", "正在重新尝试，请稍候喵~", 2);
        retry?.Invoke();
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
        using var path = RoundedRect(new Rectangle(0, 0, ClientSize.Width, ClientSize.Height), 28);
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
        if (name is null) return new Bitmap(CardWidth, CardHeight);

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null) return new Bitmap(CardWidth, CardHeight);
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
