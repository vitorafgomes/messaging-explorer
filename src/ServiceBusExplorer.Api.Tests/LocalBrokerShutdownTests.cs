using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.LocalBrokers;
using ServiceBusExplorer.Core.Services;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>Quitting the API stops the local brokers it knows run, within ten seconds, and runs nothing when none runs.</summary>
public class LocalBrokerShutdownTests
{
    [Fact]
    public async Task Quitting_stops_what_runs_within_ten_seconds()
    {
        var host = new LocalBrokerHost();
        using var add = await host.Client.PostAsync("/api/local-brokers/rabbitmq", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        using var start = await host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        var before = host.Docker.Calls.Count;

        host.Dispose();

        var atQuit = host.Docker.Calls.Skip(before).ToList();
        Assert.True(atQuit.Count == 1, $"Quitting with RabbitMQ running runs one stop; it ran {atQuit.Count} commands");
        Assert.Equal((LocalBrokerDefinition.RabbitMq.Project, "stop --timeout 2"), (atQuit[0].Project, atQuit[0].Verb));
        Assert.True(atQuit[0].Limit <= TimeSpan.FromSeconds(10), $"The stop at quit must end within ten seconds; its limit was {atQuit[0].Limit}");
    }

    [Fact]
    public async Task Quitting_runs_nothing_when_nothing_runs()
    {
        var host = new LocalBrokerHost();
        using var add = await host.Client.PostAsync("/api/local-brokers/rabbitmq", null);
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        var before = host.Docker.Calls.Count;
        var untouched = new LocalBrokerHost();
        using var read = await untouched.Client.GetAsync("/api/local-brokers");

        host.Dispose();
        untouched.Dispose();

        Assert.True(host.Docker.Calls.Count == before, "Quitting with a broker added and stopped runs no command");
        Assert.True(untouched.Docker.Calls.IsEmpty, "Quitting when no broker was ever added runs no command");
    }

    [Fact]
    public async Task A_stop_at_quit_that_does_not_end_is_given_up_at_the_limit()
    {
        var dataPath = Path.Combine(Path.GetTempPath(), "sbx-local-brokers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataPath);
        var workspace = new FileWorkspaceManager(dataPath);
        var docker = new FakeDocker();
        using var service = new LocalBrokerService(dataPath, docker, workspace, workspace, NullLogger<LocalBrokerService>.Instance);
        service.BeginAdd(LocalBrokerDefinition.RabbitMq, licenseAccepted: false);
        await service.Pending(LocalBrokerDefinition.RabbitMq);
        service.BeginStart(LocalBrokerDefinition.RabbitMq);
        await service.Pending(LocalBrokerDefinition.RabbitMq);
        docker.Override = call => call.Verb.StartsWith("stop", StringComparison.Ordinal)
            ? Task.Delay(Timeout.Infinite, CancellationToken.None).ContinueWith(_ => FakeDocker.Exit(0), TaskScheduler.Default)
            : null;
        var clock = Stopwatch.StartNew();

        var stopping = service.StopRunningAsync(TimeSpan.FromMilliseconds(300));
        var finished = await Task.WhenAny(stopping, Task.Delay(TimeSpan.FromSeconds(10)));

        Assert.True(finished == stopping, $"The stop at quit must be given up at its limit; still waiting after {clock.Elapsed}");
    }
}
