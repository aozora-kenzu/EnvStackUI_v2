using System.Text;
using System.Text.Json;

namespace EnvStackUI.Core.Config;

/// <summary>
/// Menyimpan dan memuat konfigurasi aplikasi serta state jendela secara portable di folder data/.
/// </summary>
public static class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppConfig LoadConfig(PortablePaths paths)
    {
        if (File.Exists(paths.ConfigFile))
        {
            try
            {
                var raw = File.ReadAllText(paths.ConfigFile, Encoding.UTF8);
                var cfg = JsonSerializer.Deserialize<AppConfig>(raw, JsonOptions);
                if (cfg is not null)
                {
                    NormalizeConfig(cfg);
                    return cfg;
                }
            }
            catch
            {
                // Fallback ke default jika berkas rusak
            }
        }

        var fallback = new AppConfig();
        NormalizeConfig(fallback);
        SaveConfig(paths, fallback);
        return fallback;
    }

    public static void SaveConfig(PortablePaths paths, AppConfig config)
    {
        NormalizeConfig(config);
        Directory.CreateDirectory(paths.Data);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        WriteAtomicUtf8(paths.ConfigFile, json);
    }

    public static WindowStateData? LoadWindowState(PortablePaths paths)
    {
        if (!File.Exists(paths.WindowStateFile)) return null;
        try
        {
            var raw = File.ReadAllText(paths.WindowStateFile, Encoding.UTF8);
            return JsonSerializer.Deserialize<WindowStateData>(raw, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveWindowState(PortablePaths paths, WindowStateData state)
    {
        try
        {
            Directory.CreateDirectory(paths.Data);
            var json = JsonSerializer.Serialize(state, JsonOptions);
            WriteAtomicUtf8(paths.WindowStateFile, json);
        }
        catch
        {
            // Abaikan error penyimpanan window state saat aplikasi menutup
        }
    }

    private static void NormalizeConfig(AppConfig cfg)
    {
        cfg.Ports ??= new PortConfig();
        cfg.ActiveVersions = new Dictionary<string, string>(
            cfg.ActiveVersions ?? [],
            StringComparer.OrdinalIgnoreCase);
        cfg.SitePhpVersions = new Dictionary<string, string>(
            cfg.SitePhpVersions ?? [],
            StringComparer.OrdinalIgnoreCase);
        cfg.ExternalBinRoots ??= [];
        cfg.UserPathEntries ??= [];
        cfg.LinkedSites ??= [];
        cfg.FontScale = PortablePaths.NormalizeFontScale(cfg.FontScale);
        cfg.Tld = PortablePaths.NormalizeTld(cfg.Tld);
        if (string.IsNullOrWhiteSpace(cfg.GitHubRepo) ||
            cfg.GitHubRepo.Trim().Equals("aozora-kenzu/EnvStackUI", StringComparison.OrdinalIgnoreCase))
        {
            cfg.GitHubRepo = PortablePaths.DefaultGitHubRepo;
        }
        if (string.IsNullOrWhiteSpace(cfg.TerminalProfile))
        {
            cfg.TerminalProfile = "wt";
        }
    }

    private static void WriteAtomicUtf8(string targetPath, string content)
    {
        var tmpPath = targetPath + ".tmp";
        File.WriteAllText(tmpPath, content, new UTF8Encoding(false));
        File.Move(tmpPath, targetPath, overwrite: true);
    }
}
