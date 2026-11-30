using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ServiceBusExplorer.Api.LocalBrokers;
using ServiceBusExplorer.Core.Services;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>
/// The password the app generates for the local RabbitMQ: random, never guest, masked in every answer like any
/// password, never in a log line and never on a command line.
/// </summary>
public class LocalBrokerMaskingTests
{
    private sealed class CaptureProvider : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, string Text)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CaptureLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CaptureLogger(string category, ConcurrentQueue<(string Category, string Text)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = new StringBuilder(formatter(state, exception));
                if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                        text.Append('\n').Append(pair.Key).Append('=').Append(pair.Value);
                }

                for (var e = exception; e != null; e = e.InnerException)
                    text.Append('\n').Append(e);
                entries.Enqueue((category, text.ToString()));
            }
        }
    }

    [Fact]
    public async Task The_generated_password_is_never_answered_never_logged_and_never_on_a_command_line()
    {
        var capture = new CaptureProvider();
        using var host = new LocalBrokerHost(l =>
        {
            l.AddProvider(capture);
            l.AddFilter<CaptureProvider>(null, LogLevel.Trace);
        });
        var answers = new List<(string Route, string Body)>();
        async Task Record(string route, Func<Task<HttpResponseMessage>> send)
        {
            using var response = await send();
            answers.Add((route, await response.Content.ReadAsStringAsync()));
        }

        await Record("POST add", () => host.Client.PostAsync("/api/local-brokers/rabbitmq", null));
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        await Record("POST start", () => host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null));
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        await Record("POST start again", () => host.Client.PostAsync("/api/local-brokers/rabbitmq/start", null));
        await host.Service.Pending(LocalBrokerDefinition.RabbitMq);
        await Record("GET state", () => host.Client.GetAsync("/api/local-brokers"));
        await Record("GET connections", () => host.Client.GetAsync("/api/connections"));
        await Record("GET connection", () => host.Client.GetAsync("/api/connections/local-rabbitmq"));
        await Record("POST export", () => host.Client.PostAsync("/api/connections/export", null));
        await Record("POST stop", () => host.Client.PostAsync("/api/local-brokers/rabbitmq/stop", null));
        await Record("DELETE", () => host.Client.DeleteAsync("/api/local-brokers/rabbitmq"));
        await Record("POST stop after remove", () => host.Client.PostAsync("/api/local-brokers/rabbitmq/stop", null));
        var password = (await host.Factory.Services.GetRequiredService<IConnectionManager>().GetConnectionWithSecretAsync("local-rabbitmq"))?.Password;

        Assert.NotNull(password);
        Assert.True(password.Length == 32 && password.All(char.IsAsciiLetterOrDigit), "The password is 32 random letters and digits");
        Assert.NotEqual("guest", password, StringComparer.OrdinalIgnoreCase);
        foreach (var (route, body) in answers)
            Assert.True(!body.Contains(password, StringComparison.Ordinal), $"The answer of {route} carries the generated password");
        var listed = JsonDocument.Parse(answers.Single(a => a.Route == "GET connection").Body).RootElement;
        Assert.Equal("***", listed.GetProperty("password").GetString());
        var logged = capture.Entries.ToArray();
        Assert.Contains(logged, e => e.Category == typeof(LocalBrokerService).FullName);
        var leaked = logged.FirstOrDefault(e => e.Text.Contains(password, StringComparison.Ordinal));
        Assert.True(leaked == default, $"The generated password reached the log at {leaked.Category}: {leaked.Text}");
        Assert.True(host.Docker.Calls.All(c => !c.Arguments.Any(a => a.Contains(password, StringComparison.Ordinal))),
            "The generated password is never part of a command line");
        var definitions = File.ReadAllText(Path.Combine(host.Base.DataPath, "local-brokers", "rabbitmq", LocalBrokerFiles.DefinitionsFileName));
        Assert.Contains(JsonSerializer.Serialize(password), definitions, StringComparison.Ordinal);
    }
}
