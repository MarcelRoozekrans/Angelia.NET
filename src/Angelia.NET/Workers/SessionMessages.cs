namespace Angelia.NET.Workers;

/// <summary>The shape of what a session posts on its channel, which the agent's fixed instructions tell it to use.</summary>
public static class SessionMessages
{
    /// <summary>
    /// Matches a result, as a case-insensitive PostgreSQL regular expression: the message starts with <c>Result:</c>
    /// and one of the three outcomes. A session writes Markdown, so signs around the words, as in <c>**Result:** done</c>,
    /// do not matter.
    /// </summary>
    public const string ResultPattern = @"^\W*result\W+(done|failed|blocked)\M";
}
