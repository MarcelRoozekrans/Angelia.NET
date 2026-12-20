using System.Globalization;
using System.Text.Json;

namespace Angelia.NET.Mcp;

/// <summary>
/// Reads a tool call's arguments and collects every problem, so a client sees all of them in one
/// tool error instead of an exception.
/// </summary>
public sealed class ToolArguments(IDictionary<string, JsonElement>? arguments)
{
    private List<string>? _errors;

    public bool HasErrors => _errors is not null;

    public string Errors => _errors is null ? string.Empty : string.Join(' ', _errors);

    public string RequiredString(string name)
    {
        if (!TryGet(name, out var element))
        {
            AddError($"'{name}' is required.");
            return string.Empty;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            AddError($"'{name}' must be a string.");
            return string.Empty;
        }

        return element.GetString() ?? string.Empty;
    }

    public long OptionalInt64(string name, long defaultValue)
    {
        if (!TryGet(name, out var element))
        {
            return defaultValue;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value))
        {
            return value;
        }

        AddError($"'{name}' must be an integer.");
        return defaultValue;
    }

    public int OptionalInt32(string name, int defaultValue)
    {
        var value = OptionalInt64(name, defaultValue);
        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }

    private bool TryGet(string name, out JsonElement element)
    {
        if (arguments is not null && arguments.TryGetValue(name, out element) && element.ValueKind != JsonValueKind.Null)
        {
            return true;
        }

        element = default;
        return false;
    }

    private void AddError(string message) => (_errors ??= []).Add(message);
}
