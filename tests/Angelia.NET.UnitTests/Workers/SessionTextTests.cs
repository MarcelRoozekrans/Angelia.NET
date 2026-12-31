using Angelia.NET.Workers;
using Xunit;

namespace Angelia.NET.UnitTests.Workers;

public sealed class SessionTextTests
{
    [Theory]
    [InlineData("/clear")]
    [InlineData("  /clear")]
    [InlineData("\n\t/clear")]
    [InlineData("\u00a0/clear")]
    [InlineData("\u200b/clear")]
    [InlineData("\ufeff \u200e/clear")]
    [InlineData("/")]
    public void A_prompt_cannot_start_with_a_slash_also_behind_what_is_not_visible(string prompt) =>
        Assert.Contains("must not start with '/'", SessionText.CheckPrompt(prompt), StringComparison.Ordinal);

    [Theory]
    [InlineData("--version")]
    [InlineData("-p")]
    [InlineData("fix /src/app, then run $(ls) ; `id` \"now\" 'please'")]
    [InlineData("first line\n/second line\r\n\tthird")]
    [InlineData("! ls")]
    public void Any_other_text_is_text(string text)
    {
        Assert.Null(SessionText.CheckPrompt(text));
        Assert.Null(SessionText.CheckGoal(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n")]
    [InlineData("a\u001b[31m")]
    [InlineData("a\0b")]
    [InlineData("a\u009bb")]
    public void Blank_text_and_control_characters_are_refused(string text)
    {
        Assert.NotNull(SessionText.CheckPrompt(text));
        Assert.NotNull(SessionText.CheckGoal(text));
    }

    [Fact]
    public void The_limits_hold_and_a_goal_leaves_room_for_the_clause()
    {
        Assert.Null(SessionText.CheckGoal(new string('g', SessionText.MaxGoal)));
        Assert.Contains("at most", SessionText.CheckGoal(new string('g', SessionText.MaxGoal + 1)), StringComparison.Ordinal);
        Assert.Null(SessionText.CheckPrompt(new string('p', SessionText.MaxPrompt)));
        Assert.Contains("at most", SessionText.CheckPrompt(new string('p', SessionText.MaxPrompt + 1)), StringComparison.Ordinal);
        Assert.Equal(4000, SessionText.MaxGoal + SessionText.GoalClause);
    }

    [Theory]
    [InlineData("release notes 1.2", true)]
    [InlineData("Överzicht_a-b", true)]
    [InlineData("--name", false)]
    [InlineData("", false)]
    [InlineData(" a", false)]
    [InlineData("a\nb", false)]
    [InlineData("a;b", false)]
    [InlineData("1234567890123456789012345678901234567890123456789012345678901", false)]
    public void A_name_is_short_and_plain(string name, bool valid) => Assert.Equal(valid, SessionText.CheckName(name) is null);
}
