using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ServiceBusExplorer.Api.Controllers;
using ServiceBusExplorer.Api.LocalBrokers;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>The whole API with a <see cref="FakeDocker"/> in place of Docker, and a client that sends the key.</summary>
internal sealed class LocalBrokerHost : IDisposable
{
    public LocalBrokerHost(Action<ILoggingBuilder>? logging = null)
    {
        Factory = Base.WithWebHostBuilder(b =>
        {
            b.ConfigureTestServices(s => s.AddSingleton<ILocalBrokerCommandRunner>(Docker));
            if (logging is not null) b.ConfigureLogging(logging);
        });
        Client = Factory.CreateClient();
        Client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
    }

    public ApiFactory Base { get; } = new();

    public FakeDocker Docker { get; } = new();

    public WebApplicationFactory<Program> Factory { get; }

    public HttpClient Client { get; }

    public LocalBrokerService Service => Factory.Services.GetRequiredService<LocalBrokerService>();

    public void Dispose()
    {
        Client.Dispose();
        Factory.Dispose();
        Base.Dispose();
    }
}

/// <summary>The five routes of the local brokers: behind the key, a fixed set of broker names, and the JSON the web app reads.</summary>
public class LocalBrokerRouteTests
{
    public static TheoryData<string, string> Routes => new()
    {
        { "GET", "/api/local-brokers" },
        { "POST", "/api/local-brokers/rabbitmq" },
        { "POST", "/api/local-brokers/rabbitmq/start" },
        { "POST", "/api/local-brokers/rabbitmq/stop" },
        { "DELETE", "/api/local-brokers/rabbitmq" },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Each_route_answers_401_without_the_key(string method, string path)
    {
        using var host = new LocalBrokerHost();
        using var client = host.Factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(host.Docker.Calls.IsEmpty, $"{method} {path} without the key must run no command");
    }

    [Theory]
    [InlineData("RabbitMQ")]
    [InlineData("SERVICEBUS")]
    [InlineData("kafka")]
    [InlineData("rabbitmq%3Bx")]
    [InlineData("rabbitmq%20")]
    [InlineData("..%2F..")]
    [InlineData("messaging-explorer-local-rabbitmq")]
    public async Task A_broker_name_other_than_servicebus_or_rabbitmq_is_404_before_any_command(string name)
    {
        using var host = new LocalBrokerHost();
        var requests = new[]
        {
            new HttpRequestMessage(HttpMethod.Post, $"/api/local-brokers/{name}") { Content = JsonContent.Create(new { licenseAccepted = true }) },
            new HttpRequestMessage(HttpMethod.Post, $"/api/local-brokers/{name}/start"),
            new HttpRequestMessage(HttpMethod.Post, $"/api/local-brokers/{name}/stop"),
            new HttpRequestMessage(HttpMethod.Delete, $"/api/local-brokers/{name}"),
        };

        foreach (var request in requests)
        {
            using var response = await host.Client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{request.Method} {request.RequestUri} must be 404, was {(int)response.StatusCode}");
            Assert.Equal(LocalBrokersController.UnknownBroker, JsonDocument.Parse(body).RootElement.GetProperty("message").GetString());
        }

        Assert.True(host.Docker.Calls.IsEmpty, $"A broker named '{name}' must run no command");
    }

    [Fact]
    public async Task The_state_answers_the_JSON_the_web_app_reads()
    {
        using var host = new LocalBrokerHost();
        using var add = await host.Client.PostAsync("/api/local-brokers/rabbitmq", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        using var start = await host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);

        var payload = await host.Client.GetStringAsync("/api/local-brokers");

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        Assert.Equal(["docker", "brokers"], root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("available", root.GetProperty("docker").GetString());
        var brokers = root.GetProperty("brokers").EnumerateArray().ToArray();
        string[] fields = ["id", "name", "state", "added", "failure", "failurePort", "message", "since", "connectionId", "needsLicense", "licenseAccepted"];
        Assert.All(brokers, b => Assert.Equal(fields, b.EnumerateObject().Select(p => p.Name)));

        var serviceBus = brokers[0];
        Assert.Equal("servicebus", serviceBus.GetProperty("id").GetString());
        Assert.Equal("Local Service Bus", serviceBus.GetProperty("name").GetString());
        Assert.Equal("notAdded", serviceBus.GetProperty("state").GetString());
        Assert.False(serviceBus.GetProperty("added").GetBoolean(), "added is false for a broker that was never added");
        Assert.Equal(JsonValueKind.Null, serviceBus.GetProperty("failure").ValueKind);
        Assert.Equal(JsonValueKind.Null, serviceBus.GetProperty("failurePort").ValueKind);
        Assert.Equal(JsonValueKind.Null, serviceBus.GetProperty("message").ValueKind);
        Assert.Equal(JsonValueKind.Null, serviceBus.GetProperty("since").ValueKind);
        Assert.Equal("local-servicebus", serviceBus.GetProperty("connectionId").GetString());
        Assert.True(serviceBus.GetProperty("needsLicense").GetBoolean());
        Assert.False(serviceBus.GetProperty("licenseAccepted").GetBoolean());

        var rabbit = brokers[1];
        Assert.Equal("rabbitmq", rabbit.GetProperty("id").GetString());
        Assert.Equal("Local RabbitMQ", rabbit.GetProperty("name").GetString());
        Assert.Equal("running", rabbit.GetProperty("state").GetString());
        Assert.True(rabbit.GetProperty("added").GetBoolean(), "added is true once the containers exist, whatever the state says");
        Assert.True(DateTimeOffset.TryParse(rabbit.GetProperty("since").GetString(), out _), "since is an ISO time once it runs");
        Assert.Equal("local-rabbitmq", rabbit.GetProperty("connectionId").GetString());
        Assert.False(rabbit.GetProperty("needsLicense").GetBoolean());

        host.Docker.Override = call => call.Verb == "start"
            ? Task.FromResult(FakeDocker.Exit(1, "Bind for 127.0.0.1:5682 failed: port is already allocated"))
            : null;
        using var stop = await host.Client.PostAsync("/api/local-brokers/rabbitmq/stop", null);
        using var failedStart = await host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        using var failed = JsonDocument.Parse(await host.Client.GetStringAsync("/api/local-brokers"));
        var failedRabbit = failed.RootElement.GetProperty("brokers")[1];
        Assert.Equal("failed", failedRabbit.GetProperty("state").GetString());
        Assert.Equal("portInUse", failedRabbit.GetProperty("failure").GetString());
        Assert.Equal(5682, failedRabbit.GetProperty("failurePort").GetInt32());
        Assert.Equal("Port 5682 on this computer is in use by another program.", failedRabbit.GetProperty("message").GetString());
    }

    [Fact]
    public async Task The_routes_answer_202_204_409_and_502_with_a_fixed_sentence()
    {
        using var host = new LocalBrokerHost();

        using var add = await host.Client.PostAsync("/api/local-brokers/rabbitmq", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        using var start = await host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        using var stop = await host.Client.PostAsync("/api/local-brokers/rabbitmq/stop", null);
        using var remove = await host.Client.DeleteAsync("/api/local-brokers/rabbitmq");
        using var startRemoved = await host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null);
        using var emulatorWithout = await host.Client.PostAsJsonAsync("/api/local-brokers/servicebus", new { licenseAccepted = false });
        using var emulatorWith = await host.Client.PostAsJsonAsync("/api/local-brokers/servicebus", new { licenseAccepted = true });
        await host.Service.Pending(LocalBrokerDefinition.ServiceBus);
        host.Docker.Override = call => call.Verb.StartsWith("stop", StringComparison.Ordinal) ? Task.FromResult(FakeDocker.Exit(1, "secret-output")) : null;
        using var failedStop = await host.Client.PostAsync("/api/local-brokers/servicebus/stop", null);

        Assert.Equal(HttpStatusCode.Accepted, add.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, stop.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, startRemoved.StatusCode);
        Assert.Equal(LocalBrokerService.NotAdded, await MessageOf(startRemoved));
        Assert.Equal(HttpStatusCode.Conflict, emulatorWithout.StatusCode);
        Assert.Equal(LocalBrokerService.LicenseNotAccepted, await MessageOf(emulatorWithout));
        Assert.Equal(HttpStatusCode.Accepted, emulatorWith.StatusCode);
        Assert.Equal(HttpStatusCode.BadGateway, failedStop.StatusCode);
        Assert.Equal("Docker could not complete the operation on the local broker.", await MessageOf(failedStop));
    }

    private static async Task<string?> MessageOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString();
}
