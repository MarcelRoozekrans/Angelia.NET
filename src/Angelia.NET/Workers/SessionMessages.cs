namespace Angelia.NET.Workers;

/// <summary>The shape of what a session posts on its channel, which the agent's fixed instructions tell it to use.</summary>
public static class SessionMessages
{
    /// <summary>
    /// Matches a result, as a case-insensitive PostgreSQL regular expression: the message starts with <c>Result:</c>
    /// and one of the three outcomes. A session writes Markdown, so its signs around the words, as in
    /// <c>**Result:** done</c>, do not matter. An underscore is one of them, and PostgreSQL counts it as a letter, so the
    /// end of the outcome is written out.
    /// </summary>
    public const string ResultPattern = @"^[\s*_#>`~+-]*result[\s*_`~]*:[\s*_`~]*(done|failed|blocked)(?![*_`~]*[[:alnum:]])";
}
