using System.Text.Json.Nodes;
using Angelia.NET.Agent.Configuration;
using Xunit;
using ZeroAlloc.Results;

namespace Angelia.NET.Agent.Tests.Configuration;

public sealed class AgentConfigFileTests : IDisposable
{
    private const string Key = "key-that-must-not-be-shown";

    private readonly TempFolder _folder = new();
    private readonly Dictionary<string, string?> _environment = new(StringComparer.Ordinal);

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_complete_config_is_read_with_the_defaults()
    {
        var result = Load(_ => { });

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error);
        var settings = result.Value;
        Assert.Equal(new Uri("https://angelia.example.com"), settings.Server);
        Assert.Equal("machine-one", settings.Machine);
        Assert.Equal(Key, settings.WorkerKey.Reveal());
        Assert.Equal(_folder.Claude, settings.Claude);
        Assert.Equal("acceptEdits", settings.PermissionMode);
        Assert.Equal(2, settings.MaxSessions);
        Assert.Equal(_folder.Work, Assert.Single(settings.Folders, f => string.Equals(f.Key, "app", StringComparison.Ordinal)).Value);
        Assert.Equal(TimeSpan.FromHours(24), settings.ResultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(15), settings.Heartbeat);
        Assert.DoesNotContain(Key, settings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_time_out_and_the_interval_can_be_set()
    {
        var settings = Load(c =>
        {
            c["result_timeout_hours"] = 0.5;
            c["heartbeat_seconds"] = 60;
        }).Value;

        Assert.Equal(TimeSpan.FromMinutes(30), settings.ResultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.Heartbeat);
    }

    [Fact]
    public void The_key_comes_from_the_environment_or_a_file_or_the_config()
    {
        _folder.Write("worker.key", "from-file\n");
        Assert.Equal("from-file", Load(c => c["worker_key_file"] = "worker.key").Value.WorkerKey.Reveal());

        _environment[AgentConfigFile.KeyVariable] = "from-environment";
        Assert.Equal("from-environment", Load(c => c["worker_key_file"] = "worker.key").Value.WorkerKey.Reveal());
    }

    [Theory]
    [InlineData("server", null)]
    [InlineData("server", "http://angelia.example.com")]
    [InlineData("server", "https://angelia.example.com/mcp")]
    [InlineData("server", "https://user@angelia.example.com")]
    [InlineData("server", "ftp://angelia.example.com")]
    [InlineData("server", "angelia.example.com")]
    [InlineData("machine", null)]
    [InlineData("machine", "a/b")]
    [InlineData("machine", "-a")]
    [InlineData("claude", null)]
    [InlineData("claude", "claude")]
    [InlineData("claude", "/does/not/exist/claude")]
    [InlineData("permission_mode", null)]
    [InlineData("permission_mode", "Plan")]
    [InlineData("permission_mode", "--help")]
    [InlineData("max_sessions", null)]
    [InlineData("max_sessions", 0)]
    [InlineData("max_sessions", 101)]
    [InlineData("result_timeout_hours", 0)]
    [InlineData("result_timeout_hours", 1e9)]
    [InlineData("heartbeat_seconds", 0)]
    [InlineData("heartbeat_seconds", 301)]
    [InlineData("folders", null)]
    [InlineData("worker_key_file", "missing.key")]
    [InlineData("worker_key_file", "worker\0.key")]
    public void An_error_names_the_setting_that_is_wrong(string setting, object? value)
    {
        var result = Load(c => c[setting] = JsonValue.Create(value));

        Assert.False(result.IsSuccess);
        Assert.Contains($"'{setting}'", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://localhost:8080")]
    [InlineData("http://127.0.0.1:8080/")]
    [InlineData("http://[::1]:8080")]
    [InlineData("https://angelia.example.com:8443/")]
    public void Https_and_this_machine_are_fine(string server) => Assert.True(Load(c => c["server"] = server).IsSuccess);

    [Fact]
    public void A_config_without_a_key_or_with_one_that_no_header_can_hold_is_refused()
    {
        Assert.Contains("There is no worker key", Load(c => c.Remove("worker_key")).Error, StringComparison.Ordinal);
        Assert.Contains("There is no worker key", Load(c => c["worker_key"] = "  ").Error, StringComparison.Ordinal);

        var error = Load(c => c["worker_key"] = Key + "\n" + Key).Error;
        Assert.Contains("not visible ASCII", error, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_folder_needs_a_plain_key_and_a_full_path_that_exists()
    {
        Assert.Contains("'folders'", Load(c => c["folders"] = new JsonObject()).Error, StringComparison.Ordinal);
        Assert.Contains("The key '../x'", Load(c => c["folders"] = new JsonObject { ["../x"] = _folder.Work }).Error, StringComparison.Ordinal);
        Assert.Contains("The folder 'app'", Load(c => c["folders"] = new JsonObject { ["app"] = "work" }).Error, StringComparison.Ordinal);
        Assert.Contains("The folder 'app'", Load(c => c["folders"] = new JsonObject { ["app"] = _folder.Work + "/missing" }).Error, StringComparison.Ordinal);
        Assert.Contains("The folder 'app'", Load(c => c["folders"] = new JsonObject { ["app"] = null }).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void There_are_no_more_folders_than_the_server_takes()
    {
        JsonObject Folders(int count) => new(Enumerable.Range(0, count).Select(i => KeyValuePair.Create<string, JsonNode?>($"f{i}", _folder.Work)));

        Assert.True(Load(c => c["folders"] = Folders(100)).IsSuccess);
        Assert.Contains("'folders' must hold at most 100", Load(c => c["folders"] = Folders(101)).Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(UnixFileMode.UserRead)]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherExecute)]
    public void A_command_that_this_user_cannot_execute_is_refused(UnixFileMode mode)
    {
        File.SetUnixFileMode(_folder.Claude, mode);

        Assert.Contains("'claude'", Load(_ => { }).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void All_errors_are_given_at_once()
    {
        var error = AgentConfigFile.Load(_folder.Write("config.json", "{}"), Environment).Error;

        Assert.All(["'server'", "'machine'", "worker key", "'claude'", "'permission_mode'", "'max_sessions'", "'folders'"], s => Assert.Contains(s, error, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"worker_key\": \"" + Key + "\", \"worker_kee\": \"" + Key + "\"}")]
    [InlineData("{\"worker_key\": \"" + Key)]
    [InlineData("{\"worker_key\": [\"" + Key + "\"]}")]
    [InlineData("{\"worker_key\": " + Key + "}")]
    [InlineData("null")]
    [InlineData("")]
    public void A_file_that_is_not_a_config_is_refused_without_quoting_it(string json)
    {
        var result = AgentConfigFile.Load(_folder.Write("config.json", json), Environment);

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain("key-that", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_is_an_error() =>
        Assert.Contains("cannot be read", AgentConfigFile.Load(Path.Combine(_folder.Root, "none.json"), Environment).Error, StringComparison.Ordinal);

    private string? Environment(string name) => _environment.GetValueOrDefault(name);

    private Result<AgentSettings, string> Load(Action<JsonObject> change)
    {
        var config = new JsonObject
        {
            ["server"] = "https://angelia.example.com",
            ["machine"] = "machine-one",
            ["worker_key"] = Key,
            ["claude"] = _folder.Claude,
            ["permission_mode"] = "acceptEdits",
            ["max_sessions"] = 2,
            ["folders"] = new JsonObject { ["app"] = _folder.Work + "/" },
        };
        change(config);
        return AgentConfigFile.Load(_folder.Write("config.json", config.ToJsonString()), Environment);
    }
}
