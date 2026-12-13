using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Utilitas manajemen port TCP, inspeksi proses Windows, dan penghentian process tree.
/// </summary>
public static class ProcessUtilities
{
    public static bool IsPortFree(int port)
    {
        if (port <= 0 || port > 65535) return false;
        return CanBind(IPAddress.Any, port) && CanBind(IPAddress.Loopback, port);
    }

    private static bool CanBind(IPAddress address, int port)
    {
        TcpListener? listener = null;
        try
        {
            listener = new TcpListener(address, port);
            listener.Start();
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            try { listener?.Stop(); } catch { }
        }
    }

    public static List<int> FindListeningPidsOnPort(int port)
    {
        var pids = new List<int>();
        var output = RunCapture("netstat.exe", "-ano -p TCP");
        if (string.IsNullOrEmpty(output)) return pids;

        var portStr = port.ToString();
        var needle = ":" + portStr;

        foreach (var line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length >= 5 && cols[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase))
            {
                var lastColon = cols[1].LastIndexOf(':');
                if (lastColon >= 0 &&
                    cols[1][(lastColon + 1)..] == portStr &&
                    cols[1].Contains(needle, StringComparison.Ordinal) &&
                    int.TryParse(cols[4], out var pid) &&
                    !pids.Contains(pid))
                {
                    pids.Add(pid);
                }
            }
        }

        return pids;
    }

    public static int? FindListeningPidOnPort(int port)
    {
        var list = FindListeningPidsOnPort(port);
        return list.Count > 0 ? list[0] : null;
    }

    public static string? ImageNameForPid(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName + ".exe";
        }
        catch
        {
            var csv = RunCapture("tasklist.exe", $"/FI \"PID eq {pid}\" /FO CSV /NH");
            if (string.IsNullOrWhiteSpace(csv)) return null;
            var firstLine = csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(firstLine) || !firstLine.StartsWith('"')) return null;
            var endQuote = firstLine.IndexOf('"', 1);
            if (endQuote <= 1) return null;
            return firstLine[1..endQuote].Trim();
        }
    }

    public static bool IsPidAlive(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public static string? DescribePortHolder(int port)
    {
        var pid = FindListeningPidOnPort(port);
        if (pid is null) return null;
        if (pid.Value == 4) return "System (IIS / HTTP.sys) (PID 4)";

        var name = ImageNameForPid(pid.Value) ?? "another process";
        return $"{name} (PID {pid.Value})";
    }

    public static Exception PortInUseError(int port, string label)
    {
        var holder = DescribePortHolder(port);
        return holder is not null
            ? new InvalidOperationException($"{label} port {port} is already in use by {holder}.")
            : new InvalidOperationException($"{label} port {port} is already in use by another application.");
    }

    public static void KillProcessTree(int pid)
    {
        if (pid <= 0) return;
        try
        {
            RunCapture("taskkill.exe", $"/PID {pid} /T /F", timeoutMs: 4000);
        }
        catch
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                proc.Kill(entireProcessTree: true);
            }
            catch
            {
                // Proses mungkin sudah keluar
            }
        }
    }

    public static void KillListeningProcessIfImage(int port, string expectedImage)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var pids = FindListeningPidsOnPort(port);
            var killedAny = false;
            foreach (var pid in pids)
            {
                var img = ImageNameForPid(pid);
                if (img is not null && img.Equals(expectedImage, StringComparison.OrdinalIgnoreCase))
                {
                    KillProcessTree(pid);
                    killedAny = true;
                }
            }
            if (!killedAny) break;
            Thread.Sleep(80);
        }
    }

    public static void WaitForPortFree(int port, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!IsPortFree(port) && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(50);
        }
    }

    public static string RunCapture(string fileName, string arguments, string? workingDir = null, int timeoutMs = 8000)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDir ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is null) return string.Empty;

            // Baca stdout dan stderr secara paralel agar tidak deadlock saat buffer stderr penuh
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return string.Empty;
            }

            Task.WhenAll(outTask, errTask).Wait(2000);
            return outTask.IsCompletedSuccessfully ? outTask.Result : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static (int ExitCode, string Stdout, string Stderr) RunProcess(
        string fileName,
        IEnumerable<string> args,
        string? workingDir = null,
        int timeoutMs = 30000)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDir ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to execute {fileName}");

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Process '{Path.GetFileName(fileName)}' timed out after {timeoutMs}ms.");
        }

        Task.WhenAll(outTask, errTask).Wait(5000);
        var stdout = outTask.IsCompletedSuccessfully ? outTask.Result : string.Empty;
        var stderr = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;
        return (proc.ExitCode, stdout, stderr);
    }
}
