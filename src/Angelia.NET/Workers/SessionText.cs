using System.Globalization;
using System.Text;

namespace Angelia.NET.Workers;

/// <summary>
/// What a hub may hand to a session as a goal, a prompt or a name. The text is only ever text: the agent puts it
/// behind fixed text of its own, so it can become neither a flag nor a command. These checks refuse what cannot be
/// meant as text in the first place.
/// </summary>
public static class SessionText
{
    /// <summary>What <c>/goal</c> accepts, in characters.</summary>
    public const int MaxCondition = 4000;

    /// <summary>What is left of <see cref="MaxCondition"/> for the clause that the agent adds.</summary>
    public const int GoalClause = 800;

    public const int MaxGoal = MaxCondition - GoalClause;

    /// <summary>Well under what Linux accepts as one argument of a process, 128 KiB, also when every character takes three bytes.</summary>
    public const int MaxPrompt = 20_000;

    public const int MaxName = 60;

    /// <summary>Why <paramref name="goal"/> is refused, or null when it is fine.</summary>
    public static string? CheckGoal(string goal) => Check("goal", goal, MaxGoal);

    /// <summary>Why <paramref name="prompt"/> is refused, or null when it is fine.</summary>
    public static string? CheckPrompt(string prompt) =>
        Check("prompt", prompt, MaxPrompt)
        ?? (StartsWithSlash(prompt) ? "'prompt' must not start with '/': a hub cannot run a slash command. Use 'goal' for a goal." : null);

    /// <summary>Why <paramref name="name"/> is refused, or null when it is fine.</summary>
    public static string? CheckName(string name) =>
        name.Length is > 0 and <= MaxName
        && char.IsLetterOrDigit(name[0])
        && name.All(static c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.')
            ? null
            : $"'name' must be 1 to {MaxName} letters, digits, spaces, '-', '_' or '.', starting with a letter or digit.";

    private static string? Check(string field, string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return $"'{field}' must not be empty.";
        }

        if (text.Length > max)
        {
            return string.Create(CultureInfo.InvariantCulture, $"'{field}' must be at most {max} characters, and has {text.Length}.");
        }

        return text.Any(static c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
            ? $"'{field}' must not hold control characters other than line breaks and tabs."
            : null;
    }

    /// <summary>Looks past everything that Claude Code or a terminal may drop: white space and invisible formatting characters.</summary>
    private static bool StartsWithSlash(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (!Rune.IsWhiteSpace(rune) && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.Control))
            {
                return rune.Value == '/';
            }
        }

        return false;
    }
}
