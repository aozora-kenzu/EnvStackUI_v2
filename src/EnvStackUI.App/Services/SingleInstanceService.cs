using System.IO.Pipes;
using System.Text;

namespace EnvStackUI.App.Services;

/// <summary>
/// Menjaga agar hanya satu instance GUI EnvStackUI yang berjalan,
/// dan memberi sinyal fokus ke jendela utama saat instance kedua diluncurkan.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = "Global\\EnvStackUI_SingleInstance_v2";
    private const string PipeName = "EnvStackUI_ActivatePipe_v2";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;

    public bool TryAcquirePrimary()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (createdNew) return true;

        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    public static void SignalPrimaryInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(600);
            var bytes = Encoding.UTF8.GetBytes("ACTIVATE\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch
        {
            // Instance utama mungkin sedang menutup
        }
    }

    public void StartListening(Action onActivate)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        maxNumberOfServerInstances: 1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync(ct);
                    if (string.Equals(line?.Trim(), "ACTIVATE", StringComparison.OrdinalIgnoreCase))
                    {
                        onActivate();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    try { await Task.Delay(300, ct); } catch { break; }
                }
            }
        }, ct);
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        try { _mutex?.Dispose(); } catch { }
        _cts = null;
        _mutex = null;
    }
}
