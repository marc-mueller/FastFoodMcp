using FastFoodMcp.Extensions;
using FastFoodMcpHttp.Options;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

var builder = WebApplication.CreateBuilder(args);

// Configure logging
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Add Json Stores as data sources for the MCP tools.
builder.Services.AddJsonStores();
builder.Services.AddOptions<ApiKeyOptions>()
    .BindConfiguration("FastFoodMcp:Auth:ApiKey")
    .Validate(options => !options.Enabled || !string.IsNullOrWhiteSpace(options.Key),
        "An API key must be configured when API key authentication is enabled.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.HeaderName),
        "The API key header name must not be empty.")
    .ValidateOnStart();
var allowedOrigins = builder.Configuration.GetSection("FastFoodMcp:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("Inspector", policy =>
    {
        policy
            .WithOrigins(allowedOrigins)
            .WithMethods("POST")
            .AllowAnyHeader();
    });
});

// Configure MCP Server with HTTP transport
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new Implementation
    {
        Name = "fastfood-mcp",
        Version = "0.1.0"
    };
})
.WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
.WithFastFoodTools();

var app = builder.Build();
var apiKeyOptionsAccessor = app.Services.GetRequiredService<IOptionsMonitor<ApiKeyOptions>>();
app.UseCors("Inspector");

app.UseWhen(
    context => context.Request.Path.StartsWithSegments("/mcp"),
    branch =>
    {
        branch.Use(async (context, next) =>
        {
            // CORS alone doesn't reject requests from untrusted browser origins.
            if (context.Request.Headers.TryGetValue("Origin", out var origin) &&
                (origin.Count != 1 || !allowedOrigins.Contains(origin[0], StringComparer.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (HttpMethods.IsOptions(context.Request.Method))
            {
                await next();
                return;
            }

            var apiKeyOptions = apiKeyOptionsAccessor.CurrentValue;
            if (!apiKeyOptions.Enabled)
            {
                await next();
                return;
            }

            var apiKeyHeaderName = string.IsNullOrWhiteSpace(apiKeyOptions.HeaderName)
                ? "X-API-Key"
                : apiKeyOptions.HeaderName;

            if (string.IsNullOrWhiteSpace(apiKeyOptions.Key))
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "API key auth enabled but no key configured."
                });
                return;
            }

            if (!context.Request.Headers.TryGetValue(apiKeyHeaderName, out var providedKey) ||
                providedKey.Count != 1 ||
                !CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(Encoding.UTF8.GetBytes(providedKey.ToString())),
                    SHA256.HashData(Encoding.UTF8.GetBytes(apiKeyOptions.Key))))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "Missing or invalid API key."
                });
                return;
            }

            await next();
        });
    });

// For remote deployments, terminate TLS and use OAuth bearer-token validation plus
// MCP protected-resource metadata. Interactive OpenID Connect login is not API authentication.

// Map MCP endpoints (uses "/mcp" route)
app.MapMcp("/mcp");

// Add a health check endpoint
app.MapGet("/health", () => Results.Ok(new 
{ 
    status = "healthy", 
    server = "fastfood-mcp",
    version = "0.1.0",
    timestamp = DateTime.UtcNow
}));

app.Logger.LogInformation("FastFood MCP: stateless Streamable HTTP at /mcp; health check at /health");
await app.RunAsync();

// Make Program class accessible for integration tests
public partial class Program { }
