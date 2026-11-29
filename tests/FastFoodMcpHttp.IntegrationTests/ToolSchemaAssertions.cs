using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Client;

namespace FastFoodMcpHttp.IntegrationTests;

internal static class ToolSchemaAssertions
{
    public static void Verify(IList<McpClientTool> tools)
    {
        foreach (var tool in tools)
        {
            VerifyNode(tool.ProtocolTool.InputSchema, tool.ProtocolTool.InputSchema);
            var output = tool.ProtocolTool.OutputSchema!.Value;
            VerifyNode(output, output);
        }

        var endpointInput = tools.Single(tool => tool.Name == "find_endpoint").ProtocolTool.InputSchema;
        var path = endpointInput.GetProperty("properties").GetProperty("path");
        path.GetProperty("anyOf").EnumerateArray().Select(branch => branch.GetProperty("type").GetString())
            .Should().BeEquivalentTo("string", "null");
        path.GetProperty("default").ValueKind.Should().Be(JsonValueKind.Null);
        endpointInput.GetProperty("required").EnumerateArray().Select(value => value.GetString())
            .Should().BeEquivalentTo("name");

        var flag = tools.Single(tool => tool.Name == "get_flag").ProtocolTool.OutputSchema!.Value;
        flag.GetProperty("required").EnumerateArray().Select(value => value.GetString()).Should().Contain("default");
        flag.GetProperty("properties").GetProperty("default").GetProperty("type").GetString().Should().Be("object");
        flag.GetProperty("properties").GetProperty("variants").GetProperty("items").GetProperty("$ref")
            .GetString().Should().Be("#/$defs/flagJsonValue");
        flag.GetProperty("$defs").GetProperty("flagJsonValue").GetProperty("anyOf")
            .EnumerateArray().Select(branch => branch.GetProperty("type").GetString())
            .Should().BeEquivalentTo("null", "boolean", "number", "string", "array", "object");

        var status = tools.Single(tool => tool.Name == "flag_status").ProtocolTool.OutputSchema!.Value;
        status.GetProperty("required").EnumerateArray().Select(value => value.GetString()).Should().Contain("value");
        status.GetProperty("properties").GetProperty("value").GetProperty("type").GetString().Should().Be("object");
    }

    private static void VerifyNode(JsonElement node, JsonElement root)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("type", out var type)) type.ValueKind.Should().Be(JsonValueKind.String);
            if (node.TryGetProperty("$ref", out var reference))
            {
                var target = root;
                var pointer = reference.GetString()!;
                pointer.Should().StartWith("#/");
                foreach (var segment in pointer[2..].Split('/'))
                    target = target.GetProperty(segment.Replace("~1", "/").Replace("~0", "~"));
                target.ValueKind.Should().Be(JsonValueKind.Object);
            }
            foreach (var keyword in new[] { "properties", "$defs", "patternProperties", "dependentSchemas" })
                if (node.TryGetProperty(keyword, out var map))
                    foreach (var property in map.EnumerateObject()) VerifyNode(property.Value, root);
            foreach (var keyword in new[] { "items", "additionalProperties", "contains", "propertyNames", "not", "if", "then", "else" })
                if (node.TryGetProperty(keyword, out var child)) VerifyNode(child, root);
            foreach (var keyword in new[] { "anyOf", "allOf", "oneOf", "prefixItems" })
                if (node.TryGetProperty(keyword, out var branches))
                    foreach (var branch in branches.EnumerateArray()) VerifyNode(branch, root);
        }
    }
}
