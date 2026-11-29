using System.Collections.Concurrent;
using System.Text.Json;
using FastFoodMcp.Infra;
using FastFoodMcp.Models;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastFoodMcpHttp.IntegrationTests;

public class ToolErrorHandlingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task Http_ExpectedFailuresReturnHelpfulErrorsWithoutExceptionLogs(string? protocolVersion)
    {
        using var logs = new RecordingLoggerProvider();
        using var factory = new FastFoodMcpFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        await using var client = await McpClient.CreateAsync(HttpTransport(factory.CreateClient()),
            new McpClientOptions { ProtocolVersion = protocolVersion }, cancellationToken: TestContext.Current.CancellationToken);

        await VerifyExpectedFailuresAsync(client, protocolVersion, TestContext.Current.CancellationToken);

        logs.Entries.Should().Contain(entry => entry.Message.Contains("rejected the request"));
        logs.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning || entry.Exception != null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    public async Task Stdio_ExpectedFailuresReturnHelpfulErrorsWithoutExceptionLogs(string? protocolVersion)
    {
        var stderr = new ConcurrentQueue<string>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var transport = new StdioClientTransport(new StdioClientTransportOptions
        {
            Command = "dotnet",
            Arguments = [Path.Combine(AppContext.BaseDirectory, "stdio", "FastFoodMcpStdio.dll")],
            WorkingDirectory = Path.GetTempPath(),
            StandardErrorLines = line => stderr.Enqueue(line)
        });
        await using (var client = await McpClient.CreateAsync(transport,
            new McpClientOptions { ProtocolVersion = protocolVersion }, cancellationToken: timeout.Token))
        {
            await VerifyExpectedFailuresAsync(client, protocolVersion, timeout.Token);
        }

        // Check after process shutdown, when the redirected stderr has been drained.
        stderr.Should().Contain(line => line.Contains("rejected the request"));
        stderr.Should().NotContain(line => line.StartsWith("fail:") || line.StartsWith("crit:") ||
            line.StartsWith("warn:") || line.Contains("unhandled exception") || line.Contains("ExpectedToolException"));
    }

    [Fact]
    public async Task ServiceWithoutOwners_IsAnExpectedFailure()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"services":{"unowned-service":{"owners":[]}}}""");
            using var logs = new RecordingLoggerProvider();
            using var factory = new FastFoodMcpFactory().WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<ILoggerProvider>(logs);
                    services.AddSingleton(provider => new JsonStore<SystemData>(path,
                        provider.GetRequiredService<ILogger<JsonStore<SystemData>>>()));
                }));
            await using var client = await McpClient.CreateAsync(HttpTransport(factory.CreateClient()),
                cancellationToken: TestContext.Current.CancellationToken);

            var result = await client.CallToolAsync("service_owner",
                new Dictionary<string, object?> { ["name"] = "unowned-service" },
                cancellationToken: TestContext.Current.CancellationToken);

            result.IsError.Should().BeTrue();
            result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain("has no owners defined");
            logs.Entries.Should().Contain(entry => entry.Message.Contains("rejected the request"));
            logs.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Warning || entry.Exception != null);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task UnexpectedFailure_IsStillLoggedAndSanitizedBySdk()
    {
        using var logs = new RecordingLoggerProvider();
        using var factory = new FastFoodMcpFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILoggerProvider>(logs);
                services.AddSingleton(McpServerTool.Create((Func<string>)(() =>
                    throw new InvalidOperationException("private diagnostic detail")),
                    new McpServerToolCreateOptions { Name = "test_fault" }));
            }));
        await using var client = await McpClient.CreateAsync(HttpTransport(factory.CreateClient()),
            cancellationToken: TestContext.Current.CancellationToken);

        var result = await client.CallToolAsync("test_fault", cancellationToken: TestContext.Current.CancellationToken);

        result.IsError.Should().BeTrue();
        result.Content.OfType<TextContentBlock>().Single().Text.Should().NotContain("private diagnostic detail");
        logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Error &&
            entry.Exception is InvalidOperationException && entry.Exception.Message == "private diagnostic detail");
    }

    [Fact]
    public async Task UnknownTool_RemainsAProtocolError()
    {
        using var factory = new FastFoodMcpFactory();
        await using var client = await McpClient.CreateAsync(HttpTransport(factory.CreateClient()),
            cancellationToken: TestContext.Current.CancellationToken);
        var call = async () => await client.CallToolAsync("unknown_tool", cancellationToken: TestContext.Current.CancellationToken);
        await call.Should().ThrowAsync<McpProtocolException>();
    }

    private static HttpClientTransport HttpTransport(HttpClient http) => new(new HttpClientTransportOptions
    {
        Endpoint = new Uri("http://localhost/mcp"),
        TransportMode = HttpTransportMode.StreamableHttp
    }, http, ownsHttpClient: true);

    private static async Task VerifyExpectedFailuresAsync(McpClient client, string? protocolVersion, CancellationToken cancellationToken)
    {
        (string Tool, object Arguments, string Message)[] cases =
        [
            ("find_endpoint", new { name = "kitchen service" }, "Did you mean: kitchen-service"),
            ("find_endpoint", new { name = "kitchen" }, "Did you mean: kitchen-service"),
            ("get_service", new { name = "missing" }, "not found"),
            ("list_dependencies", new { name = "missing" }, "not found"),
            ("service_owner", new { name = "missing" }, "not found"),
            ("get_flag", new { key = "missing" }, "not found"),
            ("flag_status", new { key = "missing", environment = "dev" }, "not found"),
            ("explain_error", new { code = "E214" }, "Did you mean: E2145"),
            ("suggest_fix", new { code = "missing" }, "not found"),
            ("get_service", new { name = " " }, "'name' must not be empty"),
            ("find_endpoint", new { name = "" }, "'name' must not be empty"),
            ("list_dependencies", new { name = "" }, "'name' must not be empty"),
            ("service_owner", new { name = "" }, "'name' must not be empty"),
            ("get_flag", new { key = "" }, "'key' must not be empty"),
            ("flag_status", new { key = "", environment = "dev" }, "'key' must not be empty"),
            ("flag_status", new { key = "UseWorkflowImplementation", environment = " " }, "'environment' must not be empty"),
            ("explain_error", new { code = "" }, "'code' must not be empty"),
            ("suggest_fix", new { code = "" }, "'code' must not be empty"),
            ("search_errors", new { query = "" }, "'query' must not be empty"),
            ("search_errors", new { query = "timeout", limit = 0 }, "between 1 and 50"),
            ("search_errors", new { query = "timeout", limit = -1 }, "between 1 and 50"),
            ("search_errors", new { query = "timeout", limit = 51 }, "between 1 and 50"),
            ("list_dependencies", new { name = "order-service", direction = "sideways" }, "'direction' must be 'inbound' or 'outbound'"),
            ("list_dependencies", new { name = "order-service", direction = "" }, "'direction' must not be empty")
        ];
        foreach (var (tool, arguments, message) in cases)
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
            var result = await client.CallToolAsync(tool, values, cancellationToken: cancellationToken);
            result.IsError.Should().BeTrue(tool);
            result.Content.OfType<TextContentBlock>().Single().Text.Should().Contain(message);
            result.StructuredContent.Should().BeNull("errors must not pretend to match the successful result schema");
        }

        // A successful query with no matches is distinct from an invalid lookup.
        (string Tool, object Arguments)[] emptyQueries =
        [
            ("find_endpoint", new { name = "kitchen-service", path = "/no-such-endpoint" }),
            ("search_errors", new { query = "zzzz-no-such-error-zzzz" }),
            ("list_flags", new { service = "no-such-service" })
        ];
        foreach (var (tool, arguments) in emptyQueries)
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments))!;
            var result = await client.CallToolAsync(tool, values, cancellationToken: cancellationToken);
            result.IsError.Should().NotBeTrue();
            var content = JsonSerializer.SerializeToElement(result.StructuredContent);
            if (protocolVersion == "2025-11-25") content = content.GetProperty("result");
            content.GetArrayLength().Should().Be(0);
        }
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);
        public void Dispose() { }

        private sealed class RecordingLogger(RecordingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter) =>
                provider.Entries.Enqueue((logLevel, formatter(state, exception), exception));
        }
    }
}
