using ServiceBusExplorer.Api.Connections;
using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using ServiceBusExplorer.Api.Controllers;
using ServiceBusExplorer.Api.Monitoring;
using ServiceBusExplorer.Core.Abstractions;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Services;

namespace ServiceBusExplorer.Api.History;

/// <summary>
/// Records each resubmit, delete, move, purge and send the API answered with success, after the action ran: its kind,
/// the entity, how many, how many were left behind and how long it took. A resubmit the automatic run asked for is its
/// own kind, and a purge takes what waited from the last Monitoring poll, with no call to the broker. It reads names and numbers only, never a
/// body or a property, and nothing it does changes the answer of the operation.
/// </summary>
public sealed class HistoryOperationFilter(HistoryService history, IConnectionManager connections, MonitoringStore monitoring, ILogger<HistoryOperationFilter> logger) : IAsyncActionFilter
{
    private static readonly Dictionary<string, (string Kind, string? SubQueue)> Actions = new()
    {
        ["ResubmitDeadLetterMessage"] = ("resubmit", "dead-letter"),
        ["ResubmitDeadLetterMessages"] = ("resubmit", "dead-letter"),
        ["ResubmitTransferDeadLetterMessages"] = ("resubmit", "transfer dead-letter"),
        ["DeleteMessages"] = ("delete", null),
        ["DeleteDeadLetterMessages"] = ("delete", "dead-letter"),
        ["DeleteTransferDeadLetterMessages"] = ("delete", "transfer dead-letter"),
        ["MoveMessages"] = ("move", null),
        ["MoveDeadLetterMessages"] = ("move", "dead-letter"),
        ["PurgeMessages"] = ("purge", null),
        ["PurgeDeadLetterMessages"] = ("purge", "dead-letter"),
        ["SendMessage"] = ("send", null),
        ["SendMessages"] = ("send", null),
    };

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var action = context.ActionDescriptor as ControllerActionDescriptor;
        if (action is null || action.ControllerName is not ("Queues" or "Topics") || !Actions.TryGetValue(action.ActionName, out var what))
        {
            await next();
            return;
        }

        var acting = RequestConnection.Of(context.HttpContext, ConnectionsController.Registry);
        var waiting = what.Kind == "purge" ? Waiting(acting.Provider, context.ActionArguments, what.SubQueue) : null;
        var at = DateTimeOffset.UtcNow;
        var watch = Stopwatch.StartNew();
        var executed = await next();
        try
        {
            if (executed.Result is ObjectResult { Value: { } value } result && (result.StatusCode ?? StatusCodes.Status200OK) is >= 200 and < 300)
                history.Record(await OperationAsync(acting.ConnectionId, context.ActionArguments, what.Kind, what.SubQueue, value, waiting, at, watch.ElapsedMilliseconds));
        }
        catch (Exception ex)
        {
            logger.LogError("Monitoring history could not record an operation: {ExceptionType}", ex.GetType().Name);
        }
    }

    /// <summary>
    /// How many messages waited in what a purge is about to empty, as the last Monitoring poll counted them: no call
    /// to the broker is made for it. Null when the provider of the request gives no counts, no poll of it listed the
    /// entity yet, or the count cannot be read.
    /// </summary>
    private int? Waiting(IMessagingProvider? provider, IDictionary<string, object?> arguments, string? subQueue)
    {
        string? Text(string name) => arguments.TryGetValue(name, out var found) ? found as string : null;

        try
        {
            if (provider?.Capabilities?.SupportsMessageCounts != true || monitoring.GetLatest(provider) is not { } snapshot || !ReferenceEquals(snapshot.Source, provider)) return null;

            MonitoringEntityDto? entity = Text("subscriptionName") is { } subscription
                ? snapshot.Subscriptions.FirstOrDefault(s => s.TopicName == Text("topicName") && s.Name == subscription)
                : snapshot.Queues.FirstOrDefault(q => q.Name == Text("name"));
            var count = subQueue is null ? entity?.ActiveMessageCount : entity?.DeadLetterMessageCount;
            return count is >= 0 and <= int.MaxValue ? (int)count : null;
        }
        catch (Exception ex)
        {
            logger.LogError("Monitoring history could not count before a purge: {ExceptionType}", ex.GetType().Name);
            return null;
        }
    }

    private async Task<HistoryOperation> OperationAsync(string? connectionId, IDictionary<string, object?> arguments, string kind, string? subQueue, object value, int? waiting, DateTimeOffset at, long durationMs)
    {
        string? Text(string name) => arguments.TryGetValue(name, out var found) ? found as string : null;

        if (arguments.Values.OfType<ResubmitBatchRequest>().Any(request => request.Automatic)) kind = "auto resubmit";
        var entity = Text("subscriptionName") is { } subscription ? $"{Text("topicName")} / {subscription}" : Text("name") ?? string.Empty;
        if (subQueue is not null) entity += $" ({subQueue})";
        if (arguments.Values.OfType<MoveBatchRequest>().FirstOrDefault() is { } move) entity += $" to {move.TargetQueueName}";

        var (count, left, duplicates) = value switch
        {
            BatchOperationResult batch => ((int?)batch.SuccessCount, batch.FailureCount, batch.Failures.Count(f => f.PossibleDuplicate)),
            _ when arguments.Values.OfType<List<SendMessageRequest>>().FirstOrDefault() is { } sent && value.GetType().GetProperty("count")?.GetValue(value) is int accepted => (accepted, sent.Count - accepted, 0),
            _ when kind == "purge" => (waiting, 0, 0),
            _ => (1, 0, 0),
        };

        var connection = connectionId is null ? null : await connections.GetConnectionAsync(connectionId);
        return new HistoryOperation(at, connection?.Name ?? string.Empty, kind, entity, count, left, duplicates, durationMs);
    }
}
