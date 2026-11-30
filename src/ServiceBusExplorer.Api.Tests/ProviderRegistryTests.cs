using System.Reflection;
using Microsoft.Extensions.Logging;
using ServiceBusExplorer.Api.Connections;
using ServiceBusExplorer.Core.Abstractions;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>The registry of open providers: which is active, what a close disposes, and when.</summary>
public class ProviderRegistryTests
{
    /// <summary>A provider that records every call made to it, and can fail its disconnect.</summary>
    public class Probe : DispatchProxy
    {
        public List<string> Calls { get; } = [];
        public Exception? DisconnectFailure { get; set; }
        public string Target { get; set; } = "target";
        public IProviderCapabilities? Capabilities { get; set; }
        public Func<Task<IEnumerable<IQueueEntity>>>? Queues { get; set; }

        public static (IMessagingProvider Provider, Probe Probe) Create()
        {
            var provider = Create<IMessagingProvider, Probe>();
            return (provider, (Probe)(object)provider);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case "get_CurrentTarget": return Target;
                case "get_ProviderType": return ServiceBusExplorer.Core.Providers.ProviderType.AzureServiceBus;
                case "get_IsConnected": return true;
                case "get_Capabilities": return Capabilities ?? ServiceBusExplorer.Core.Providers.Azure.AzureProviderCapabilities.Instance;
            }

            Calls.Add(targetMethod.Name);
            return targetMethod.Name switch
            {
                nameof(IMessagingProvider.GetQueuesAsync) => Queues?.Invoke() ?? Task.FromResult<IEnumerable<IQueueEntity>>([]),
                nameof(IMessagingProvider.DisconnectAsync) => DisconnectFailure is null ? Task.CompletedTask : Task.FromException(DisconnectFailure),
                nameof(IMessagingProvider.PurgeMessagesAsync) => Task.CompletedTask,
                nameof(IAsyncDisposable.DisposeAsync) => ValueTask.CompletedTask,
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }
    }

    private static readonly string[] Closed = [nameof(IMessagingProvider.DisconnectAsync), nameof(IAsyncDisposable.DisposeAsync)];

    [Fact]
    public async Task Opening_a_provider_closes_the_one_before_and_makes_the_new_one_active_as_connecting_always_did()
    {
        var registry = new ProviderRegistry();
        var (first, firstProbe) = Probe.Create();
        var (second, secondProbe) = Probe.Create();

        Assert.True(await registry.OpenAsync("a", first));
        Assert.True(await registry.OpenAsync("b", second));

        Assert.Equal((second, "b"), registry.Active);
        Assert.Equal([("b", second)], registry.Open.Select(o => (o.ConnectionId!, o.Provider)));
        Assert.Null(registry.Get("a"));
        Assert.Equal(Closed, firstProbe.Calls);
        Assert.Empty(secondProbe.Calls);
    }

    [Fact]
    public async Task Keeping_the_others_leaves_every_provider_open_each_found_by_its_connection_and_the_newest_active()
    {
        var registry = new ProviderRegistry();
        var (first, firstProbe) = Probe.Create();
        var (second, _) = Probe.Create();

        await registry.OpenAsync("a", first);
        Assert.True(await registry.OpenAsync("b", second, keepOthers: true));

        Assert.Equal((second, "b"), registry.Active);
        Assert.Same(first, registry.Get("a"));
        Assert.Same(second, registry.Get("b"));
        Assert.Equal(["a", "b"], registry.Open.Select(o => o.ConnectionId));
        Assert.Empty(firstProbe.Calls);
    }

    [Fact]
    public async Task Opening_again_a_connection_that_is_open_replaces_its_provider_and_closes_only_that_one()
    {
        var registry = new ProviderRegistry();
        var (other, otherProbe) = Probe.Create();
        var (old, oldProbe) = Probe.Create();
        var (again, _) = Probe.Create();
        await registry.OpenAsync("other", other);
        await registry.OpenAsync("a", old, keepOthers: true);

        Assert.True(await registry.OpenAsync("a", again, keepOthers: true));

        Assert.Same(again, registry.Get("a"));
        Assert.Equal(2, registry.Open.Count);
        Assert.Equal(Closed, oldProbe.Calls);
        Assert.Empty(otherProbe.Calls);
    }

    [Fact]
    public async Task One_more_than_the_limit_is_refused_and_changes_nothing_and_the_refused_provider_is_left_to_its_caller()
    {
        var registry = new ProviderRegistry();
        for (var i = 0; i < ProviderRegistry.MaxOpen; i++) await registry.OpenAsync($"c{i}", Probe.Create().Provider, keepOthers: true);
        var active = registry.Active;
        var (extra, extraProbe) = Probe.Create();

        var opened = await registry.OpenAsync("extra", extra, keepOthers: true);

        Assert.False(opened);
        Assert.Equal(ProviderRegistry.MaxOpen, registry.Open.Count);
        Assert.Equal(active, registry.Active);
        Assert.Null(registry.Get("extra"));
        Assert.Empty(extraProbe.Calls);
        Assert.True(await registry.OpenAsync("c3", Probe.Create().Provider, keepOthers: true), "a connection already open is replaced, not counted twice");
        Assert.True(await registry.OpenAsync("extra", extra), "without keeping the others it replaces them all");
        Assert.Single(registry.Open);
    }

    [Fact]
    public async Task Closing_one_connection_closes_only_its_provider_and_the_one_opened_last_among_the_rest_becomes_active()
    {
        var registry = new ProviderRegistry();
        var (first, firstProbe) = Probe.Create();
        var (second, secondProbe) = Probe.Create();
        var (third, thirdProbe) = Probe.Create();
        await registry.OpenAsync("a", first);
        await registry.OpenAsync("b", second, keepOthers: true);
        await registry.OpenAsync("c", third, keepOthers: true);

        Assert.True(await registry.CloseAsync("a"));
        Assert.Equal((third, "c"), registry.Active);
        Assert.True(await registry.CloseAsync("c"));

        Assert.Equal((second, "b"), registry.Active);
        Assert.Equal(Closed, firstProbe.Calls);
        Assert.Equal(Closed, thirdProbe.Calls);
        Assert.Empty(secondProbe.Calls);
        Assert.False(await registry.CloseAsync("a"), "a connection that is not open");
        Assert.False(await registry.CloseAsync("never"));
    }

    [Fact]
    public async Task Closing_the_active_one_with_nothing_open_answers_false_and_closing_all_closes_each_once()
    {
        var registry = new ProviderRegistry();
        Assert.False(await registry.CloseActiveAsync());
        Assert.Equal((null, null), registry.Active);
        Assert.Null(registry.Lease());

        var (first, firstProbe) = Probe.Create();
        var (second, secondProbe) = Probe.Create();
        await registry.OpenAsync("a", first);
        await registry.OpenAsync("b", second, keepOthers: true);
        Assert.True(await registry.CloseActiveAsync());
        Assert.Equal((first, "a"), registry.Active);

        await registry.CloseAllAsync();
        await registry.CloseAllAsync();

        Assert.Empty(registry.Open);
        Assert.Equal((null, null), registry.Active);
        Assert.Equal(Closed, firstProbe.Calls);
        Assert.Equal(Closed, secondProbe.Calls);
    }

    [Fact]
    public async Task A_provider_a_request_still_uses_is_closed_only_when_the_last_request_lets_go_and_then_once()
    {
        var registry = new ProviderRegistry();
        var (old, oldProbe) = Probe.Create();
        var (next, _) = Probe.Create();
        await registry.OpenAsync("a", old);
        var firstRequest = registry.Lease()!;
        var secondRequest = registry.Lease()!;

        await registry.OpenAsync("b", next);
        Assert.Equal((next, "b"), registry.Active);
        Assert.Empty(oldProbe.Calls);

        await firstRequest.DisposeAsync();
        await firstRequest.DisposeAsync();
        Assert.Empty(oldProbe.Calls);

        await secondRequest.DisposeAsync();
        Assert.Equal(Closed, oldProbe.Calls);
    }

    [Fact]
    public async Task A_lease_let_go_while_its_provider_stays_open_closes_nothing()
    {
        var registry = new ProviderRegistry();
        var (provider, probe) = Probe.Create();
        await registry.OpenAsync("a", provider);

        await registry.Lease()!.DisposeAsync();

        Assert.Empty(probe.Calls);
        Assert.Same(provider, registry.Get("a"));
    }

    private sealed class Lines : ILogger
    {
        public List<string> Text { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Text.Add($"{logLevel}: {formatter(state, exception)} {exception}");
    }

    [Fact]
    public async Task A_provider_that_fails_to_disconnect_still_leaves_and_the_failure_is_logged_by_its_type_only()
    {
        var log = new Lines();
        var registry = new ProviderRegistry { Logger = log };
        var (old, oldProbe) = Probe.Create();
        oldProbe.DisconnectFailure = new InvalidOperationException("SENTINEL amqps://user:secret@broker");
        var (next, _) = Probe.Create();
        await registry.OpenAsync("a", old);

        Assert.True(await registry.OpenAsync("b", next));

        Assert.Equal((next, "b"), registry.Active);
        Assert.Equal("Warning: Error disposing a messaging provider (InvalidOperationException) ", Assert.Single(log.Text));
    }

    [Fact]
    public async Task Making_another_open_connection_the_active_one_closes_nothing_and_a_connection_that_is_not_open_cannot_be_made_active()
    {
        var registry = new ProviderRegistry();
        var (first, firstProbe) = Probe.Create();
        var (second, secondProbe) = Probe.Create();
        await registry.OpenAsync("a", first);
        await registry.OpenAsync("b", second, keepOthers: true);

        Assert.True(registry.Activate("a"));
        Assert.Equal((first, "a"), registry.Active);
        Assert.False(registry.Activate("never"));
        Assert.False(registry.Activate("A"));

        Assert.Equal((first, "a"), registry.Active);
        Assert.Equal(["a", "b"], registry.Open.Select(o => o.ConnectionId));
        Assert.Empty(firstProbe.Calls);
        Assert.Empty(secondProbe.Calls);
    }

    [Fact]
    public async Task A_deleted_connection_leaves_its_provider_open_and_active_with_no_id()
    {
        var registry = new ProviderRegistry();
        var (provider, probe) = Probe.Create();
        await registry.OpenAsync("a", provider);

        registry.Detach("a");

        Assert.Equal((provider, null), registry.Active);
        Assert.Null(registry.Get("a"));
        Assert.Empty(probe.Calls);
    }
}

/// <summary>The registry behind the routes: connect, connect keeping the others, disconnect one, the limit, a call in flight and shutdown.</summary>
public class ProviderRegistryRouteTests
{
    internal sealed class Host : IAsyncDisposable
    {
        private readonly ApiFactory _base = new();

        public HistoryLog Log { get; } = new();
        public HashSet<string> FailToDisconnect { get; } = [];
        public bool EverythingSupported { get; set; }
        public Dictionary<string, IProviderCapabilities> CapabilitiesOf { get; } = [];

        public Host()
        {
            var providers = McpToolTests.ArgsProxy.For<ServiceBusExplorer.Core.Providers.IProviderFactory>((m, args) =>
                m.Name == nameof(ServiceBusExplorer.Core.Providers.IProviderFactory.CreateConnectedProviderAsync)
                    ? Task.FromResult(ProviderOf(((ServiceBusExplorer.Core.Models.ServiceBusConnection)args[0]!).Id))
                    : throw new NotSupportedException(m.Name));
            Factory = _base.WithWebHostBuilder(b => Microsoft.AspNetCore.TestHost.WebHostBuilderExtensions.ConfigureTestServices(b, s =>
            {
                Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(s, providers);
                Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<ILoggerProvider>(s, Log);
            }));
            Client = Factory.CreateClient();
            Client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
        }

        public Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory { get; }
        public HttpClient Client { get; }
        public Dictionary<string, ProviderRegistryTests.Probe> Probes { get; } = [];

        private IMessagingProvider ProviderOf(string id)
        {
            var (provider, probe) = ProviderRegistryTests.Probe.Create();
            probe.Target = $"host-of-{id}";
            if (EverythingSupported) probe.Capabilities = ErrorBodyTests.StubProxy.For<IProviderCapabilities>(m => m.ReturnType == typeof(bool) ? true : m.ReturnType.IsValueType ? Activator.CreateInstance(m.ReturnType) : null);
            if (CapabilitiesOf.TryGetValue(id, out var declared)) probe.Capabilities = declared;
            if (FailToDisconnect.Contains(id)) probe.DisconnectFailure = new InvalidOperationException("SENTINEL amqps://user:secret@broker");
            Probes[id] = probe;
            return provider;
        }

        public async Task<(System.Net.HttpStatusCode Status, System.Text.Json.JsonElement Body)> SendAsync(string method, string path)
        {
            using var response = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
            var text = await response.Content.ReadAsStringAsync();
            return (response.StatusCode, text.Length == 0 ? default : System.Text.Json.JsonDocument.Parse(text).RootElement.Clone());
        }

        public async Task SaveAsync(params string[] ids)
        {
            var connections = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ServiceBusExplorer.Core.Services.IConnectionManager>(Factory.Services);
            foreach (var id in ids)
                await connections.SaveConnectionAsync(new ServiceBusExplorer.Core.Models.ServiceBusConnection { Id = id, Name = id, ConnectionString = "Endpoint=sb://fake/" });
        }

        public async ValueTask DisposeAsync()
        {
            await ServiceBusExplorer.Api.Controllers.ConnectionsController.Registry.CloseAllAsync();
            Client.Dispose();
            Factory.Dispose();
            _base.Dispose();
        }
    }

    private static readonly string[] Closed = [nameof(IMessagingProvider.DisconnectAsync), nameof(IAsyncDisposable.DisposeAsync)];

    [Fact]
    public async Task Connecting_as_always_closes_the_connection_before_and_the_status_names_the_new_one()
    {
        await using var host = new Host();
        await host.SaveAsync("a", "b");

        await host.SendAsync("POST", "/api/connections/a/connect");
        var connected = await host.SendAsync("POST", "/api/connections/b/connect");
        var status = await host.SendAsync("GET", "/api/connections/status");

        Assert.Equal(System.Net.HttpStatusCode.OK, connected.Status);
        Assert.Equal(("b", "host-of-b"), (status.Body.GetProperty("connectionId").GetString(), status.Body.GetProperty("target").GetString()));
        Assert.Equal(Closed, host.Probes["a"].Calls);
        Assert.Empty(host.Probes["b"].Calls);
    }

    [Fact]
    public async Task Connecting_and_keeping_the_others_leaves_both_open_and_disconnecting_one_closes_only_that_one()
    {
        await using var host = new Host();
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");

        var kept = await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");
        var open = ServiceBusExplorer.Api.Controllers.ConnectionsController.Registry.Open.Select(o => o.ConnectionId).ToList();
        var closed = await host.SendAsync("POST", "/api/connections/b/disconnect");
        var status = await host.SendAsync("GET", "/api/connections/status");
        var again = await host.SendAsync("POST", "/api/connections/b/disconnect");

        Assert.Equal(System.Net.HttpStatusCode.OK, kept.Status);
        Assert.Equal(["a", "b"], open);
        Assert.Equal(System.Net.HttpStatusCode.OK, closed.Status);
        Assert.Equal((true, "a"), (closed.Body.GetProperty("connected").GetBoolean(), closed.Body.GetProperty("connectionId").GetString()));
        Assert.Equal("a", status.Body.GetProperty("connectionId").GetString());
        Assert.Equal(Closed, host.Probes["b"].Calls);
        Assert.Empty(host.Probes["a"].Calls);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, again.Status);
        Assert.Equal("That connection is not open.", again.Body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task One_connection_more_than_ten_is_refused_with_a_sentence_closes_the_provider_it_made_and_leaves_the_others_open()
    {
        await using var host = new Host();
        var ids = Enumerable.Range(0, 11).Select(i => $"c{i}").ToArray();
        await host.SaveAsync(ids);
        foreach (var id in ids.Take(10)) await host.SendAsync("POST", $"/api/connections/{id}/connect?keepOthers=true");

        var refused = await host.SendAsync("POST", "/api/connections/c10/connect?keepOthers=true");
        var status = await host.SendAsync("GET", "/api/connections/status");

        Assert.Equal(System.Net.HttpStatusCode.Conflict, refused.Status);
        Assert.Equal(("Ten connections are open already. Disconnect one first.", "tooManyOpen"), (refused.Body.GetProperty("message").GetString(), refused.Body.GetProperty("code").GetString()));
        Assert.Equal("c9", status.Body.GetProperty("connectionId").GetString());
        Assert.Equal(10, ServiceBusExplorer.Api.Controllers.ConnectionsController.Registry.Open.Count);
        Assert.Equal(Closed, host.Probes["c10"].Calls);
        Assert.All(ids.Take(10), id => Assert.Empty(host.Probes[id].Calls));
    }

    [Fact]
    public async Task A_refused_connection_whose_provider_fails_to_close_is_still_refused_the_same_way_and_the_failure_is_logged_by_its_type_only()
    {
        await using var host = new Host();
        var ids = Enumerable.Range(0, 11).Select(i => $"c{i}").ToArray();
        await host.SaveAsync(ids);
        foreach (var id in ids.Take(10)) await host.SendAsync("POST", $"/api/connections/{id}/connect?keepOthers=true");
        host.FailToDisconnect.Add("c10");

        var refused = await host.SendAsync("POST", "/api/connections/c10/connect?keepOthers=true");

        Assert.Equal(System.Net.HttpStatusCode.Conflict, refused.Status);
        Assert.Equal("tooManyOpen", refused.Body.GetProperty("code").GetString());
        Assert.DoesNotContain("SENTINEL", refused.Body.GetRawText());
        Assert.Contains(host.Log.Lines, line => line.Contains("Error disposing a provider that was not opened (InvalidOperationException)"));
        Assert.DoesNotContain(host.Log.Lines, line => line.Contains("SENTINEL"));
        Assert.Equal(10, ServiceBusExplorer.Api.Controllers.ConnectionsController.Registry.Open.Count);
    }

    [Fact]
    public async Task Disconnecting_with_two_open_closes_the_active_one_and_says_the_app_is_still_connected_to_the_other()
    {
        await using var host = new Host();
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");
        await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");

        var disconnected = await host.SendAsync("POST", "/api/connections/disconnect");
        var status = await host.SendAsync("GET", "/api/connections/status");

        Assert.Equal((true, "host-of-b", "a"), (disconnected.Body.GetProperty("connected").GetBoolean(), disconnected.Body.GetProperty("target").GetString(), disconnected.Body.GetProperty("connectionId").GetString()));
        Assert.Equal((true, "a"), (status.Body.GetProperty("connected").GetBoolean(), status.Body.GetProperty("connectionId").GetString()));
        Assert.Equal(Closed, host.Probes["b"].Calls);
        Assert.Empty(host.Probes["a"].Calls);
    }

    [Fact]
    public async Task Disconnecting_the_only_connection_answers_not_connected_as_it_always_did()
    {
        await using var host = new Host();
        await host.SaveAsync("a");
        await host.SendAsync("POST", "/api/connections/a/connect");

        var disconnected = await host.SendAsync("POST", "/api/connections/disconnect");

        Assert.Equal((false, "host-of-a"), (disconnected.Body.GetProperty("connected").GetBoolean(), disconnected.Body.GetProperty("target").GetString()));
        Assert.Equal(Closed, host.Probes["a"].Calls);
    }

    [Fact]
    public async Task Closing_a_provider_that_already_left_answers_false_and_closes_nothing_twice()
    {
        var registry = new ProviderRegistry();
        var (provider, probe) = ProviderRegistryTests.Probe.Create();
        await registry.OpenAsync("a", provider);

        Assert.True(await registry.CloseAsync(provider));
        Assert.False(await registry.CloseAsync(provider));

        Assert.Equal(Closed, probe.Calls);
    }

    [Fact]
    public async Task Activating_an_open_connection_makes_it_the_one_requests_act_on_and_closes_none_and_one_that_is_not_open_answers_404()
    {
        await using var host = new Host();
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");
        await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");

        var activated = await host.SendAsync("POST", "/api/connections/a/activate");
        var status = await host.SendAsync("GET", "/api/connections/status");
        await host.SendAsync("GET", "/api/queues");
        var notOpen = await host.SendAsync("POST", "/api/connections/never/activate");
        using var anonymous = host.Factory.CreateClient();
        using var refused = await anonymous.PostAsync("/api/connections/b/activate", null);

        Assert.Equal(System.Net.HttpStatusCode.OK, activated.Status);
        Assert.Equal((true, "a", "host-of-a", "AzureServiceBus"), (activated.Body.GetProperty("connected").GetBoolean(), activated.Body.GetProperty("connectionId").GetString(), activated.Body.GetProperty("target").GetString(), activated.Body.GetProperty("providerType").GetString()));
        Assert.Equal(("a", "host-of-a"), (status.Body.GetProperty("connectionId").GetString(), status.Body.GetProperty("target").GetString()));
        Assert.Equal([nameof(IMessagingProvider.GetQueuesAsync)], host.Probes["a"].Calls);
        Assert.Empty(host.Probes["b"].Calls);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, notOpen.Status);
        Assert.Equal("That connection is not open.", notOpen.Body.GetProperty("message").GetString());
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal("a", ServiceBusExplorer.Api.Controllers.ConnectionsController.Registry.Active.ConnectionId);
    }

    [Fact]
    public async Task Disconnecting_with_nothing_connected_answers_not_connected_and_the_status_says_the_same()
    {
        await using var host = new Host();

        var disconnected = await host.SendAsync("POST", "/api/connections/disconnect");
        var status = await host.SendAsync("GET", "/api/connections/status");

        Assert.Equal(System.Net.HttpStatusCode.OK, disconnected.Status);
        Assert.False(disconnected.Body.GetProperty("connected").GetBoolean());
        Assert.False(status.Body.GetProperty("connected").GetBoolean());
    }

    [Fact]
    public async Task A_call_to_a_broker_that_is_still_running_keeps_its_provider_open_through_a_connect_to_another_and_it_closes_when_the_call_ends()
    {
        await using var host = new Host();
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource<IEnumerable<IQueueEntity>>();
        host.Probes["a"].Queues = () => { entered.SetResult(); return release.Task; };

        var listing = host.SendAsync("GET", "/api/queues");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await host.SendAsync("POST", "/api/connections/b/connect");
        var whileRunning = host.Probes["a"].Calls.ToList();
        release.SetResult([]);
        var listed = await listing;
        for (var i = 0; i < 100 && host.Probes["a"].Calls.Count < 3; i++) await Task.Delay(20);

        Assert.Equal([nameof(IMessagingProvider.GetQueuesAsync)], whileRunning);
        Assert.Equal(System.Net.HttpStatusCode.OK, listed.Status);
        Assert.Equal([nameof(IMessagingProvider.GetQueuesAsync), .. Closed], host.Probes["a"].Calls);
    }

    [Fact]
    public async Task Stopping_the_API_closes_every_open_connection()
    {
        var host = new Host();
        await host.SaveAsync("a", "b");
        await host.SendAsync("POST", "/api/connections/a/connect");
        await host.SendAsync("POST", "/api/connections/b/connect?keepOthers=true");

        await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Microsoft.Extensions.Hosting.IHost>(host.Factory.Services).StopAsync();

        Assert.Equal(Closed, host.Probes["a"].Calls);
        Assert.Equal(Closed, host.Probes["b"].Calls);
        await host.DisposeAsync();
    }
}
