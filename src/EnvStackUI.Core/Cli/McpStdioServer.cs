using System.Text.Json;
using System.Text.Json.Nodes;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Monitoring;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Cli;

/// <summary>
/// Server MCP (Model Context Protocol) JSON-RPC 2.0 bawaan via stdio untuk integrasi AI coding agent.
/// </summary>
public static class McpStdioServer
{
    public static int Run()
    {
        try
        {
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        }
        catch
        {
            // Abaikan jika console handle tidak mendukung ubah encoding
        }

        PortablePaths paths;
        try
        {
            paths = PortablePaths.Resolve();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to resolve EnvStackUI portable paths: {ex.Message}");
            return 1;
        }

        string? line;
        while ((line = Console.In.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            var resp = HandleRequest(trimmed, paths);
            if (resp is not null)
            {
                Console.Out.WriteLine(resp.ToJsonString());
                Console.Out.Flush();
            }
        }

        return 0;
    }

    public static JsonObject? HandleRequest(string rawLine, PortablePaths paths)
    {
        var cleanedLine = rawLine.Trim().TrimStart('\uFEFF');
        if (string.IsNullOrEmpty(cleanedLine)) return null;

        JsonNode? reqNode;
        try
        {
            reqNode = JsonNode.Parse(cleanedLine);
        }
        catch
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = null,
                ["error"] = new JsonObject { ["code"] = -32700, ["message"] = "Parse error" }
            };
        }

        var idNode = reqNode?["id"];
        var method = reqNode?["method"]?.GetValue<string>() ?? string.Empty;

        // Notifikasi JSON-RPC tanpa id tidak memerlukan respons
        if (idNode is null || method.StartsWith("notifications/", StringComparison.Ordinal))
        {
            return null;
        }

        var reqId = idNode.DeepClone();
        try
        {
            JsonNode result = method switch
            {
                "initialize" => new JsonObject
                {
                    ["protocolVersion"] = "2024-11-05",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "envstack-ui",
                        ["version"] = PortablePaths.AppVersion
                    }
                },
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = BuildToolDefinitions() },
                "tools/call" => HandleToolCall(reqNode?["params"], paths),
                _ => throw new KeyNotFoundException($"Method not found: {method}")
            };

            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = reqId,
                ["result"] = result
            };
        }
        catch (KeyNotFoundException knf)
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = reqId,
                ["error"] = new JsonObject { ["code"] = -32601, ["message"] = knf.Message }
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = reqId,
                ["error"] = new JsonObject { ["code"] = -32603, ["message"] = ex.Message }
            };
        }
    }

    private static JsonArray BuildToolDefinitions() =>
    [
        new JsonObject
        {
            ["name"] = "envstack_status",
            ["description"] = "Inspect EnvStackUI portable root, active runtime versions, port bindings, and live service listening state.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false }
        },
        new JsonObject
        {
            ["name"] = "envstack_list_sites",
            ["description"] = "List local virtual host sites discovered in www/ and linked projects with domains, frameworks, SSL status, and pinned PHP versions.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false }
        },
        new JsonObject
        {
            ["name"] = "envstack_list_logs",
            ["description"] = "List available EnvStackUI application and service log files with byte sizes.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(), ["additionalProperties"] = false }
        },
        new JsonObject
        {
            ["name"] = "envstack_read_log",
            ["description"] = "Read the tail of a log file (e.g. envstack.log, apache-error.log, nginx-error.log, php-cgi.log, mysql-error.log, postgres-error.log, redis.log).",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Log file name" },
                    ["lines"] = new JsonObject { ["type"] = "integer", ["description"] = "Maximum trailing lines (default 200)" },
                    ["filter"] = new JsonObject { ["type"] = "string", ["description"] = "Optional case-insensitive substring filter" }
                },
                ["required"] = new JsonArray("name"),
                ["additionalProperties"] = false
            }
        },
        new JsonObject
        {
            ["name"] = "envstack_mailpit_messages",
            ["description"] = "Fetch recent local emails captured by Mailpit.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["limit"] = new JsonObject { ["type"] = "integer", ["description"] = "Maximum number of messages (default 20)" }
                },
                ["additionalProperties"] = false
            }
        },
        new JsonObject
        {
            ["name"] = "envstack_list_databases",
            ["description"] = "List user databases in running MariaDB/MySQL or PostgreSQL.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["engine"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("mysql", "postgres"), ["description"] = "Database engine (default mysql)" }
                },
                ["additionalProperties"] = false
            }
        }
    ];

    private static JsonObject HandleToolCall(JsonNode? paramsNode, PortablePaths paths)
    {
        var toolName = paramsNode?["name"]?.GetValue<string>() ?? string.Empty;
        var args = paramsNode?["arguments"] ?? new JsonObject();

        try
        {
            var data = InvokeTool(toolName, args, paths);
            var text = JsonSerializer.Serialize(data, ConfigStore.JsonOptions);
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
                ["isError"] = false
            };
        }
        catch (Exception ex)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = ex.Message }),
                ["isError"] = true
            };
        }
    }

    private static object InvokeTool(string name, JsonNode args, PortablePaths paths)
    {
        var cfg = ConfigStore.LoadConfig(paths);
        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);

        switch (name)
        {
            case "envstack_status":
            {
                var rows = ServiceManager.AllServices.Select(id =>
                {
                    var port = id switch
                    {
                        "apache" => cfg.Ports.ApacheHttp,
                        "nginx" => cfg.Ports.NginxHttp,
                        "php" => cfg.Ports.PhpCgi,
                        "mysql" => cfg.Ports.Mysql,
                        "postgres" => cfg.Ports.Postgres,
                        "redis" => cfg.Ports.Redis,
                        "mailpit" => cfg.Ports.MailpitHttp,
                        _ => 0
                    };
                    var active = BinaryScanner.GetActiveBinary(inv, cfg, id);
                    return new
                    {
                        id,
                        installed = active is not null,
                        version = active?.Version,
                        port,
                        listening = port > 0 && !ProcessUtilities.IsPortFree(port)
                    };
                }).ToList();

                return new
                {
                    version = PortablePaths.AppVersion,
                    root_dir = paths.Root,
                    www_root = paths.ActiveWwwRoot(cfg),
                    tld = cfg.Tld,
                    wildcard_dns_enabled = cfg.WildcardDnsEnabled,
                    services = rows
                };
            }

            case "envstack_list_sites":
            {
                var webPorts = cfg.ActiveWebServer == "nginx"
                    ? (cfg.Ports.NginxHttp, cfg.Ports.NginxHttps)
                    : (cfg.Ports.ApacheHttp, cfg.Ports.ApacheHttps);
                return SiteScanner.ScanSites(paths.ActiveWwwRoot(cfg), cfg, inv, paths.EtcSsl, paths.Root, webPorts);
            }

            case "envstack_list_logs":
                return LogService.ListLogs(paths.Logs);

            case "envstack_read_log":
            {
                var logName = args["name"]?.GetValue<string>()
                    ?? throw new ArgumentException("Missing required argument: name");
                var maxLines = args["lines"]?.GetValue<int>() ?? 200;
                var filter = args["filter"]?.GetValue<string>()?.Trim();

                var tail = LogService.ReadLogTail(paths.Logs, logName, maxLines);
                if (!string.IsNullOrEmpty(filter))
                {
                    var filtered = tail.Content
                        .Split('\n')
                        .Where(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase));
                    tail.Content = string.Join("\n", filtered);
                }
                return tail;
            }

            case "envstack_mailpit_messages":
            {
                var limit = args["limit"]?.GetValue<int>() ?? 20;
                var url = $"http://127.0.0.1:{cfg.Ports.MailpitHttp}/api/v1/messages?limit={limit}";
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                var raw = http.GetStringAsync(url).GetAwaiter().GetResult();
                return JsonNode.Parse(raw) ?? new JsonObject();
            }

            case "envstack_list_databases":
            {
                var engine = args["engine"]?.GetValue<string>() ?? "mysql";
                var dbs = DatabaseManager.ListDatabases(engine, cfg, inv);
                return new { engine, databases = dbs };
            }

            default:
                throw new ArgumentException($"Unknown tool: {name}");
        }
    }
}
