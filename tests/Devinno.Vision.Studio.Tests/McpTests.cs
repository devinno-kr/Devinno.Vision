using Devinno.Vision.Studio.Mcp;
using Devinno.Vision.Studio.Session;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Devinno.Vision.Studio.Tests;

public class McpTests
{
    private static readonly string[] ToolNames =
    [
        "new_project", "open_project", "save_project", "get_project", "set_base_image", "set_calibration",
        "add_check", "remove_check", "move_check", "set_roi", "update_check", "teach_base", "run_image",
        "add_test_set", "run_test", "get_failures", "view_test_item",
        "set_good_folder", "set_good_roi", "train_good_model", "cancel_training", "remove_good_model", "add_good_image",
        "set_defect_folder", "train_defect_model", "import_onnx", "setup_python", "pack_project",
        "start_emulator", "setup_mediamtx", "stop_emulator", "emulator_status",
    ];

    private sealed class Server : IAsyncDisposable
    {
        public required McpHost Host { get; init; }
        public required McpClient Client { get; init; }

        public static async Task<Server> StartAsync(StudioSession? session = null)
        {
            var host = await McpHost.StartAsync(session ?? new StudioSession(), port: 0);
            var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions { Endpoint = host.Endpoint }));
            return new Server { Host = host, Client = client };
        }

        public async Task<CallToolResult> Call(string tool, Dictionary<string, object?>? args = null)
            => await Client.CallToolAsync(tool, args ?? []);

        public async Task<string> Ok(string tool, Dictionary<string, object?>? args = null)
        {
            var r = await Call(tool, args);
            var text = Text(r);
            Assert.True(r.IsError != true, $"{tool}: {text}");
            return text;
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await Host.DisposeAsync();
        }
    }

    private static string Text(CallToolResult r) => string.Join("\n", r.Content.OfType<TextContentBlock>().Select(t => t.Text));

    // "… id 1a2b3c4d)" → 1a2b3c4d
    private static string IdOf(string text)
    {
        var i = text.LastIndexOf("id ", StringComparison.Ordinal);
        Assert.True(i >= 0, text);
        return text[(i + 3)..].TrimEnd(')', '.', ' ');
    }

    [Fact]
    public async Task Tools_are_listed()
    {
        await using var s = await Server.StartAsync();

        var tools = await s.Client.ListToolsAsync();

        Assert.Equal(ToolNames.Order(), tools.Select(t => t.Name).Order());
        Assert.StartsWith("http://127.0.0.1:", s.Host.Endpoint.ToString());
    }

    [Fact]
    public async Task Plate_over_mcp_passes_all_18()
    {
        using var dir = new TempDir();
        await using var s = await Server.StartAsync();
        const string hole = """{"Blob":{"Mode":"Fixed","Threshold":80,"Invert":true,"MinArea":300},"Min":1,"Max":1,"Code":"HOLE"}""";

        await s.Ok("new_project", new() { ["folder"] = dir.Path, ["name"] = "플레이트" });
        await s.Ok("set_base_image", new() { ["path"] = Samples.Plate("01_good.bmp") });
        var align = IdOf(await s.Ok("add_check", new() { ["kind"] = "BlobAlign", ["name"] = "정렬" }));
        await s.Ok("update_check", new() { ["id"] = align, ["properties_json"] = """{"Blob":{"MinArea":20000}}""" });
        await s.Ok("teach_base");
        foreach (var (name, x) in new[] { ("왼쪽 구멍", 138), ("오른쪽 구멍", 442) })
        {
            var id = IdOf(await s.Ok("add_check", new() { ["kind"] = "BlobCount", ["name"] = name }));
            await s.Ok("set_roi", new() { ["id"] = id, ["x"] = x, ["y"] = 130, ["width"] = 60, ["height"] = 60 });
            await s.Ok("update_check", new() { ["id"] = id, ["properties_json"] = hole });
        }
        var tab = IdOf(await s.Ok("add_check", new() { ["kind"] = "PixelCount", ["name"] = "노치" }));
        await s.Ok("set_roi", new() { ["id"] = tab, ["x"] = 238, ["y"] = 116, ["width"] = 36, ["height"] = 20 });
        await s.Ok("update_check", new() { ["id"] = tab, ["properties_json"] = """{"Low":100,"High":255,"Max":200,"Code":"NOTCH"}""" });
        var len = IdOf(await s.Ok("add_check", new() { ["kind"] = "Length", ["name"] = "길이" }));
        await s.Ok("set_roi", new() { ["id"] = len, ["x"] = 135, ["y"] = 312, ["width"] = 370, ["height"] = 16 });
        await s.Ok("update_check", new() { ["id"] = len, ["properties_json"] = """{"Polarity":"DarkObject","MinContrast":8,"Nominal":336,"Plus":4,"Minus":4,"Code":"LENGTH"}""" });
        await s.Ok("add_test_set", new() { ["folder"] = Samples.PlateDir, ["rule"] = "FileName" });

        var report = await s.Ok("run_test", new() { ["set_index"] = 0 });

        Assert.Contains("18/18", report);
        Assert.Contains("missinghole", report);
        var project = await s.Ok("get_project");
        Assert.Contains("\"Kind\": \"Length\"", project);
        Assert.Contains("없음", await s.Ok("get_failures"));
    }

    [Fact]
    public async Task Run_image_and_view_test_item_return_images()
    {
        using var dir = new TempDir();
        var session = new StudioSession();
        PlateStudioTests.BuildPlate(session, dir.Path);
        await using var s = await Server.StartAsync(session);

        var run = await s.Call("run_image", new() { ["path"] = Samples.Plate("02_missinghole.bmp") });
        await s.Ok("run_test", new() { ["set_index"] = 0 });
        var view = await s.Call("view_test_item", new() { ["index"] = 1 });

        Assert.NotEqual(true, run.IsError);
        Assert.Contains("NG", Text(run));
        Assert.Equal("image/png", Assert.Single(run.Content.OfType<ImageContentBlock>()).MimeType);
        Assert.NotEqual(true, view.IsError);
        Assert.Equal("image/png", Assert.Single(view.Content.OfType<ImageContentBlock>()).MimeType);
    }

    [Fact]
    public async Task Bad_input_is_an_error_result_not_a_crash()
    {
        using var dir = new TempDir();
        await using var s = await Server.StartAsync();

        var noProject = await s.Call("add_check", new() { ["kind"] = "BlobCount", ["name"] = "a" });
        await s.Ok("new_project", new() { ["folder"] = dir.Path, ["name"] = "p" });
        var roi = await s.Call("set_roi", new() { ["id"] = "없는id", ["x"] = 0, ["y"] = 0, ["width"] = 10, ["height"] = 10 });
        var json = await s.Call("update_check", new() { ["id"] = "x", ["properties_json"] = "{not json" });
        var rule = await s.Call("add_test_set", new() { ["folder"] = dir.Path, ["rule"] = "Sideways" });
        var view = await s.Call("view_test_item", new() { ["index"] = 0 });

        Assert.True(noProject.IsError);
        Assert.Contains("프로젝트를 먼저", Text(noProject));
        Assert.True(roi.IsError);
        Assert.Contains("검사를 찾을 수 없습니다", Text(roi));
        Assert.True(json.IsError);
        Assert.True(rule.IsError);
        Assert.Contains("FileName", Text(rule));
        Assert.True(view.IsError);
    }

    [Fact]
    public async Task Busy_port_fails_to_start()
    {
        await using var first = await McpHost.StartAsync(new StudioSession(), port: 0);

        await Assert.ThrowsAnyAsync<IOException>(() => McpHost.StartAsync(new StudioSession(), first.Endpoint.Port));
    }

    [Theory]
    [InlineData("evil.example", null, true)]                      // DNS rebinding: 남의 도메인이 127.0.0.1 을 가리킨다
    [InlineData(null, "http://evil.example", true)]               // 웹 페이지에서 온 요청
    [InlineData("localhost", "http://localhost:3000", false)]
    [InlineData(null, null, false)]                               // 일반 MCP 클라이언트 (Origin 없음)
    public async Task Only_local_hosts_and_origins_are_served(string? host, string? origin, bool refused)
    {
        await using var server = await McpHost.StartAsync(new StudioSession(), port: 0);
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, server.Endpoint)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        if (host is not null)
            request.Headers.Host = $"{host}:{server.Endpoint.Port}";
        if (origin is not null)
            request.Headers.Add("Origin", origin);

        using var response = await http.SendAsync(request);

        Assert.Equal(refused, response.StatusCode == System.Net.HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Open_with_unsaved_changes_needs_save_or_discard()
    {
        using var dir = new TempDir();
        await using var s = await Server.StartAsync();
        await s.Ok("new_project", new() { ["folder"] = dir.Sub("a"), ["name"] = "a" });
        await s.Ok("new_project", new() { ["folder"] = dir.Sub("b"), ["name"] = "b" });
        await s.Ok("add_check", new() { ["kind"] = "BlobCount", ["name"] = "x" });

        var refused = await s.Call("open_project", new() { ["folder"] = Path.Combine(dir.Path, "a") });
        Assert.True(refused.IsError);
        Assert.Contains("save_project", Text(refused));

        await s.Ok("open_project", new() { ["folder"] = Path.Combine(dir.Path, "a"), ["discard_changes"] = true });
    }
}
