using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Serialization;
using EnvStackUI.Core.Config;
using Microsoft.Win32;

namespace EnvStackUI.Core.Security;

public sealed class WildcardDnsStatus
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("server_running")]
    public bool ServerRunning { get; set; }

    [JsonPropertyName("nrpt_installed")]
    public bool NrptInstalled { get; set; }

    [JsonPropertyName("nrpt_tld")]
    public string? NrptTld { get; set; }

    [JsonPropertyName("matches_tld")]
    public bool MatchesTld { get; set; }

    [JsonPropertyName("listen_addr")]
    public string ListenAddr { get; set; } = $"{WildcardDnsManager.WildcardDnsIp}:{WildcardDnsManager.WildcardDnsPort}";

    [JsonPropertyName("last_error")]
    public string? LastError { get; set; }
}

/// <summary>
/// Menjalankan server DNS UDP lokal (RFC 1035) di 127.0.0.54:53 untuk me-resolve *.tld &amp; subdomainnya ke 127.0.0.1,
/// dipadukan dengan rule Windows NRPT atas permintaan eksplisit user.
/// </summary>
public sealed class WildcardDnsManager : IDisposable
{
    public const string WildcardDnsIp = "127.0.0.54";
    public const int WildcardDnsPort = 53;
    public const string NrptComment = "EnvStackUI Wildcard DNS";
    private const string NrptRegPath = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";

    private readonly object _sync = new();
    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private volatile bool _running;
    private string _activeTld;
    private string? _lastError;

    public WildcardDnsManager(string tld = "test")
    {
        _activeTld = PortablePaths.NormalizeTld(tld);
    }

    public bool IsRunning => _running;

    public void SetTld(string tld)
    {
        lock (_sync)
        {
            _activeTld = PortablePaths.NormalizeTld(tld);
        }
    }

    public void Start(string tld)
    {
        SetTld(tld);
        lock (_sync)
        {
            if (_running) return;

            UdpClient client;
            try
            {
                client = new UdpClient(new IPEndPoint(IPAddress.Parse(WildcardDnsIp), WildcardDnsPort));
            }
            catch (Exception ex)
            {
                _lastError = $"Failed to bind local DNS listener on {WildcardDnsIp}:{WildcardDnsPort}: {ex.Message}";
                throw new InvalidOperationException(_lastError, ex);
            }

            _lastError = null;
            _udpClient = client;
            _cts = new CancellationTokenSource();
            _running = true;

            var ct = _cts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var received = await client.ReceiveAsync(ct);
                        string tldSnap;
                        lock (_sync) { tldSnap = _activeTld; }

                        var resp = BuildDnsResponse(received.Buffer, tldSnap);
                        if (resp is not null)
                        {
                            await client.SendAsync(resp, received.RemoteEndPoint, ct);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Berhenti normal
                }
                catch (ObjectDisposedException)
                {
                    // Socket ditutup saat Stop()
                }
                catch (Exception ex)
                {
                    lock (_sync) { _lastError = $"DNS listener error: {ex.Message}"; }
                }
                finally
                {
                    _running = false;
                }
            }, ct);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            _running = false;
            try { _cts?.Cancel(); } catch { }
            try { _udpClient?.Close(); } catch { }
            try { _udpClient?.Dispose(); } catch { }
            try { _cts?.Dispose(); } catch { }
            _udpClient = null;
            _cts = null;
        }
    }

    public WildcardDnsStatus GetStatus(bool configEnabled, string configTld)
    {
        var desiredTld = PortablePaths.NormalizeTld(configTld);
        var (nrptInstalled, nrptTld) = ReadNrptRegistry();
        var matchesTld = nrptInstalled && nrptTld is not null && nrptTld.Equals(desiredTld, StringComparison.OrdinalIgnoreCase);

        string? err;
        lock (_sync) { err = _lastError; }

        return new WildcardDnsStatus
        {
            Enabled = configEnabled,
            ServerRunning = _running,
            NrptInstalled = nrptInstalled,
            NrptTld = nrptTld,
            MatchesTld = matchesTld,
            ListenAddr = $"{WildcardDnsIp}:{WildcardDnsPort}",
            LastError = err
        };
    }

    public static (bool Installed, string? Tld) ReadNrptRegistry()
    {
        try
        {
            using var policies = Registry.LocalMachine.OpenSubKey(NrptRegPath, writable: false);
            if (policies is null) return (false, null);

            foreach (var subName in policies.GetSubKeyNames())
            {
                using var sub = policies.OpenSubKey(subName, writable: false);
                if (sub is null) continue;
                var comment = sub.GetValue("Comment") as string;
                if (!string.Equals(comment, NrptComment, StringComparison.Ordinal)) continue;

                string? ruleName = null;
                var nameVal = sub.GetValue("Name");
                if (nameVal is string[] arr && arr.Length > 0) ruleName = arr[0];
                else if (nameVal is string s) ruleName = s;

                var tld = ruleName?.Trim().TrimStart('.').ToLowerInvariant();
                if (string.IsNullOrEmpty(tld)) tld = null;
                return (true, tld);
            }
        }
        catch
        {
            // Abaikan jika gagal membaca NRPT registry
        }

        return (false, null);
    }

    public static void InstallNrptRule(string tld)
    {
        var cleanTld = PortablePaths.NormalizeTld(tld);
        var psScript =
            $"$existing = Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object {{ $_.Comment -eq '{NrptComment}' }}\r\n" +
            "if ($existing) { $existing | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue }\r\n" +
            $"Add-DnsClientNrptRule -Namespace '.{cleanTld}' -NameServers '{WildcardDnsIp}' -Comment '{NrptComment}' | Out-Null\r\n" +
            "Clear-DnsClientCache";

        ElevatedPowerShellRunner.RunElevated(psScript);
    }

    public static void RemoveNrptRule()
    {
        var psScript =
            $"$existing = Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object {{ $_.Comment -eq '{NrptComment}' }}\r\n" +
            "if ($existing) { $existing | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue }\r\n" +
            "Clear-DnsClientCache";

        ElevatedPowerShellRunner.RunElevated(psScript);
    }

    /// <summary>
    /// Menyusun respons DNS UDP RFC 1035 untuk query A/ANY pada domain *.[tld] ke 127.0.0.1.
    /// </summary>
    public static byte[]? BuildDnsResponse(ReadOnlySpan<byte> query, string tld)
    {
        if (query.Length < 12) return null;
        var qdcount = BinaryPrimitives.ReadUInt16BigEndian(query.Slice(4, 2));
        if (qdcount == 0) return null;

        var idx = 12;
        var labels = new List<string>();
        while (idx < query.Length)
        {
            var len = query[idx++];
            if (len == 0) break;
            if ((len & 0xC0) != 0 || idx + len > query.Length) return null;
            labels.Add(Encoding.ASCII.GetString(query.Slice(idx, len)).ToLowerInvariant());
            idx += len;
        }

        var qend = idx + 4;
        if (qend > query.Length) return null;

        var qtype = BinaryPrimitives.ReadUInt16BigEndian(query.Slice(idx, 2));
        var cleanTld = PortablePaths.NormalizeTld(tld);
        var qname = string.Join('.', labels);
        var suffix = "." + cleanTld;
        var matched = qname == cleanTld || qname.EndsWith(suffix, StringComparison.Ordinal);

        var answerA = matched && (qtype == 1 || qtype == 255);
        byte rcode = matched ? (byte)0 : (byte)3; // NOERROR vs NXDOMAIN

        var respLen = qend + (answerA ? 16 : 0);
        var resp = new byte[respLen];

        // Transaction ID
        resp[0] = query[0];
        resp[1] = query[1];
        // Flags: QR=1, AA=1, preserve RD
        resp[2] = (byte)(0x84 | (query[2] & 0x01));
        resp[3] = rcode;
        // QDCOUNT = 1, ANCOUNT = 1 atau 0, NSCOUNT = 0, ARCOUNT = 0
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(4, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(6, 2), answerA ? (ushort)1 : (ushort)0);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(8, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(10, 2), 0);

        // Salin Question section asli
        query.Slice(12, qend - 12).CopyTo(resp.AsSpan(12));

        if (answerA)
        {
            var pos = qend;
            resp[pos++] = 0xC0;
            resp[pos++] = 0x0C; // Name pointer ke offset 12
            BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(pos, 2), 1); pos += 2; // TYPE A
            BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(pos, 2), 1); pos += 2; // CLASS IN
            BinaryPrimitives.WriteUInt32BigEndian(resp.AsSpan(pos, 4), 60); pos += 4; // TTL 60s
            BinaryPrimitives.WriteUInt16BigEndian(resp.AsSpan(pos, 2), 4); pos += 2; // RDLENGTH 4
            resp[pos++] = 127;
            resp[pos++] = 0;
            resp[pos++] = 0;
            resp[pos] = 1;
        }

        return resp;
    }

    public void Dispose() => Stop();
}
