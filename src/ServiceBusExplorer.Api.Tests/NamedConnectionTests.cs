using System.Net;
using ServiceBusExplorer.Api.Controllers;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>
/// With two connections open, a request that names one in X-Connection-Id reaches that broker and never the other,
/// on every route that reaches a broker; one that names none acts on the active one; one that names a connection
/// that is not open is refused and reaches neither.
/// </summary>
public class NamedConnectionTests
{
    private static readonly string[] Controllers = ["Queues", "Topics", "Sessions", "Namespace", "Monitoring"];

    private static async Task<ProviderRegistryRouteTests.Host> TwoOpenAsync()
    {
        var host = new ProviderRegistryRouteTests.Host { EverythingSupported = true };
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");
        await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");
        Assert.Equal("b", ConnectionsController.Registry.Active.ConnectionId);
        return host;
    }

    private static List<BrokerRoutes.Route> Routes(ProviderRegistryRouteTests.Host host)
    {
        var routes = BrokerRoutes.Of(host.Factory.Services, Controllers).Where(r => !r.Name.Contains("Monitoring.GetSnapshot") && !r.Name.Contains("Monitoring.GetHistory")).ToList();
        Assert.True(routes.Count >= 70, $"only {routes.Count} routes were found");
        return routes;
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public async Task Every_route_reaches_the_connection_the_request_names_and_never_the_other(string named, string other)
    {
        await using var host = await TwoOpenAsync();
        var wrong = new List<string>();

        foreach (var route in Routes(host))
        {
            host.Probes[named].Calls.Clear();
            host.Probes[other].Calls.Clear();

            var (status, _, body) = await BrokerRoutes.SendAsync(host.Client, route.Request(named));

            if (host.Probes[other].Calls.Count > 0) wrong.Add($"{route.Name}: reached the other connection with {string.Join(", ", host.Probes[other].Calls)}");
            else if (host.Probes[named].Calls.Count == 0) wrong.Add($"{route.Name}: reached no broker, {(int)status} {body}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public async Task A_request_that_names_no_connection_reaches_the_active_one_as_every_request_did()
    {
        await using var host = await TwoOpenAsync();
        var wrong = new List<string>();

        foreach (var route in Routes(host))
        {
            host.Probes["a"].Calls.Clear();
            host.Probes["b"].Calls.Clear();

            await BrokerRoutes.SendAsync(host.Client, route.Request());

            if (host.Probes["a"].Calls.Count > 0 || host.Probes["b"].Calls.Count == 0) wrong.Add(route.Name);
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Theory]
    [InlineData("never-opened")]
    [InlineData("A")]
    public async Task A_request_that_names_a_connection_that_is_not_open_is_refused_with_one_sentence_and_reaches_no_broker(string named)
    {
        await using var host = await TwoOpenAsync();
        var wrong = new List<string>();

        foreach (var route in Routes(host))
        {
            var (status, message, body) = await BrokerRoutes.SendAsync(host.Client, route.Request(named));

            if (status != HttpStatusCode.Conflict || message != "That connection is not open.") wrong.Add($"{route.Name}: {(int)status} {body}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.Empty(host.Probes["a"].Calls);
        Assert.Empty(host.Probes["b"].Calls);
    }

    [Fact]
    public async Task A_connection_closed_after_it_was_named_is_refused_and_the_other_is_not_used_in_its_place()
    {
        await using var host = await TwoOpenAsync();
        await host.SendAsync("POST", "/api/connections/a/disconnect");
        host.Probes["b"].Calls.Clear();

        var (status, message, _) = await BrokerRoutes.SendAsync(host.Client, new BrokerRoutes.Route("purge", "DELETE", "/api/queues/orders/messages", null).Request("a"));

        Assert.Equal((HttpStatusCode.Conflict, "That connection is not open."), (status, message));
        Assert.Empty(host.Probes["b"].Calls);
    }

    [Fact]
    public async Task What_the_app_did_is_recorded_under_the_connection_the_request_named_not_under_the_active_one()
    {
        await using var host = await TwoOpenAsync();

        await BrokerRoutes.SendAsync(host.Client, new BrokerRoutes.Route("purge", "DELETE", "/api/queues/orders/messages", null).Request("a"));
        await BrokerRoutes.SendAsync(host.Client, new BrokerRoutes.Route("purge", "DELETE", "/api/queues/billing/messages", null).Request());
        var read = await host.SendAsync("GET", "/api/history/operations");

        Assert.Equal(
            [("a", "orders"), ("b", "billing")],
            read.Body.GetProperty("operations").EnumerateArray().Select(o => (o.GetProperty("connection").GetString()!, o.GetProperty("entity").GetString()!)).OrderBy(o => o.Item1));
        Assert.Equal(["PurgeMessagesAsync"], host.Probes["a"].Calls);
        Assert.Equal(["PurgeMessagesAsync"], host.Probes["b"].Calls);
    }

    [Fact]
    public async Task The_hours_of_the_history_are_those_of_the_connection_the_request_names_and_refused_when_it_is_not_open()
    {
        await using var host = await TwoOpenAsync();
        var history = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ServiceBusExplorer.Api.History.HistoryService>(host.Factory.Services);
        history.Record(new ServiceBusExplorer.Api.History.HistoryCountReading(DateTimeOffset.UtcNow, "a", 1, 0, 30));
        history.Record(new ServiceBusExplorer.Api.History.HistoryCountReading(DateTimeOffset.UtcNow, "b", 1, 0, 900));

        async Task<(HttpStatusCode Status, long Broker)> HoursAsync(string? named)
        {
            using var request = new BrokerRoutes.Route("hours", "GET", "/api/history/hours", null).Request(named);
            using var response = await host.Client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.OK) return (response.StatusCode, -1);
            var hours = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("hours");
            return (response.StatusCode, hours.EnumerateArray().Sum(h => h.GetProperty("broker").ValueKind == System.Text.Json.JsonValueKind.Null ? 0 : h.GetProperty("broker").GetInt64()));
        }

        Assert.Equal((HttpStatusCode.OK, 30L), await HoursAsync("a"));
        Assert.Equal((HttpStatusCode.OK, 900L), await HoursAsync(null));
        Assert.Equal(HttpStatusCode.Conflict, (await HoursAsync("never-opened")).Status);
    }

    [Fact]
    public async Task A_request_that_names_two_connections_is_refused_and_reaches_neither()
    {
        await using var host = await TwoOpenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/queues/orders/messages");
        request.Headers.Add("X-Connection-Id", ["a", "b"]);

        var (status, message, _) = await BrokerRoutes.SendAsync(host.Client, request);

        Assert.Equal((HttpStatusCode.Conflict, "That connection is not open."), (status, message));
        Assert.Empty(host.Probes["a"].Calls);
        Assert.Empty(host.Probes["b"].Calls);
    }

    [Fact]
    public async Task The_snapshot_the_history_of_snapshots_and_the_count_of_a_purge_are_those_of_the_connection_the_request_names()
    {
        await using var host = await TwoOpenAsync();
        var store = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ServiceBusExplorer.Api.Monitoring.MonitoringStore>(host.Factory.Services);
        foreach (var (id, waiting) in new[] { ("a", 11L), ("b", 22L) })
            store.Add(new ServiceBusExplorer.Api.Monitoring.MonitoringSnapshot
            {
                Source = ConnectionsController.Registry.Get(id),
                Queues = [new ServiceBusExplorer.Api.Monitoring.MonitoringEntityDto { Name = "orders", ActiveMessageCount = waiting }],
            });

        async Task<System.Text.Json.JsonElement> GetAsync(string path, string? named)
        {
            using var request = new BrokerRoutes.Route(path, "GET", path, null).Request(named);
            using var response = await host.Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        }

        long Waiting(System.Text.Json.JsonElement snapshot) => snapshot.GetProperty("queues")[0].GetProperty("activeMessageCount").GetInt64();

        Assert.Equal(11, Waiting((await GetAsync("/api/monitoring/snapshot", "a")).GetProperty("snapshot")));
        Assert.Equal(22, Waiting((await GetAsync("/api/monitoring/snapshot", null)).GetProperty("snapshot")));
        Assert.Equal(11, Waiting((await GetAsync("/api/monitoring/history", "a"))[0]));
        Assert.Equal(22, Waiting((await GetAsync("/api/monitoring/history", "b"))[0]));

        await BrokerRoutes.SendAsync(host.Client, new BrokerRoutes.Route("purge", "DELETE", "/api/queues/orders/messages", null).Request("a"));
        var purge = Assert.Single((await host.SendAsync("GET", "/api/history/operations")).Body.GetProperty("operations").EnumerateArray());
        Assert.Equal(("a", 11), (purge.GetProperty("connection").GetString(), purge.GetProperty("count").GetInt32()));
    }
}
