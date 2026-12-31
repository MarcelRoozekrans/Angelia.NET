using System.Text.RegularExpressions;
using Angelia.NET.Security;
using Xunit;

namespace Angelia.NET.UnitTests.Security;

public sealed class WorkerNamesTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("9.a_b-C", true)]
    [InlineData("", false)]
    [InlineData("-build", false)]
    [InlineData(".git", false)]
    [InlineData("_a", false)]
    [InlineData("a b", false)]
    [InlineData("a/b", false)]
    [InlineData("é", false)]
    public void The_pattern_of_the_contract_says_the_same_as_the_check(string name, bool valid)
    {
        Assert.Equal(valid, WorkerNames.IsValid(name));
        Assert.Equal(valid, Matches(name));
    }

    [Fact]
    public void The_pattern_has_the_same_maximum_length()
    {
        Assert.True(Matches(new string('a', WorkerNames.MaxLength)));
        Assert.False(Matches(new string('a', WorkerNames.MaxLength + 1)));
    }

    private static bool Matches(string name) =>
        Regex.IsMatch(name, WorkerNames.Pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
}
