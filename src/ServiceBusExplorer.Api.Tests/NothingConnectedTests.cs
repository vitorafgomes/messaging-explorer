using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>The routes of the controllers that reach a broker, read from the running app, each with a request that passes its own validation.</summary>
internal static class BrokerRoutes
{
    private static readonly Dictionary<string, string> Bodies = new()
    {
        ["SendMessages"] = """[{"body":"x"}]""",
        ["SendMessage"] = """{"body":"x"}""",
        ["MoveMessages"] = """{"sequenceNumbers":[1],"targetQueueName":"target"}""",
        ["MoveDeadLetterMessages"] = """{"sequenceNumbers":[1],"targetQueueName":"target"}""",
        ["SetQueueSessionState"] = """{"state":"x","expectedState":null}""",
        ["SetSubscriptionSessionState"] = """{"state":"x","expectedState":null}""",
    };

    /// <summary>One route: its name for a failure message, and a new request for it each time.</summary>
    internal sealed record Route(string Name, string Method, string Path, string? Body)
    {
        public HttpRequestMessage Request(string? connection = null)
        {
            var request = new HttpRequestMessage(new HttpMethod(Method), Path);
            if (Body is not null) request.Content = new StringContent(Body, Encoding.UTF8, "application/json");
            if (connection is not null) request.Headers.Add("X-Connection-Id", connection);
            return request;
        }
    }

    public static List<Route> Of(IServiceProvider services, params string[] controllers)
    {
        var routes = new List<Route>();
        foreach (var endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>();
            if (action is null || methods is null || !controllers.Contains(action.ControllerName)) continue;

            var path = "/" + string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
                segment.IsSimple && segment.Parts[0] is RoutePatternParameterPart parameter
                    ? parameter.Name.Contains("sequence", StringComparison.OrdinalIgnoreCase) ? "7" : "name"
                    : string.Concat(segment.Parts.OfType<RoutePatternLiteralPart>().Select(p => p.Content))));
            if (action.ActionName == "GetCounts") path += "?queue=name";
            var method = methods.HttpMethods[0];
            var body = method is "POST" or "PUT" or "PATCH" ? Bodies.GetValueOrDefault(action.ActionName, """{"sequenceNumbers":[1],"name":"name","body":"x"}""") : null;
            routes.Add(new Route($"{method} {path} ({action.ControllerName}.{action.ActionName})", method, path, body));
        }

        return routes;
    }

    public static async Task<(HttpStatusCode Status, string? Message, string Body)> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        using (request)
        using (var response = await client.SendAsync(request))
        {
            var body = await response.Content.ReadAsStringAsync();
            string? message = null;
            try { message = JsonDocument.Parse(body).RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("message", out var m) ? m.GetString() : null; }
            catch (JsonException) { }
            return (response.StatusCode, message, body[..Math.Min(body.Length, 90)]);
        }
    }
}

/// <summary>
/// With no broker connected, every route of the queues, topics and sessions controllers refuses with the same
/// sentence and reaches nothing. The routes are read from the running app, so a route added later is covered too.
/// </summary>
public class NothingConnectedTests
{
    private const string Sentence = "No messaging provider connected. Please connect to a provider first.";

    [Fact]
    public async Task Every_route_that_needs_a_broker_refuses_with_one_sentence_when_none_is_connected()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
        using (await client.PostAsync("/api/connections/disconnect", null)) { }

        var routes = BrokerRoutes.Of(factory.Services, "Queues", "Topics", "Sessions");
        Assert.True(routes.Count >= 60, $"only {routes.Count} routes were found");

        var wrong = new List<string>();
        foreach (var route in routes)
        {
            var (status, message, body) = await BrokerRoutes.SendAsync(client, route.Request());
            if (status != HttpStatusCode.BadRequest || message != Sentence) wrong.Add($"{route.Name}: {(int)status} {body}");
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
