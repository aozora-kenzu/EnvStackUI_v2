using Avalonia;
using EnvStackUI.App.Services;
using EnvStackUI.Core.Cli;
using EnvStackUI.Core.Updates;

namespace EnvStackUI.App;

internal static class Program
{
    public static SingleInstanceService? SingleInstance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Tunggu proses lama selesai saat self-update restart (--wait-pid)
        GitHubUpdateService.HandlePrelaunchWait(args);

        // Mode CLI / MCP Server pada binary yang sama
        var cliCode = CliCommandHandler.TryHandleCli(args);
        if (cliCode.HasValue)
        {
            return cliCode.Value;
        }

        // Proteksi Single-Instance untuk GUI desktop
        var single = new SingleInstanceService();
        if (!single.TryAcquirePrimary())
        {
            SingleInstanceService.SignalPrimaryInstance();
            return 0;
        }

        SingleInstance = single;
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return 0;
        }
        finally
        {
            single.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
