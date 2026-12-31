using System.Net;
using System.Text.Json.Nodes;
using Angelia.NET.Mcp;
using Xunit;

namespace Angelia.NET.IntegrationTests.Security;

/// <summary>Who may call the tools for sessions on machines: only a token of a client in <c>Angelia:Spawn:AllowedClients</c>.</summary>
public sealed class SpawnClientsTests(AngeliaFactory factory) : IClassFixture<AngeliaFactory>
{
    private const string Refusal = "needs an access token of a client that the server allows to start sessions";

    public static TheoryData<string> HubTools => [.. McpTools.All.Where(t => t.SpawnClientsOnly).Select(t => t.Definition.Name)];

    [Theory]
    [MemberData(nameof(HubTools))]
    public async Task Every_other_caller_is_refused(string tool)
    {
        var twoClients = TestIdentityProvider.ValidClaims();
        twoClients["azp"] = new JsonArray(TestIdentityProvider.HubClient, "other");
        var noSubject = TestIdentityProvider.ValidClaims();
        noSubject.Remove("sub");
        noSubject["azp"] = TestIdentityProvider.HubClient;
        using var http = factory.CreateClient();
        string[] refused =
        [
            factory.Secret,
            factory.Identity.CreateToken(),
            factory.Identity.CreateToken("user-1", "other-client"),
            factory.Identity.CreateToken("user-1", TestIdentityProvider.HubClient.ToUpperInvariant()),
            factory.Identity.CreateToken("user-1", ""),
            factory.Identity.CreateToken(noSubject),
        ];

        foreach (var credential in refused)
        {
            using var response = await http.SendToolCallAsync(tool, credential);
            Assert.Contains(Refusal, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // The token handler rejects a token whose azp is a list, before the tool is reached.
        using var byTwoClients = await http.SendToolCallAsync(tool, factory.Identity.CreateToken(twoClients));
        Assert.Equal(HttpStatusCode.Unauthorized, byTwoClients.StatusCode);

        using var byKey = await http.SendToolCallAsync(tool, factory.InboxKey);
        Assert.Contains("An inbox key cannot call", await byKey.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var allowed = await http.SendToolCallAsync(tool, factory.Identity.CreateHubToken());
        Assert.DoesNotContain(Refusal, await allowed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(HubTools))]
    public async Task Without_the_setting_everyone_is_refused(string tool)
    {
        await using var host = new WithoutAllowedClients(factory);
        await host.InitializeAsync();
        using var http = host.CreateClient();

        using var response = await http.SendToolCallAsync(tool, host.Identity.CreateHubToken());

        Assert.Contains(Refusal, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private sealed class WithoutAllowedClients(AngeliaFactory factory) : AngeliaFactory(factory.ConnectionString)
    {
        protected override bool AllowHubClient => false;
    }
}
