using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol.Protocol;
using ZeroAlloc.Mediator.Validation;

namespace Angelia.NET.Mcp;

/// <summary>Builds tool results: JSON text on success, a tool error for an expected failure.</summary>
public static class ToolResults
{
    public static CallToolResult Json<T>(T value, JsonTypeInfo<T> typeInfo) => new()
    {
        Content = [new TextContentBlock { Text = JsonSerializer.Serialize(value, typeInfo) }],
    };

    public static CallToolResult Error(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }],
    };

    public static CallToolResult Error(ValidationError error) =>
        Error(string.Join(' ', error.Failures.Select(f => f.ErrorMessage)));
}
