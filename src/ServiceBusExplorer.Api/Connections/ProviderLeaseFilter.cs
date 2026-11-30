using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using ServiceBusExplorer.Core.Abstractions;

namespace ServiceBusExplorer.Api.Connections;

/// <summary>The provider a request acts on and the id of its stored connection, as <see cref="ProviderLeaseFilter"/> resolved them.</summary>
public sealed record RequestConnection(IMessagingProvider? Provider, string? ConnectionId)
{
    private static readonly object Key = new();

    /// <summary>
    /// What the filter resolved for this request. For an action the filter does not cover, the active provider of
    /// <paramref name="registry"/>.
    /// </summary>
    public static RequestConnection Of(HttpContext? context, ProviderRegistry registry)
    {
        if (context is not null && context.Items.TryGetValue(Key, out var found) && found is RequestConnection resolved) return resolved;
        var (provider, connectionId) = registry.Active;
        return new RequestConnection(provider, connectionId);
    }

    internal void Keep(HttpContext context) => context.Items[Key] = this;
}

/// <summary>
/// Resolves the provider an action that reaches a broker acts on, and holds it while the action runs, so a connect or
/// a disconnect meanwhile does not dispose it under the action. The request names its connection in
/// <see cref="Header"/>; with no such header it acts on the active one. A header that names a connection that is not
/// open is refused with 409 and <see cref="NotOpen"/>: the action does not run and no provider is used in its place.
/// </summary>
public sealed class ProviderLeaseFilter(ProviderRegistry registry) : IAsyncActionFilter
{
    /// <summary>The request header that names the stored connection to act on.</summary>
    public const string Header = "X-Connection-Id";

    /// <summary>The message of the refusal of a request that names a connection that is not open.</summary>
    public const string NotOpen = "That connection is not open.";

    /// <summary>The code of that refusal.</summary>
    public const string NotOpenCode = "connectionNotOpen";

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ActionDescriptor is not ControllerActionDescriptor { ControllerName: "Queues" or "Topics" or "Sessions" or "Namespace" or "Monitoring" or "History" })
        {
            await next();
            return;
        }

        ProviderRegistry.ProviderLease? lease;
        if (context.HttpContext.Request.Headers.TryGetValue(Header, out var named))
        {
            lease = named.Count == 1 ? registry.Lease(named[0] ?? string.Empty) : null;
            if (lease is null)
            {
                context.Result = new ConflictObjectResult(new { message = NotOpen, code = NotOpenCode });
                return;
            }
        }
        else
        {
            lease = registry.Lease();
        }

        new RequestConnection(lease?.Provider, lease?.ConnectionId).Keep(context.HttpContext);
        try
        {
            await next();
        }
        finally
        {
            if (lease is not null) await lease.DisposeAsync();
        }
    }
}
