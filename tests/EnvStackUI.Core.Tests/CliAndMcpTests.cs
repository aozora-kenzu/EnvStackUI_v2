using System.Text.Json.Nodes;
using EnvStackUI.Core.Cli;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Tests;

public sealed class CliAndMcpTests
{
    [Fact]
    public void CliCommandHandler_HandlesVersionStatusSitesLinkPinAndLogs()
    {
        using var tmp = new TestTempRoot();

        // --version
        var swVer = new StringWriter();
        CliCommandHandler.RunCommand(["--version"], tmp.Paths, swVer);
        Assert.Contains(PortablePaths.AppVersion, swVer.ToString());

        // status --json
        var swStatus = new StringWriter();
        CliCommandHandler.RunCommand(["status", "--json"], tmp.Paths, swStatus);
        var statusNode = JsonNode.Parse(swStatus.ToString());
        Assert.NotNull(statusNode?["services"]);

        // Buat folder proyek & link
        var extProj = Path.Combine(tmp.RootDir, "my-api");
        Directory.CreateDirectory(extProj);
        var swLink = new StringWriter();
        CliCommandHandler.RunCommand(["link", extProj], tmp.Paths, swLink);
        Assert.Contains("Linked", swLink.ToString());

        // sites --json harus memuat my-api.test
        var swSites = new StringWriter();
        CliCommandHandler.RunCommand(["sites", "--json"], tmp.Paths, swSites);
        var sitesArr = JsonNode.Parse(swSites.ToString())?.AsArray();
        Assert.NotNull(sitesArr);
        Assert.Contains(sitesArr!, s => s?["domain"]?.GetValue<string>() == "my-api.test");

        // unlink
        var swUnlink = new StringWriter();
        CliCommandHandler.RunCommand(["unlink", extProj], tmp.Paths, swUnlink);
        Assert.Contains("Unlinked", swUnlink.ToString());

        // logs
        File.WriteAllText(Path.Combine(tmp.Paths.Logs, "envstack.log"), "INFO boot\nERROR sample failure\n");
        var swLogs = new StringWriter();
        CliCommandHandler.RunCommand(["logs", "envstack.log", "50"], tmp.Paths, swLogs);
        Assert.Contains("ERROR sample failure", swLogs.ToString());

        // Unknown command throws
        Assert.Throws<ArgumentException>(() => CliCommandHandler.RunCommand(["does-not-exist"], tmp.Paths, new StringWriter()));
    }

    [Fact]
    public void McpStdioServer_HandlesInitializeNotificationsToolsListAndCalls()
    {
        using var tmp = new TestTempRoot();
        File.WriteAllText(Path.Combine(tmp.Paths.Logs, "envstack.log"), "INFO ready\nWARN slow query\nERROR crash\n");

        // initialize (termasuk penanganan UTF-8 BOM dari klien MCP di Windows)
        var initResp = McpStdioServer.HandleRequest("\uFEFF{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}", tmp.Paths);
        Assert.NotNull(initResp);
        Assert.Equal("envstack-ui", initResp!["result"]?["serverInfo"]?["name"]?.GetValue<string>());
        Assert.Equal(PortablePaths.AppVersion, initResp["result"]?["serverInfo"]?["version"]?.GetValue<string>());

        // notifications/initialized -> harus return null
        var notifResp = McpStdioServer.HandleRequest("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", tmp.Paths);
        Assert.Null(notifResp);

        // tools/list -> 6 tool
        var listResp = McpStdioServer.HandleRequest("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", tmp.Paths);
        var tools = listResp?["result"]?["tools"]?.AsArray();
        Assert.NotNull(tools);
        Assert.Equal(6, tools!.Count);

        // tools/call envstack_status
        var statusCall = McpStdioServer.HandleRequest(
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"envstack_status","arguments":{}}}""",
            tmp.Paths);
        Assert.False(statusCall?["result"]?["isError"]?.GetValue<bool>() ?? true);

        // tools/call envstack_read_log dengan filter
        var logCall = McpStdioServer.HandleRequest(
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"envstack_read_log","arguments":{"name":"envstack.log","lines":50,"filter":"ERROR"}}}""",
            tmp.Paths);
        var logText = logCall?["result"]?["content"]?[0]?["text"]?.GetValue<string>() ?? string.Empty;
        Assert.Contains("ERROR crash", logText);
        Assert.DoesNotContain("INFO ready", logText);

        // Method tidak dikenal -> -32601
        var unknownResp = McpStdioServer.HandleRequest("""{"jsonrpc":"2.0","id":5,"method":"foo/bar"}""", tmp.Paths);
        Assert.Equal(-32601, unknownResp?["error"]?["code"]?.GetValue<int>());
    }
}
