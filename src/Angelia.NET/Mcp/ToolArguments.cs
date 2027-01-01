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

    /// <summary>Refuses every argument that is not in <paramref name="names"/>, so a caller learns that a field it counts on does not exist.</summary>
    public void AllowOnly(IReadOnlyList<string> names)
    {
        foreach (var name in arguments?.Keys ?? [])
        {
            if (!names.Contains(name, StringComparer.Ordinal))
            {
                AddError($"'{name}' is not a field of this tool. Its fields are: {string.Join(", ", names)}.");
            }
        }
    }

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

    /// <summary>The string argument <paramref name="name"/>, or null when it is missing or null.</summary>
    public string? OptionalString(string name)
    {
        if (!TryGet(name, out var element))
        {
            return null;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            AddError($"'{name}' must be a string.");
            return null;
        }

        return element.GetString();
    }

    /// <summary>The list of strings <paramref name="name"/>, empty when it is missing or null.</summary>
    public IReadOnlyList<string> OptionalStrings(string name)
    {
        if (!TryGet(name, out var element))
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array || element.EnumerateArray().Any(static e => e.ValueKind != JsonValueKind.String))
        {
            AddError($"'{name}' must be a list of strings.");
            return [];
        }

        return [.. element.EnumerateArray().Select(static e => e.GetString()!)];
    }

    public long RequiredInt64(string name)
    {
        if (!TryGet(name, out var element))
        {
            AddError($"'{name}' is required.");
            return 0;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var value))
        {
            return value;
        }

        AddError($"'{name}' must be an integer.");
        return 0;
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

    /// <summary>
    /// The subject whose inboxes a call to <c>send</c>, <c>inbox</c> or <c>ack</c> acts on. A call
    /// with an access token always uses its own subject: passing <c>subject</c> is an error, so a
    /// token never reaches another subject's inbox, and a token without a <c>sub</c> has no inbox
    /// at all. A call with an inbox key uses the key's subject, and may pass only that one. A call
    /// with the shared secret uses the optional <c>subject</c> argument, or the
    /// secret scope, null, without it.
    /// </summary>
    public string? InboxSubject(ToolCaller caller)
    {
        const string name = "subject";
        if (caller.ByToken)
        {
            // Any 'subject' key counts, null included: a token caller may not pass it at all.
            if (arguments?.ContainsKey(name) == true)
            {
                AddError($"'{name}' is only allowed with the shared secret; a call with an access token uses its own subject.");
            }
            else if (caller.Subject is null)
            {
                AddError("The access token has no 'sub' claim, so it has no inbox.");
            }

            return caller.Subject;
        }

        var named = OptionalString(name);
        if (named is not null && string.IsNullOrWhiteSpace(named))
        {
            AddError($"'{name}' must not be empty.");
        }
        else if (caller.InboxKey is { } key)
        {
            if (named is not null && !string.Equals(named, key.Subject, StringComparison.Ordinal))
            {
                AddError($"'{name}' is not the subject this inbox key is for.");
            }

            return key.Subject;
        }

        return named;
    }

    /// <summary>The inbox a call reads: the required argument <c>name</c>, which for an inbox key must be the key's own inbox.</summary>
    public string InboxName(ToolCaller caller)
    {
        const string name = "name";
        var inbox = RequiredString(name);
        if (!HasErrors && caller.InboxKey is { } key && !string.Equals(inbox, key.Name, StringComparison.Ordinal))
        {
            AddError($"'{name}' is not the inbox this inbox key is for.");
        }

        return inbox;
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
