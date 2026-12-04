using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace AntigravityLauncher;

internal sealed class ProxySetupForm : Form
{
    private readonly string _config;
    private readonly TextBox _host = new() { Width = 180 };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 7890, Width = 80 };
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };

    public ProxySetupForm(string suiteRoot)
    {
        _config = Path.Combine(suiteRoot, "cn", "proxy_config", "config.json");
        Text = "Antigravity Suite · 代理设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        AutoScaleMode = AutoScaleMode.Dpi;
        _type.Items.AddRange(["socks5", "http", "skip"]);
        var (host, port) = LoadDefaults();
        _host.Text = host;
        _port.Value = port;
        if (_type.SelectedIndex < 0) _type.SelectedIndex = 0;

        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        AcceptButton = ok;
        CancelButton = cancel;
        ok.Click += (_, _) => { if (!Save()) DialogResult = DialogResult.None; };

        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(12) };
        AddRow(table, 0, "代理类型", _type);
        AddRow(table, 1, "主机", _host);
        AddRow(table, 2, "端口", _port);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        buttons.Controls.AddRange([ok, cancel]);
        table.Controls.Add(buttons, 0, 3);
        table.SetColumnSpan(buttons, 2);
        Controls.Add(table);
    }

    private static void AddRow(TableLayoutPanel table, int row, string label, Control input)
    {
        table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        table.Controls.Add(input, 1, row);
    }

    private (string Host, int Port) LoadDefaults()
    {
        var disabled = Path.Combine(Path.GetDirectoryName(_config)!, ".proxy-disabled");
        if (File.Exists(disabled)) _type.SelectedItem = "skip";
        try
        {
            if (File.Exists(_config) && JsonNode.Parse(File.ReadAllText(_config))?["proxy"] is JsonObject proxy)
            {
                if (proxy["type"]?.GetValue<string>() is string type && _type.Items.Contains(type)) _type.SelectedItem = type;
                return (proxy["host"]?.GetValue<string>() ?? "127.0.0.1", proxy["port"]?.GetValue<int>() ?? 7890);
            }
        }
        catch { }
        return ReadSystemProxy();
    }

    private static (string Host, int Port) ReadSystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key?.GetValue("ProxyEnable") is int enabled && enabled == 1 &&
                key.GetValue("ProxyServer") is string server)
            {
                var entry = server.Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Contains('=') ? s[(s.IndexOf('=') + 1)..] : s)
                    .FirstOrDefault(s => s.Contains(':'));
                if (entry is not null)
                {
                    var colon = entry.LastIndexOf(':');
                    if (int.TryParse(entry[(colon + 1)..], out var port)) return (entry[..colon], port);
                }
            }
        }
        catch { }
        return ("127.0.0.1", 7890);
    }

    private bool Save()
    {
        var selectedType = _type.SelectedItem?.ToString() ?? "socks5";
        var proxyDir = Path.GetDirectoryName(_config)!;
        var disabled = Path.Combine(proxyDir, ".proxy-disabled");
        Directory.CreateDirectory(proxyDir);
        if (selectedType == "skip")
        {
            File.WriteAllText(disabled, "disabled");
            if (File.Exists(_config)) File.Delete(_config);
            return true;
        }
        if (string.IsNullOrWhiteSpace(_host.Text))
        {
            MessageBox.Show(this, "请填写代理主机。", "提示");
            return false;
        }
        try
        {
            if (File.Exists(disabled)) File.Delete(disabled);
            var template = Path.Combine(proxyDir, "config.template.json");
            var root = File.Exists(_config) ? JsonNode.Parse(File.ReadAllText(_config)) as JsonObject
                : File.Exists(template) ? JsonNode.Parse(File.ReadAllText(template)) as JsonObject
                : new JsonObject();
            root ??= new JsonObject();
            var proxy = root["proxy"] as JsonObject ?? new JsonObject();
            proxy["host"] = _host.Text.Trim();
            proxy["port"] = (int)_port.Value;
            proxy["type"] = selectedType;
            root["proxy"] = proxy;
            File.WriteAllText(_config, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存失败");
            return false;
        }
    }
}
