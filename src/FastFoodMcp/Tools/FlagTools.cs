using System.ComponentModel;
using System.Text.Json;
using FastFoodMcp.Infra;
using FastFoodMcp.Models;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace FastFoodMcp.Tools;

/// <summary>
/// MCP tools for feature flag management.
/// </summary>
[McpServerToolType]
public class FlagTools
{
    private readonly JsonStore<FlagsData> _flagStore;
    private readonly ILogger<FlagTools> _logger;

    public FlagTools(JsonStore<FlagsData> flagStore, ILogger<FlagTools> logger)
    {
        _flagStore = flagStore ?? throw new ArgumentNullException(nameof(flagStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Lists all feature flags, optionally filtered by service.
    /// </summary>
    [McpServerTool(Name = "list_flags", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false), Description("List catalog feature flags, optionally filtered by their primary service")]
    public List<FlagListItem> ListFlags(
        [Description("Optional service name to filter flags by")] string? service = null)
    {
        _logger.LogInformation("ListFlags called, service filter: {Service}", service);

        var flags = _flagStore.Data.Flags;

        if (!string.IsNullOrWhiteSpace(service))
        {
            flags = flags
                .Where(f => string.Equals(f.Service, service, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return flags
            .Select(f => new FlagListItem
            {
                Key = f.Key,
                Service = f.Service,
                Type = f.Type
            })
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Gets full details of a specific feature flag.
    /// </summary>
    [McpServerTool(Name = "get_flag", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false), Description("Get a catalog flag definition; live targeting rules are not evaluated")]
    public GetFlagResponse GetFlag(
        [Description("The unique key/identifier of the feature flag")] string key)
    {
        ToolErrors.RequireText(key, nameof(key));
        _logger.LogInformation("GetFlag called for: {Key}", key);

        var flags = _flagStore.Data.Flags;
        var flag = flags.FirstOrDefault(f =>
            string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

        if (flag == null)
        {
            throw ToolErrors.NotFound("Feature flag", key, flags.Select(flag => flag.Key));
        }

        return new GetFlagResponse
        {
            Key = flag.Key,
            Service = flag.Service,
            Type = flag.Type,
            Default = CreateFlagValue(flag.Default),
            Variants = flag.Variants,
            Owners = flag.Owners,
            Description = flag.Description,
            Environments = flag.Environments
        };
    }

    /// <summary>
    /// Resolves the value of a feature flag in a specific environment.
    /// </summary>
    [McpServerTool(Name = "flag_status", UseStructuredContent = true, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false), Description("Resolve a catalog flag value for an environment, falling back to its default; not a live feature evaluation")]
    public FlagStatusResponse FlagStatus(
        [Description("The unique key/identifier of the feature flag")] string key,
        [Description("The environment name (e.g., 'dev', 'staging', 'prod')")] string environment)
    {
        ToolErrors.RequireText(key, nameof(key));
        ToolErrors.RequireText(environment, nameof(environment));
        _logger.LogInformation("FlagStatus called for: {Key} in {Environment}", 
            key, environment);

        var flags = _flagStore.Data.Flags;
        var flag = flags.FirstOrDefault(f =>
            string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

        if (flag == null)
        {
            throw ToolErrors.NotFound("Feature flag", key, flags.Select(flag => flag.Key));
        }

        // Normalize environment name
        var envKey = environment.ToLowerInvariant();
        
        // Try to get environment-specific value
        object? value = null;
        if (flag.Environments.TryGetValue(envKey, out var envValue))
        {
            value = envValue;
        }
        else
        {
            // Try case-insensitive match
            var envEntry = flag.Environments.FirstOrDefault(kvp =>
                string.Equals(kvp.Key, environment, StringComparison.OrdinalIgnoreCase));

            if (envEntry.Key != null)
            {
                value = envEntry.Value;
            }
            else
            {
                // Environment not found, use default
                value = flag.Default;
                _logger.LogWarning("Environment '{Environment}' not found for flag '{Key}', using default value",
                    environment, key);
            }
        }

        return new FlagStatusResponse
        {
            Key = flag.Key,
            Environment = environment,
            Value = CreateFlagValue(value)
        };
    }

    private static FlagValue CreateFlagValue(object? value)
    {
        // Values deserialized into object are JsonElements, including booleans and strings.
        if (value is JsonElement element)
        {
            value = element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Null => null,
                _ => value
            };
        }

        return value switch
        {
            bool booleanValue => new FlagValue
            {
                Kind = "boolean",
                BooleanValue = booleanValue,
                Json = JsonSerializer.Serialize(booleanValue)
            },
            string stringValue => new FlagValue
            {
                Kind = "string",
                StringValue = stringValue,
                Json = JsonSerializer.Serialize(stringValue)
            },
            null => new FlagValue
            {
                Kind = "null",
                Json = "null"
            },
            _ => new FlagValue
            {
                Kind = "json",
                Json = JsonSerializer.Serialize(value)
            }
        };
    }
}
