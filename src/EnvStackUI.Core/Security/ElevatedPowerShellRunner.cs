using System.Diagnostics;
using System.Text;

namespace EnvStackUI.Core.Security;

/// <summary>
/// Menjalankan skrip PowerShell dengan elevasi UAC On-Demand menggunakan UTF-16LE Base64 (-EncodedCommand).
/// </summary>
public static class ElevatedPowerShellRunner
{
    public static string EncodeUtf16LeBase64(string script)
    {
        var bytes = Encoding.Unicode.GetBytes(script);
        return Convert.ToBase64String(bytes);
    }

    public static void RunElevated(string psScript)
    {
        var errPath = Path.Combine(Path.GetTempPath(), $"envstack_uac_err_{Environment.ProcessId}_{Guid.NewGuid():N}.txt");
        try { if (File.Exists(errPath)) File.Delete(errPath); } catch { }

        var errEsc = errPath.Replace("'", "''");
        var wrapped =
            $"$ErrorActionPreference = 'Stop'\r\n" +
            $"try {{\r\n{psScript}\r\n}} catch {{\r\n" +
            $"  [System.IO.File]::WriteAllText('{errEsc}', $_.Exception.Message)\r\n" +
            $"  exit 1\r\n}}";

        var encoded = EncodeUtf16LeBase64(wrapped);
        var outerCmd =
            $"$p = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-EncodedCommand','{encoded}' -Verb RunAs -Wait -PassThru -WindowStyle Hidden; if (-not $p) {{ exit 1 }}; exit $p.ExitCode";

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(outerCmd);

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to invoke UAC prompt.");

        var outTask = proc.StandardOutput.ReadToEndAsync();
        var errTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit();
        Task.WhenAll(outTask, errTask).Wait(3000);
        var stderr = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;

        string? capturedErr = null;
        if (File.Exists(errPath))
        {
            try { capturedErr = File.ReadAllText(errPath).Trim(); } catch { }
            try { File.Delete(errPath); } catch { }
        }

        if (proc.ExitCode != 0)
        {
            if (!string.IsNullOrWhiteSpace(capturedErr))
            {
                throw new InvalidOperationException(capturedErr);
            }
            var trimmedErr = stderr.Trim();
            throw new InvalidOperationException(string.IsNullOrEmpty(trimmedErr)
                ? "UAC elevation cancelled or failed."
                : $"UAC elevation cancelled or failed: {trimmedErr}");
        }
    }
}
