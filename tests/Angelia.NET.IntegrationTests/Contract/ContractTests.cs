using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using Angelia.NET.Common;
using Angelia.NET.Workers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Angelia.NET.IntegrationTests.Contract;

/// <summary>
/// The interaction contract in <c>docs/contract/</c> (product-line ADR-262): the host's own
/// <c>tools/list</c> result as <c>mcp-tools.json</c>, its Protected Resource Metadata as
/// <c>oauth-protected-resource.json</c> with placeholders for the host names, the endpoints for the agents on machines as
/// <c>worker-openapi.json</c>, and a README generated from these. The test
/// regenerates them from a running host and fails when the committed files differ.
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
        var workersJson = WorkerOpenApiJson();
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mcp-tools.json"] = toolsJson,
            ["oauth-protected-resource.json"] = metadataJson,
            ["worker-openapi.json"] = workersJson,
            ["README.md"] = Readme(toolsJson, workersJson),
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
            ["ack", "check_session", "inbox", "list_channels", "list_machines", "list_sessions", "post", "read", "send", "spawn_session", "stop_session", "wait"],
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

    /// <summary>The worker endpoints as an OpenAPI document, from the metadata of the endpoints that the host maps.</summary>
    private string WorkerOpenApiJson()
    {
        var error = Content(WorkerJsonContext.Default.WorkerError);
        var paths = new JsonObject();
        foreach (var endpoint in factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<WorkerOperation>() is not null)
            .OrderBy(e => e.RoutePattern.RawText, StringComparer.Ordinal))
        {
            var operation = endpoint.Metadata.GetRequiredMetadata<WorkerOperation>();
            var responses = operation.Response is null
                ? new JsonObject { ["204"] = new JsonObject { ["description"] = "Done." } }
                : new JsonObject { ["200"] = new JsonObject { ["description"] = "Done.", ["content"] = Content(operation.Response) } };
            responses["400"] = new JsonObject { ["description"] = "The request is not valid.", ["content"] = error.DeepClone() };
            responses["401"] = new JsonObject { ["description"] = "No worker key." };
            responses["403"] = new JsonObject { ["description"] = "The key of another machine.", ["content"] = error.DeepClone() };
            if (endpoint.RoutePattern.Parameters.Count > 1)
            {
                responses["404"] = new JsonObject { ["description"] = "This machine has nothing with that id.", ["content"] = error.DeepClone() };
            }

            var method = Assert.Single(endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods);
            paths["/" + endpoint.RoutePattern.RawText!.TrimStart('/')] = new JsonObject
            {
                ["parameters"] = new JsonArray([.. endpoint.RoutePattern.Parameters.Select(p => new JsonObject
                {
                    ["name"] = p.Name,
                    ["in"] = "path",
                    ["required"] = true,
                    ["schema"] = new JsonObject { ["type"] = "string" },
                })]),
                [method.ToLowerInvariant()] = new JsonObject
                {
                    ["summary"] = operation.Summary,
                    ["requestBody"] = new JsonObject { ["required"] = true, ["content"] = Content(operation.Request, operation.Limits) },
                    ["responses"] = responses,
                },
            };
        }

        var document = new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject { ["title"] = "Angelia.NET worker endpoints", ["version"] = "1" },
            ["security"] = new JsonArray(new JsonObject { ["workerKey"] = new JsonArray() }),
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject { ["workerKey"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer" } },
            },
        };
        using var parsed = JsonDocument.Parse(document.ToJsonString());
        return Indent(parsed.RootElement);
    }

    /// <summary>Adds keywords to properties that the type has, also to those of what a list holds.</summary>
    private static void AddToProperties(JsonNode? properties, JsonObject limits)
    {
        foreach (var (property, keywords) in limits)
        {
            Add(properties?[property]?.AsObject() ?? throw new InvalidOperationException($"The request has no '{property}'."), keywords!.AsObject());
        }
    }

    private static void Add(JsonObject schema, JsonObject keywords)
    {
        foreach (var (keyword, value) in keywords)
        {
            switch (keyword)
            {
                case "items":
                    Add(schema[keyword]!.AsObject(), value!.AsObject());
                    break;
                case "properties":
                    AddToProperties(schema[keyword], value!.AsObject());
                    break;
                default:
                    schema[keyword] = value!.DeepClone();
                    break;
            }
        }
    }

    /// <summary>The JSON of <paramref name="type"/>, with the <see cref="WorkerOperation.Limits"/> added to its properties.</summary>
    private static JsonObject Content(JsonTypeInfo type, string limits = "{}")
    {
        var schema = type.GetJsonSchemaAsNode(new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });
        AddToProperties(schema["properties"], JsonNode.Parse(limits)!.AsObject());

        return new() { ["application/json"] = new JsonObject { ["schema"] = schema } };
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
    private static string Readme(string toolsJson, string workersJson)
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

        using var workers = JsonDocument.Parse(workersJson);
        text.Append("\n## Endpoints for agents on machines\n\n")
            .Append("The agent on a machine calls these with its worker key, for its own machine only, and no other credential works: ")
            .Append("[worker-openapi.json](worker-openapi.json). They are not MCP tools.\n\n")
            .Append("| Endpoint | Description |\n")
            .Append("| --- | --- |\n");
        foreach (var path in workers.RootElement.GetProperty("paths").EnumerateObject())
        {
            var operation = path.Value.EnumerateObject().Single(p => !p.NameEquals("parameters"));
            text.Append("| `").Append(operation.Name.ToUpperInvariant()).Append(' ').Append(path.Name).Append("` | ")
                .Append(Cell(operation.Value.GetProperty("summary").GetString())).Append(" |\n");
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
