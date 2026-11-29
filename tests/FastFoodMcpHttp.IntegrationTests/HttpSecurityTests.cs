using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace FastFoodMcpHttp.IntegrationTests;

public class HttpSecurityTests : IClassFixture<FastFoodMcpFactory>
{
    private readonly FastFoodMcpFactory _factory;
    public HttpSecurityTests(FastFoodMcpFactory factory) => _factory = factory;

    [Theory]
    [InlineData("https://untrusted.example", HttpStatusCode.Forbidden)]
    [InlineData("null", HttpStatusCode.Forbidden)]
    [InlineData("http://localhost:6274", HttpStatusCode.OK)]
    public async Task BrowserOrigins_AreValidated(string origin, HttpStatusCode expected)
    {
        using var client = _factory.CreateClient();
        using var request = Initialize();
        request.Headers.Add("Origin", origin);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task UnexpectedHost_IsRejected()
    {
        using var client = _factory.CreateClient();
        using var request = Initialize();
        request.Headers.Host = "untrusted.example";
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task InspectorPreflight_AllowsPostWithCustomHeaders()
    {
        using var factory = new FastFoodMcpAuthFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/mcp");
        request.Headers.Add("Origin", "http://localhost:6274");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type,mcp-protocol-version,x-api-key");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Origin").Should().Contain("http://localhost:6274");
    }

    [Theory]
    [InlineData("wrong-key")]
    [InlineData("")]
    public async Task InvalidApiKey_IsRejected(string key)
    {
        using var factory = new FastFoodMcpAuthFactory();
        using var client = factory.CreateClient();
        using var request = Initialize();
        request.Headers.Add("X-API-Key", key);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        health.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public void EnabledAuthWithoutKey_FailsAtStartup()
    {
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FastFoodMcp:Auth:ApiKey:Enabled"] = "true",
                ["FastFoodMcp:Auth:ApiKey:Key"] = ""
            })));
        var start = () => factory.CreateClient();
        start.Should().Throw<OptionsValidationException>();
    }

    private static HttpRequestMessage Initialize() => McpRequests.Create("initialize", new
    {
        protocolVersion = "2025-11-25", capabilities = new { },
        clientInfo = new { name = "security-test", version = "1.0.0" }
    });
}
