using System.Net;
using ServiceBusExplorer.Core.Abstractions;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>What is open and what each open connection can do, answered per connection and not per kind of broker.</summary>
public class OpenConnectionsRouteTests
{
    private static IProviderCapabilities NothingSupported() =>
        ErrorBodyTests.StubProxy.For<IProviderCapabilities>(m => m.ReturnType == typeof(bool) ? false : m.ReturnType.IsValueType ? Activator.CreateInstance(m.ReturnType) : null);

    [Fact]
    public async Task Two_open_connections_of_one_kind_of_broker_each_answer_their_own_capabilities()
    {
        await using var host = new ProviderRegistryRouteTests.Host();
        host.CapabilitiesOf["emulator"] = NothingSupported();
        await host.SaveAsync("namespace", "emulator");
        await host.SendAsync("POST", "/api/connections/namespace/connect");
        await host.SendAsync("POST", "/api/connections/emulator/connect?keepOthers=true");

        var real = await host.SendAsync("GET", "/api/connections/namespace/capabilities");
        var emulator = await host.SendAsync("GET", "/api/connections/emulator/capabilities");

        Assert.Equal(HttpStatusCode.OK, real.Status);
        Assert.Equal(HttpStatusCode.OK, emulator.Status);
        Assert.Equal((true, true, "AzureServiceBus"), (real.Body.GetProperty("supportsMessageCounts").GetBoolean(), real.Body.GetProperty("supportsSessions").GetBoolean(), real.Body.GetProperty("providerType").GetString()));
        Assert.Equal((false, false, "AzureServiceBus"), (emulator.Body.GetProperty("supportsMessageCounts").GetBoolean(), emulator.Body.GetProperty("supportsSessions").GetBoolean(), emulator.Body.GetProperty("providerType").GetString()));
        Assert.Equal(
            real.Body.EnumerateObject().Select(p => p.Name),
            (await host.SendAsync("GET", "/api/connections/providers/AzureServiceBus/capabilities")).Body.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task The_capabilities_of_a_connection_that_is_not_open_answer_404_with_one_sentence_and_401_without_the_key()
    {
        await using var host = new ProviderRegistryRouteTests.Host();
        await host.SaveAsync("a");

        var notOpen = await host.SendAsync("GET", "/api/connections/a/capabilities");
        using var anonymous = host.Factory.CreateClient();
        using var refused = await anonymous.GetAsync("/api/connections/a/capabilities");
        using var list = await anonymous.GetAsync("/api/connections/open");

        Assert.Equal(HttpStatusCode.NotFound, notOpen.Status);
        Assert.Equal("That connection is not open.", notOpen.Body.GetProperty("message").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    [Fact]
    public async Task The_list_of_open_connections_names_each_with_its_broker_and_says_which_is_active()
    {
        await using var host = new ProviderRegistryRouteTests.Host();
        await host.SaveAsync("a", "b");

        var none = await host.SendAsync("GET", "/api/connections/open");
        await host.SendAsync("POST", "/api/connections/a/connect");
        await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");
        var both = await host.SendAsync("GET", "/api/connections/open");
        await host.SendAsync("POST", "/api/connections/b/disconnect");
        var one = await host.SendAsync("GET", "/api/connections/open");

        Assert.Equal(System.Text.Json.JsonValueKind.Null, none.Body.GetProperty("activeConnectionId").ValueKind);
        Assert.Equal(0, none.Body.GetProperty("connections").GetArrayLength());
        Assert.Equal("b", both.Body.GetProperty("activeConnectionId").GetString());
        Assert.Equal(
            [("a", "host-of-a", "AzureServiceBus", false), ("b", "host-of-b", "AzureServiceBus", true)],
            both.Body.GetProperty("connections").EnumerateArray().Select(c => (c.GetProperty("connectionId").GetString()!, c.GetProperty("target").GetString()!, c.GetProperty("providerType").GetString()!, c.GetProperty("active").GetBoolean())));
        Assert.Equal(("a", 1), (one.Body.GetProperty("activeConnectionId").GetString(), one.Body.GetProperty("connections").GetArrayLength()));
        Assert.Empty(host.Probes["a"].Calls);
    }
}
