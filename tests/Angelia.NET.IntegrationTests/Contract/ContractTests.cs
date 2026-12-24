using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xunit;

namespace Angelia.NET.IntegrationTests.Contract;

/// <summary>
/// The interaction contract in <c>docs/contract/</c> (product-line ADR-262): the host's own
/// <c>tools/list</c> result as <c>mcp-tools.json</c>, its Protected Resource Metadata as
/// <c>oauth-protected-resource.json</c> with placeholders for the host names, and a README
/// generated from both. The test
/// regenerates both from a running host and fails when the committed files differ.
/// </summary>
public sealed class ContractTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    public const string UpdateVariable = "ANGELIA_UPDATE_CONTRACT";

    private const string RegenerateCommand =
        UpdateVariable + "=1 dotnet test tests/Angelia.NET.IntegrationTests --filter FullyQualifiedName~ContractTests";

    [Fact]
    public async Task The_committed_contract_matches_what_the_host_offers()
    {
        var toolsJson = await ListToolsJsonAsync();
        var metadataJson = await ProtectedResourceMetadataJsonAsync();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mcp-tools.json"] = toolsJson,
            ["oauth-protected-resource.json"] = metadataJson,
            ["README.md"] = Readme(toolsJson),
        };
        var folder = Path.Combine(RepositoryRoot(), "docs", "contract");

        if (string.Equals(Environment.GetEnvironmentVariable(UpdateVariable), "1", StringComparison.Ordinal))
        {
            Directory.CreateDirectory(folder);
            foreach (var (name, content) in files)
            {
                await File.WriteAllTextAsync(Path.Combine(folder, name), content);
            }
        }

        foreach (var (name, content) in files)
        {
            var path = Path.Combine(folder, name);
            var committed = File.Exists(path) ? await File.ReadAllTextAsync(path) : null;
            Assert.True(
                string.Equals(committed, content, StringComparison.Ordinal),
                $"docs/contract/{name} is {(committed is null ? "missing" : "stale")}: it differs from what the host " +
                $"generates. Regenerate the contract with `{RegenerateCommand}` and commit docs/contract/.");
        }

        using var document = JsonDocument.Parse(toolsJson);
        Assert.Equal(
            ["ack", "inbox", "list_channels", "post", "read", "send", "wait"],
            document.RootElement.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>The <c>tools/list</c> result exactly as the host sends it, indented.</summary>
    private async Task<string> ListToolsJsonAsync()
    {
        using var http = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/mcp", UriKind.Relative))
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", factory.Secret);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();

        // Streamable HTTP answers with one server-sent event; its data line is the JSON-RPC response.
        var data = body.Split('\n').Single(l => l.StartsWith("data: ", StringComparison.Ordinal))["data: ".Length..];
        using var message = JsonDocument.Parse(data);
        return Indent(message.RootElement.GetProperty("result"));
    }

    /// <summary>
    /// The metadata as the host serves it, with the test host names replaced by the placeholders
    /// the Spec uses, so the committed file names no real host.
    /// </summary>
    private async Task<string> ProtectedResourceMetadataJsonAsync()
    {
        using var http = factory.CreateClient();
        using var response = await http.GetAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative));
        response.EnsureSuccessStatusCode();
        var body = (await response.Content.ReadAsStringAsync())
            .Replace(TestIdentityProvider.Authority, "https://<auth host>/realms/<realm>", StringComparison.Ordinal)
            .Replace(TestIdentityProvider.Resource, "https://<host>/mcp", StringComparison.Ordinal);
        using var document = JsonDocument.Parse(body);
        return Indent(document.RootElement);
    }

    private static string Indent(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            IndentSize = 2,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            element.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    /// <summary>The human view over the files next to it, with the fixed ADR-262 heading for MCP tools.</summary>
    private static string Readme(string toolsJson)
    {
        using var document = JsonDocument.Parse(toolsJson);
        var text = new StringBuilder()
            .Append("# Angelia.NET interaction contract\n\n")
            .Append("What Angelia.NET offers to the outside, generated from the running host (product-line ADR-262). ")
            .Append("Do not edit these files by hand: `ContractTests` in `tests/Angelia.NET.IntegrationTests` regenerates them ")
            .Append("and fails CI when they are stale. After a tool change, run:\n\n")
            .Append("```sh\n").Append(RegenerateCommand).Append("\n```\n\n")
            .Append("## Sign-in\n\n")
            .Append("Angelia.NET is an OAuth 2.1 resource server. Its Protected Resource Metadata (RFC 9728), served without ")
            .Append("authentication at `/.well-known/oauth-protected-resource/mcp` and `/.well-known/oauth-protected-resource`, ")
            .Append("names the authorization server that issues its access tokens: [oauth-protected-resource.json](oauth-protected-resource.json). ")
            .Append("`<host>`, `<auth host>` and `<realm>` stand for the deployment's own values. A request to `/mcp` without ")
            .Append("credentials gets 401 with a `WWW-Authenticate` header whose `resource_metadata` points to this document.\n\n")
            .Append("## MCP tools\n\n")
            .Append("The `tools/list` result of the MCP server at `/mcp`, over Streamable HTTP: [mcp-tools.json](mcp-tools.json).\n\n")
            .Append("| Tool | Description | Arguments |\n")
            .Append("| --- | --- | --- |\n");

        foreach (var tool in document.RootElement.GetProperty("tools").EnumerateArray().OrderBy(t => t.GetProperty("name").GetString(), StringComparer.Ordinal))
        {
            var schema = tool.GetProperty("inputSchema");
            var required = schema.TryGetProperty("required", out var r)
                ? r.EnumerateArray().Select(e => e.GetString()).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string?>(StringComparer.Ordinal);
            var arguments = schema.TryGetProperty("properties", out var properties)
                ? string.Join(", ", properties.EnumerateObject().Select(p => string.Create(
                    CultureInfo.InvariantCulture,
                    $"`{p.Name}` ({p.Value.GetProperty("type").GetString()}{(required.Contains(p.Name) ? ", required" : string.Empty)})")))
                : string.Empty;

            text.Append("| `").Append(tool.GetProperty("name").GetString()).Append("` | ")
                .Append(Cell(tool.GetProperty("description").GetString()))
                .Append(" | ").Append(arguments.Length == 0 ? "none" : arguments).Append(" |\n");
        }

        return text.ToString();
    }

    private static string Cell(string? value) => (value ?? string.Empty).Replace("|", "\\|", StringComparison.Ordinal);

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Angelia.NET.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root, the folder with Angelia.NET.slnx.");
    }
}
