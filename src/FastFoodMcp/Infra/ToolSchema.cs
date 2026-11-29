using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace FastFoodMcp.Infra;

/// <summary>Schema-only adaptations shared by both transports; serialization stays unchanged.</summary>
public static class ToolSchema
{
    private const string JsonValueReference = "#/$defs/flagJsonValue";

    public static AIJsonSchemaCreateOptions CreateOptions() => new()
    {
        TransformSchemaNode = (context, schema) =>
        {
            // JsonElement represents a JSON value, including an explicit JSON null.
            // Declare its alternatives instead of advertising an unconstrained {} schema.
            if (context.TypeInfo.Type == typeof(JsonElement))
                schema = new JsonObject { ["$ref"] = JsonValueReference };

            // The exporter can skip callbacks for unconstrained JsonElement leaves.
            // Set the value schemas on their containing collection as well.
            if (schema is JsonObject collection)
            {
                if (context.TypeInfo.Type == typeof(List<JsonElement>))
                    collection["items"] = new JsonObject { ["$ref"] = JsonValueReference };
                else if (context.TypeInfo.Type == typeof(Dictionary<string, JsonElement>))
                    collection["additionalProperties"] = new JsonObject { ["$ref"] = JsonValueReference };
            }

            if (schema is JsonObject obj && obj["type"] is JsonArray types)
            {
                obj.Remove("type");
                var alternatives = new JsonArray();
                foreach (var type in types)
                    alternatives.Add(new JsonObject { ["type"] = type!.DeepClone() });

                // Other constraints remain siblings, so they still apply to every branch.
                // Use allOf if the generated schema already has an anyOf constraint.
                if (obj.ContainsKey("anyOf"))
                {
                    var allOf = obj["allOf"] as JsonArray ?? new JsonArray();
                    if (!obj.ContainsKey("allOf")) obj["allOf"] = allOf;
                    allOf.Add(new JsonObject { ["anyOf"] = alternatives });
                }
                else
                {
                    obj["anyOf"] = alternatives;
                }
            }

            if (context.Path.IsEmpty && schema is JsonObject root && UsesJsonValue(root))
            {
                var definitions = root["$defs"] as JsonObject ?? new JsonObject();
                if (!root.ContainsKey("$defs")) root["$defs"] = definitions;
                definitions["flagJsonValue"] = JsonNode.Parse("""
                    {
                      "anyOf": [
                        { "type": "null" },
                        { "type": "boolean" },
                        { "type": "number" },
                        { "type": "string" },
                        { "type": "array", "items": { "$ref": "#/$defs/flagJsonValue" } },
                        { "type": "object", "additionalProperties": { "$ref": "#/$defs/flagJsonValue" } }
                      ]
                    }
                    """);
            }

            return schema;
        }
    };

    private static bool UsesJsonValue(JsonNode? node) => node switch
    {
        JsonObject obj => obj["$ref"]?.GetValue<string>() == JsonValueReference ||
                          obj.Any(property => UsesJsonValue(property.Value)),
        JsonArray array => array.Any(UsesJsonValue),
        _ => false
    };
}
