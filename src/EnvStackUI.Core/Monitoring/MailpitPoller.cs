using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Monitoring;

public sealed class MailpitNotification
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("from_name")]
    public string FromName { get; set; } = string.Empty;

    [JsonPropertyName("from_address")]
    public string FromAddress { get; set; } = string.Empty;

    [JsonPropertyName("subject")]
    public string Subject { get; set; } = string.Empty;

    [JsonPropertyName("snippet")]
    public string Snippet { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("unread")]
    public int Unread { get; set; }

    [JsonPropertyName("total")]
    public int Total { get; set; }
}

/// <summary>
/// Memantau REST API Mailpit secara berkala tiap 2 detik untuk memperbarui jumlah unread dan memicu popup email baru.
/// </summary>
public sealed class MailpitPoller : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private CancellationTokenSource? _cts;

    public event Action<int, int>? UnreadChanged;
    public event Action<MailpitNotification>? NewMessageReceived;

    public static (int Unread, int Total, List<MailpitNotification> Messages) ParseMessagesPayload(string json, int httpPort)
    {
        var root = JsonNode.Parse(json);
        var total = root?["total"]?.GetValue<int>() ?? 0;
        var unread = root?["unread"]?.GetValue<int>() ?? 0;
        var list = new List<MailpitNotification>();

        var arr = root?["messages"]?.AsArray();
        if (arr is not null)
        {
            foreach (var msg in arr)
            {
                var id = msg?["ID"]?.GetValue<string>() ?? string.Empty;
                if (string.IsNullOrEmpty(id)) continue;

                var fromObj = msg?["From"];
                list.Add(new MailpitNotification
                {
                    Id = id,
                    FromName = (fromObj?["Name"]?.GetValue<string>() ?? string.Empty).Trim(),
                    FromAddress = (fromObj?["Address"]?.GetValue<string>() ?? string.Empty).Trim(),
                    Subject = (msg?["Subject"]?.GetValue<string>() ?? string.Empty).Trim(),
                    Snippet = (msg?["Snippet"]?.GetValue<string>() ?? string.Empty).Trim(),
                    Url = $"http://127.0.0.1:{httpPort}/view/{id}",
                    Unread = unread,
                    Total = total
                });
            }
        }

        return (unread, total, list);
    }

    public void Start(Func<(bool IsRunning, int HttpPort, bool NotifyEnabled)> stateProvider)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _ = Task.Run(async () =>
        {
            var initialized = false;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            (int Unread, int Total)? lastUnread = null;

            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(2000, ct); } catch { break; }

                var (isRunning, httpPort, notifyEnabled) = stateProvider();
                if (!isRunning)
                {
                    if (initialized || lastUnread.HasValue)
                    {
                        initialized = false;
                        seenIds.Clear();
                        lastUnread = null;
                        UnreadChanged?.Invoke(0, 0);
                    }
                    continue;
                }

                try
                {
                    var url = $"http://127.0.0.1:{httpPort}/api/v1/messages?limit=5";
                    using var resp = await _http.GetAsync(url, ct);
                    if (!resp.IsSuccessStatusCode) continue;

                    var raw = await resp.Content.ReadAsStringAsync(ct);
                    var (unread, total, messages) = ParseMessagesPayload(raw, httpPort);

                    if (lastUnread != (unread, total))
                    {
                        lastUnread = (unread, total);
                        UnreadChanged?.Invoke(unread, total);
                    }

                    if (!initialized)
                    {
                        foreach (var m in messages) seenIds.Add(m.Id);
                        initialized = true;
                        continue;
                    }

                    MailpitNotification? newest = null;
                    foreach (var m in messages)
                    {
                        if (seenIds.Add(m.Id) && newest is null)
                        {
                            newest = m;
                        }
                    }

                    if (newest is not null && notifyEnabled)
                    {
                        NewMessageReceived?.Invoke(newest);
                    }
                }
                catch
                {
                    // Mailpit belum merespons sementara
                }
            }
        }, ct);
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}
