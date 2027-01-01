using Angelia.NET.Agent.Sessions;
using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>Runs alone, because it changes the environment of this process, which git in every other test would see too.</summary>
[CollectionDefinition(nameof(GitEnvironmentTests), DisableParallelization = true)]
[Collection(nameof(GitEnvironmentTests))]
public sealed class GitEnvironmentTests : IDisposable
{
    private readonly StandIn _claude = new();

    public void Dispose() => _claude.Dispose();

    [Theory]
    [InlineData("GIT_DIR")]
    [InlineData("GIT_WORK_TREE")]
    [InlineData("GIT_COMMON_DIR")]
    [InlineData("GIT_INDEX_FILE")]
    [InlineData("GIT_OBJECT_DIRECTORY")]
    public async Task Git_looks_at_the_folder_and_not_at_the_repository_of_the_environment(string variable)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        string? clone;
        string? plain;
        Environment.SetEnvironmentVariable(variable, Path.Combine(_claude.Origin, "elsewhere"));
        try
        {
            clone = await Git.RunAsync(_claude.Folder, ["status", "--porcelain"], cts.Token);
            Environment.SetEnvironmentVariable(variable, Path.Combine(_claude.Folder, ".git"));
            plain = await Git.RunAsync(_claude.Plain, ["rev-parse", "--git-dir"], cts.Token);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        Assert.Equal("", clone);
        Assert.Null(plain);
    }
}
