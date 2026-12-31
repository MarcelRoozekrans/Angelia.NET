using System.Buffers;

namespace Angelia.NET.Security;

/// <summary>What the name of a machine and the key of a folder may look like. Both are shown to hubs and used in paths and messages.</summary>
public static class WorkerNames
{
    public const int MaxLength = 64;

    /// <summary>The rule in words, for an error message.</summary>
    public const string Rule = "1 to 64 letters, digits, '-', '_' or '.', starting with a letter or digit";

    /// <summary>The rule as a regular expression, for the contract.</summary>
    public const string Pattern = "^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$";

    private static readonly SearchValues<char> Allowed =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.");

    public static bool IsValid(ReadOnlySpan<char> name) =>
        name.Length is > 0 and <= MaxLength
        && char.IsAsciiLetterOrDigit(name[0])
        && !name.ContainsAnyExcept(Allowed);
}
