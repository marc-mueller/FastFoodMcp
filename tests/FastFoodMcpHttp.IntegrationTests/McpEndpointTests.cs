using System.Net;
using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace FastFoodMcpHttp.IntegrationTests;

public class McpEndpointTests(FastFoodMcpFactory factory) : IClassFixture<FastFoodMcpFactory>
{
    private async Task<McpClient> ConnectAsync(string? protocolVersion = null)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri("http://localhost/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, factory.CreateClient(), ownsHttpClient: true);
        return await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ProtocolVersion = protocolVersion
        }, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task Discovery_AdvertisesAllToolsAndSchemas(string? protocolVersion)
    {
        await using var client = await ConnectAsync(protocolVersion);
        client.ServerInfo!.Name.Should().Be("fastfood-mcp");
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        tools.Select(tool => tool.Name).Should().BeEquivalentTo(
            "explain_error", "search_errors", "suggest_fix", "get_service", "list_dependencies",
            "find_endpoint", "service_owner", "list_flags", "get_flag", "flag_status");
        foreach (var tool in tools)
        {
            tool.ProtocolTool.Annotations!.ReadOnlyHint.Should().BeTrue();
            tool.ProtocolTool.Annotations.DestructiveHint.Should().BeFalse();
            tool.ProtocolTool.Annotations.IdempotentHint.Should().BeTrue();
            tool.ProtocolTool.Annotations.OpenWorldHint.Should().BeFalse();
            tool.ProtocolTool.OutputSchema.Should().NotBeNull();
        }
        ToolSchemaAssertions.Verify(tools);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task NullableFilters_AcceptBothOmissionAndExplicitNull(string? protocolVersion)
    {
        await using var client = await ConnectAsync(protocolVersion);
        var allFlags = await CallAsync(client, "list_flags", new { });
        var nullFilterFlags = await CallAsync(client, "list_flags", new { service = (string?)null });
        JsonElement.DeepEquals(allFlags, nullFilterFlags).Should().BeTrue();
        var endpoints = await CallAsync(client, "find_endpoint", new { name = "order-service" });
        var nullFilterEndpoints = await CallAsync(client, "find_endpoint", new { name = "order-service", path = (string?)null });
        JsonElement.DeepEquals(endpoints, nullFilterEndpoints).Should().BeTrue();

        var flag = await CallAsync(client, "get_flag", new { key = "UseWorkflowImplementation" });
        // Preserve the SDK's existing omission of null object properties on the wire.
        flag.TryGetProperty("variants", out _).Should().BeFalse();
        flag.GetProperty("default").TryGetProperty("stringValue", out _).Should().BeFalse();
        var owner = await CallAsync(client, "service_owner", new { name = "finance-service" });
        owner.TryGetProperty("pager", out _).Should().BeFalse();
    }

    [Fact]
    public async Task AllTools_ReturnActualCatalogData()
    {
        await using var client = await ConnectAsync();
        var error = await CallAsync(client, "explain_error", new { code = "e2145" });
        error.GetProperty("code").GetString().Should().Be("E2145");
        error.GetProperty("title").GetString().Should().Contain("JWT token expired");
        var search = await CallAsync(client, "search_errors", new { query = "E2145", limit = 1 });
        search.GetArrayLength().Should().Be(1);
        search[0].GetProperty("code").GetString().Should().Be("E2145");
        var fixes = await CallAsync(client, "suggest_fix", new { code = "P5001" });
        fixes.GetArrayLength().Should().BeGreaterThan(0);
        fixes[0].GetString().Should().NotBeNullOrWhiteSpace();

        var service = await CallAsync(client, "get_service", new { name = "ORDER-SERVICE" });
        service.GetProperty("name").GetString().Should().Be("order-service");
        service.GetProperty("description").GetString().Should().Contain(".NET 11");
        var dependencies = await CallAsync(client, "list_dependencies", new { name = "order-service" });
        dependencies.EnumerateArray().Select(item => item.GetProperty("name").GetString())
            .Should().Contain("finance-service");
        var inbound = await CallAsync(client, "list_dependencies", new { name = "finance-service", direction = "inbound" });
        inbound.EnumerateArray().Select(item => item.GetProperty("name").GetString())
            .Should().Contain("order-service");
        var endpoints = await CallAsync(client, "find_endpoint", new { name = "order-service", path = "/OrderWorkflow/createOrder" });
        endpoints.GetArrayLength().Should().Be(1);
        endpoints[0].GetProperty("method").GetString().Should().Be("POST");
        var owner = await CallAsync(client, "service_owner", new { name = "finance-service" });
        owner.GetProperty("team").GetString().Should().Be("@finance-team");

        var flags = await CallAsync(client, "list_flags", new { service = "order-service" });
        flags.EnumerateArray().Select(item => item.GetProperty("key").GetString())
            .Should().BeEquivalentTo("LoyaltyProgram", "DynamicPricing", "UseWorkflowImplementation");
        var flag = await CallAsync(client, "get_flag", new { key = "UseWorkflowImplementation" });
        flag.GetProperty("default").GetProperty("kind").GetString().Should().Be("boolean");
        flag.GetProperty("default").GetProperty("booleanValue").GetBoolean().Should().BeFalse();
        var status = await CallAsync(client, "flag_status", new { key = "UseWorkflowImplementation", environment = "dev" });
        status.GetProperty("value").GetProperty("booleanValue").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [InlineData("explain_error", "code", "E214", "Did you mean: E2145")]
    [InlineData("suggest_fix", "code", "missing", "not found")]
    [InlineData("get_service", "name", "missing", "not found")]
    [InlineData("list_dependencies", "name", "missing", "not found")]
    [InlineData("find_endpoint", "name", "missing", "not found")]
    [InlineData("service_owner", "name", "missing", "not found")]
    [InlineData("get_flag", "key", "missing", "not found")]
    [InlineData("flag_status", "key", "missing", "not found")]
    [InlineData("get_service", "name", " ", "must not be empty")]
    [InlineData("search_errors", "query", "", "must not be empty")]
    public async Task FailedLookups_AreToolErrors(string tool, string parameter, string value, string message)
    {
        await using var client = await ConnectAsync();
        var arguments = new Dictionary<string, object?> { [parameter] = value };
        if (tool == "flag_status") arguments["environment"] = "dev";
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        result.IsError.Should().BeTrue();
        result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain(message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    public async Task InvalidSearchLimit_IsToolError(int limit)
    {
        await using var client = await ConnectAsync();
        var result = await client.CallToolAsync("search_errors",
            new Dictionary<string, object?> { ["query"] = "timeout", ["limit"] = limit },
            cancellationToken: TestContext.Current.CancellationToken);
        result.IsError.Should().BeTrue();
        result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("between 1 and 50");
    }

    [Fact]
    public async Task InvalidDependencyDirection_IsToolError()
    {
        await using var client = await ConnectAsync();
        var result = await client.CallToolAsync("list_dependencies",
            new Dictionary<string, object?> { ["name"] = "order-service", ["direction"] = "sideways" },
            cancellationToken: TestContext.Current.CancellationToken);
        result.IsError.Should().BeTrue();
    }

    [Fact]
    public async Task LegacyClient_ReceivesWrappedArrayWithoutSession()
    {
        using var http = factory.CreateClient();
        using var request = McpRequests.Create("initialize", new
        {
            protocolVersion = "2025-11-25", capabilities = new { },
            clientInfo = new { name = "legacy-test", version = "1.0.0" }
        });
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Contains("Mcp-Session-Id").Should().BeFalse();
        await using var client = await ConnectAsync("2025-11-25");
        var result = await CallAsync(client, "list_flags", new { });
        result.GetProperty("result").GetArrayLength().Should().Be(6);
    }

    [Theory]
    [InlineData("GET", "/mcp", HttpStatusCode.MethodNotAllowed)]
    [InlineData("DELETE", "/mcp", HttpStatusCode.MethodNotAllowed)]
    [InlineData("GET", "/mcp/sse", HttpStatusCode.NotFound)]
    public async Task StatelessTransport_DoesNotExposeSessionEndpoints(string method, string path, HttpStatusCode status)
    {
        using var http = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(status);
    }

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, object arguments)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
        var result = await client.CallToolAsync(tool, values, cancellationToken: TestContext.Current.CancellationToken);
        result.IsError.Should().NotBeTrue();
        result.StructuredContent.Should().NotBeNull();
        result.Content.OfType<TextContentBlock>().Should().NotBeEmpty();
        return JsonSerializer.SerializeToElement(result.StructuredContent);
    }
}
