using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Tests;

/// <summary>
/// Direktori sementara terisolasi yang merepresentasikan root portable EnvStackUI untuk pengujian unit.
/// </summary>
public sealed class TestTempRoot : IDisposable
{
    public string RootDir { get; }
    public PortablePaths Paths { get; }

    public TestTempRoot(string prefix = "envstack_test")
    {
        RootDir = Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootDir);
        Paths = PortablePaths.FromRoot(RootDir);
        Paths.EnsureDirectories();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootDir))
                Directory.Delete(RootDir, recursive: true);
        }
        catch
        {
            // Abaikan error cleanup Windows file lock sementara
        }
    }
}
