using System.Text.Json;
using FastFoodMcp.Infra;
using FastFoodMcp.Models;
using FastFoodMcp.Tools;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace FastFoodMcp.UnitTests.Tools;

public class FlagToolsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"fastfood-flags-{Guid.NewGuid():N}");
    private readonly JsonStore<FlagsData> _store;
    private readonly FlagTools _tools;

    public FlagToolsTests()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "flags.json");
        File.WriteAllText(path, """
            { "flags": [
              { "key": "BooleanFlag", "type": "boolean", "default": false,
                "environments": { "Dev": true } },
              { "key": "VariantFlag", "type": "multivariate", "default": "control",
                "variants": ["control", null, 7.5, true, ["a", null], {"nested": [1, null]}],
                "environments": { "staging": "variant-a" } },
              { "key": "NullFlag", "type": "multivariate", "default": null,
                "variants": null, "environments": {} },
              { "key": "NullOverride", "type": "boolean", "default": true,
                "environments": { "Dev": null } },
              { "key": "EmptyVariants", "type": "multivariate", "default": false,
                "variants": [], "environments": {} }
            ] }
            """);
        _store = new JsonStore<FlagsData>(path, NullLogger.Instance);
        _tools = new FlagTools(_store, NullLogger<FlagTools>.Instance);
    }

    [Fact]
    public void BooleanFromJson_PreservesItsTypeAndUsesCaseInsensitiveOverride()
    {
        var value = _tools.FlagStatus("booleanflag", "DEV").Value!;
        value.Kind.Should().Be("boolean");
        value.BooleanValue.Should().BeTrue();
        value.Json.Should().Be("true");
        _tools.GetFlag("BooleanFlag").Default!.BooleanValue.Should().BeFalse();
    }

    [Fact]
    public void StringFromJson_PreservesItsTypeAndFallsBackToDefault()
    {
        var value = _tools.FlagStatus("VariantFlag", "STAGING").Value!;
        value.Kind.Should().Be("string");
        value.StringValue.Should().Be("variant-a");
        value.Json.Should().Be("\"variant-a\"");
        _tools.FlagStatus("VariantFlag", "unknown").Value!.StringValue.Should().Be("control");
    }

    [Fact]
    public void NullDefault_HasNonNullWrapperAndNullPayload()
    {
        var flag = _tools.GetFlag("NullFlag");
        flag.Default.Kind.Should().Be("null");
        flag.Default.Json.Should().Be("null");
        flag.Default.BooleanValue.Should().BeNull();
        flag.Default.StringValue.Should().BeNull();
        _tools.FlagStatus("NullFlag", "unknown").Value.Kind.Should().Be("null");
    }

    [Fact]
    public void ExplicitNullOverride_DoesNotFallBackToNonNullDefault()
    {
        _tools.FlagStatus("NullOverride", "DEV").Value.Kind.Should().Be("null");
        _tools.FlagStatus("NullOverride", "DEV").Value.Json.Should().Be("null");
        _tools.FlagStatus("NullOverride", "unknown").Value.BooleanValue.Should().BeTrue();
        var output = JsonSerializer.SerializeToElement(_tools.GetFlag("NullOverride"));
        output.GetProperty("environments").GetProperty("Dev").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public void Variants_PreserveMixedJsonValuesIncludingNestedNulls()
    {
        var output = JsonSerializer.SerializeToElement(_tools.GetFlag("VariantFlag"));
        using var expected = JsonDocument.Parse("""
            ["control", null, 7.5, true, ["a", null], {"nested": [1, null]}]
            """);
        JsonElement.DeepEquals(output.GetProperty("variants"), expected.RootElement).Should().BeTrue();
    }

    [Fact]
    public void NullAndEmptyVariantCollections_RemainDistinct()
    {
        var nullVariants = JsonSerializer.SerializeToElement(_tools.GetFlag("NullFlag"));
        var absentVariants = JsonSerializer.SerializeToElement(_tools.GetFlag("BooleanFlag"));
        var emptyVariants = JsonSerializer.SerializeToElement(_tools.GetFlag("EmptyVariants"));
        nullVariants.GetProperty("variants").ValueKind.Should().Be(JsonValueKind.Null);
        absentVariants.GetProperty("variants").ValueKind.Should().Be(JsonValueKind.Null);
        emptyVariants.GetProperty("variants").GetArrayLength().Should().Be(0);
    }

    public void Dispose()
    {
        _store.Dispose();
        Directory.Delete(_directory, recursive: true);
    }
}
