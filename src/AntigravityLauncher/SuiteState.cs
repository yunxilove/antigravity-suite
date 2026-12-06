using System.Text.Json;

namespace AntigravityLauncher;

internal sealed class SuiteState
{
    private const string FileName = "suite-state.json";
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public bool LocalizationEnabled { get; set; } = true;
    public string BrandTitle { get; set; } = "english";
#if !NO_PROXY
    public bool ProxyEnabled { get; set; } = true;
#endif
    public bool PrismEnabled { get; set; } = true;

    /// <summary>True when suite-state.json has already been written for this suite root (i.e. not first run).</summary>
    public static bool Exists(string suiteRoot) => File.Exists(Path.Combine(suiteRoot, FileName));

    /// <summary>Reads suite-state.json, falling back to the legacy .proxy-disabled marker.</summary>
    public static SuiteState Load(string suiteRoot)
    {
        var path = Path.Combine(suiteRoot, FileName);
        if (File.Exists(path))
        {
            try
            {
                if (JsonSerializer.Deserialize<SuiteState>(File.ReadAllText(path), Options) is { } state) return state;
            }
            catch { }
        }

        var fallback = new SuiteState();
#if !NO_PROXY
        fallback.ProxyEnabled = !File.Exists(Path.Combine(suiteRoot, "cn", "proxy_config", ".proxy-disabled"));
#endif
        return fallback;
    }

    /// <summary>Writes suite-state.json atomically and keeps the legacy marker in sync.</summary>
    public void Save(string suiteRoot)
    {
        Directory.CreateDirectory(suiteRoot);
        var path = Path.Combine(suiteRoot, FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, path, true);

#if !NO_PROXY
        var marker = Path.Combine(suiteRoot, "cn", "proxy_config", ".proxy-disabled");
        if (ProxyEnabled)
        {
            if (File.Exists(marker)) File.Delete(marker);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
            File.WriteAllText(marker, "disabled");
        }
#endif
    }
}
