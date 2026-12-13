using System.Runtime.InteropServices;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using Microsoft.Win32;

namespace EnvStackUI.Core.Runtime;

/// <summary>
/// Mengelola entri HKCU\Environment\Path milik Windows secara opsional hanya atas klik eksplisit user
/// (baik sinkronisasi semua runtime maupun toggle per-runtime tanpa merusak entri manual user).
/// </summary>
public static class UserPathManager
{
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private static readonly nint HwndBroadcast = 0xFFFF;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint SendMessageTimeoutW(
        nint hWnd,
        uint msg,
        nuint wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out nuint lpdwResult);

    private static void BroadcastEnvironmentChange()
    {
        try
        {
            SendMessageTimeoutW(HwndBroadcast, WmSettingChange, 0, "Environment", SmtoAbortIfHung, 1500, out _);
        }
        catch
        {
            // Abaikan jika broadcast WM_SETTINGCHANGE gagal
        }
    }
    public static (string JoinedPath, List<string> Added) ApplyPathUpdate(
        string rawPath,
        IReadOnlyList<string> removeDirs,
        IReadOnlyList<string> addDirs)
    {
        var removeKeys = removeDirs
            .Select(TerminalLauncher.NormPathKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var entries = rawPath
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s) && !removeKeys.Contains(TerminalLauncher.NormPathKey(s)))
            .ToList();

        var existingKeys = entries
            .Select(TerminalLauncher.NormPathKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = new List<string>();
        foreach (var dir in addDirs)
        {
            var key = TerminalLauncher.NormPathKey(dir);
            if (!string.IsNullOrEmpty(key) && existingKeys.Add(key))
            {
                entries.Add(dir);
                added.Add(dir);
            }
        }

        return (string.Join(';', entries), added);
    }

    public static List<string> SyncUserPath(AppConfig config, Inventory inventory)
    {
        var newDirs = TerminalLauncher.BuildActiveBinDirs(config, inventory);
        using var envKey = Registry.CurrentUser.CreateSubKey("Environment", writable: true)
            ?? throw new InvalidOperationException("Failed to open HKCU\\Environment.");

        var raw = envKey.GetValue("Path", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
        var (joined, added) = ApplyPathUpdate(raw, config.UserPathEntries, newDirs);

        envKey.SetValue("Path", joined, RegistryValueKind.ExpandString);
        BroadcastEnvironmentChange();
        config.UserPathEntries = [.. added];
        return added;
    }

    public static void ClearUserPath(AppConfig config)
    {
        using var envKey = Registry.CurrentUser.CreateSubKey("Environment", writable: true)
            ?? throw new InvalidOperationException("Failed to open HKCU\\Environment.");

        var raw = envKey.GetValue("Path", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
        var (joined, _) = ApplyPathUpdate(raw, config.UserPathEntries, []);

        envKey.SetValue("Path", joined, RegistryValueKind.ExpandString);
        BroadcastEnvironmentChange();
        config.UserPathEntries.Clear();
    }

    public static List<string> ToggleRuntimeUserPath(AppConfig config, Inventory inventory, string kind, bool enable)
    {
        var kindCandidateKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (inventory.Binaries.TryGetValue(kind, out var items))
        {
            foreach (var item in items)
            {
                foreach (var d in TerminalLauncher.BinDirsForItem(item, kind))
                    kindCandidateKeys.Add(TerminalLauncher.NormPathKey(d));
                kindCandidateKeys.Add(TerminalLauncher.NormPathKey(item.RootDir));
            }
        }

        var removeDirs = config.UserPathEntries
            .Where(e => kindCandidateKeys.Contains(TerminalLauncher.NormPathKey(e)))
            .ToList();

        if (!enable)
        {
            var active = BinaryScanner.GetActiveBinary(inventory, config, kind);
            if (active is not null)
            {
                foreach (var d in TerminalLauncher.BinDirsForItem(active, kind))
                {
                    if (!removeDirs.Any(r => TerminalLauncher.NormPathKey(r) == TerminalLauncher.NormPathKey(d)))
                    {
                        removeDirs.Add(d);
                    }
                }
            }
        }

        List<string> addDirs;
        if (enable)
        {
            var active = BinaryScanner.GetActiveBinary(inventory, config, kind)
                ?? throw new InvalidOperationException($"No active version installed for '{kind}'.");
            addDirs = TerminalLauncher.BinDirsForItem(active, kind);
        }
        else
        {
            addDirs = [];
        }

        using var envKey = Registry.CurrentUser.CreateSubKey("Environment", writable: true)
            ?? throw new InvalidOperationException("Failed to open HKCU\\Environment.");

        var raw = envKey.GetValue("Path", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
        var (joined, added) = ApplyPathUpdate(raw, removeDirs, addDirs);
        envKey.SetValue("Path", joined, RegistryValueKind.ExpandString);
        BroadcastEnvironmentChange();

        var removeKeySet = removeDirs.Select(TerminalLauncher.NormPathKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        config.UserPathEntries.RemoveAll(e => removeKeySet.Contains(TerminalLauncher.NormPathKey(e)));

        foreach (var dir in added)
        {
            var key = TerminalLauncher.NormPathKey(dir);
            if (!config.UserPathEntries.Any(e => TerminalLauncher.NormPathKey(e) == key))
            {
                config.UserPathEntries.Add(dir);
            }
        }

        return added;
    }
}
