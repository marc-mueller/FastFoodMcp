using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace FastFoodMcpHttp.IntegrationTests;

public class StdioTransportTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task StdioServer_DiscoversAndCallsToolsFromUnrelatedWorkingDirectory(string? protocolVersion)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "fastfood-stdio-test",
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "stdio", "FastFoodMcpStdio.dll")],
            WorkingDirectory = Path.GetTempPath()
        });
        await using var client = await McpClient.CreateAsync(transport,
            new McpClientOptions { ProtocolVersion = protocolVersion }, cancellationToken: timeout.Token);
        client.ServerInfo!.Name.Should().Be("fastfood-mcp");
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        tools.Should().HaveCount(10);
        ToolSchemaAssertions.Verify(tools);
        var result = await client.CallToolAsync("get_service",
            new Dictionary<string, object?> { ["name"] = "order-service" }, cancellationToken: timeout.Token);
        result.IsError.Should().NotBeTrue();
        result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain(".NET 11");
        var error = await client.CallToolAsync("get_flag",
            new Dictionary<string, object?> { ["key"] = "missing" }, cancellationToken: timeout.Token);
        error.IsError.Should().BeTrue();
    }
}
