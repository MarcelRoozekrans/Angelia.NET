using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>The rules that docs/agent-notes.md observed.</summary>
public sealed class FolderTrustTests : IDisposable
{
    private readonly StandIn _claude = new();

    public FolderTrustTests() => _claude.Trust(_claude.Plain);

    public void Dispose() => _claude.Dispose();

    [Fact]
    public void A_folder_counts_by_its_own_entry_or_one_above_it()
    {
        Assert.True(IsAccepted(_claude.Plain));
        Assert.True(IsAccepted(Make("sub/deeper")));

        _claude.Trust(Make("sub"));
        Assert.False(IsAccepted(_claude.Plain));
        Assert.False(IsAccepted(Make("sub-other")));
    }

    [Fact]
    public void In_a_repository_only_the_root_counts()
    {
        var repository = Make("repository");
        Make("repository/.git");
        var inside = Make("repository/src");
        Assert.False(IsAccepted(repository));

        _claude.Trust(repository);
        Assert.True(IsAccepted(repository));
        Assert.True(IsAccepted(inside));

        _claude.Trust(inside);
        Assert.False(IsAccepted(inside));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_worktree_counts_by_the_main_checkout_and_a_submodule_by_itself(bool relative)
    {
        var repository = Make("repository");
        var worktree = Make("worktree");
        var module = Make("repository/module");
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {(relative ? "../repository" : repository)}/.git/worktrees/worktree\n");
        File.WriteAllText(Path.Combine(module, ".git"), "gitdir: ../.git/modules/module\n");

        _claude.Trust(repository);
        Assert.True(IsAccepted(worktree));
        Assert.False(IsAccepted(module));

        _claude.Trust(module);
        Assert.False(IsAccepted(worktree));
        Assert.True(IsAccepted(module));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"projects":[]}""")]
    [InlineData("""{"projects":{"/":1}}""")]
    [InlineData("""{"projects":{"/":{"hasTrustDialogAccepted":"true"}}}""")]
    [InlineData("""{"projects":{"/":{"hasTrustDialogAccepted":false}}}""")]
    public void Anything_but_a_clear_yes_is_a_no(string? config)
    {
        File.Delete(_claude.Paths.ClaudeConfig);
        if (config is not null)
        {
            File.WriteAllText(_claude.Paths.ClaudeConfig, config);
        }

        Assert.False(IsAccepted(_claude.Plain));
    }

    private bool IsAccepted(string folder) => new FolderTrust(_claude.Paths).IsAccepted(folder);

    private string Make(string name) => Directory.CreateDirectory(Path.Combine(_claude.Plain, name)).FullName;
}
