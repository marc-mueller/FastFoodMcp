using System.Reflection;
using FastFoodMcp.Infra;
using FastFoodMcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace FastFoodMcp.Extensions;

public static class McpServerBuilderExtensions
{
    /// <summary>Registers shared tools, schemas and expected-error handling for HTTP and stdio.</summary>
    public static IMcpServerBuilder WithFastFoodTools(this IMcpServerBuilder builder)
    {
        // WithToolsFromAssembly doesn't expose SchemaCreateOptions. Use the SDK's
        // tool factory, preserving attribute metadata and per-invocation DI activation.
        var toolTypes = typeof(ErrorTools).Assembly.GetTypes()
            .Where(type => type.IsDefined(typeof(McpServerToolTypeAttribute)));
        foreach (var type in toolTypes)
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                               BindingFlags.Instance | BindingFlags.Static)
                     .Where(method => method.IsDefined(typeof(McpServerToolAttribute))))
        {
            builder.Services.AddSingleton(services =>
            {
                var options = new McpServerToolCreateOptions
                {
                    Services = services,
                    SchemaCreateOptions = ToolSchema.CreateOptions()
                };
                return method.IsStatic
                    ? McpServerTool.Create(method, options: options)
                    : McpServerTool.Create(method,
                        request => ActivatorUtilities.CreateInstance(request.Services!, type), options);
            });
        }

        // Ordinary tool filters run inside the SDK's automatic exception handler.
        // Catch only our expected failures: bugs, cancellation and protocol errors
        // must retain the SDK's normal handling and logging.
        return builder.WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, cancellationToken) =>
        {
            try
            {
                return await next(request, cancellationToken);
            }
            catch (ExpectedToolException exception)
            {
                request.Services?.GetService<ILoggerFactory>()?
                    .CreateLogger("FastFoodMcp.Tools")
                    .LogInformation("Tool {ToolName} rejected the request: {Reason}", request.Params?.Name, exception.Message);
                return new CallToolResult
                {
                    IsError = true,
                    Content = [new TextContentBlock { Text = exception.Message }]
                };
            }
        }));
    }
}
