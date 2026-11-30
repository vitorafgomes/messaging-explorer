using ServiceBusExplorer.Api.Connections;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ServiceBusExplorer.Core.Abstractions;
using ServiceBusExplorer.Core.Models;

namespace ServiceBusExplorer.Api.Controllers;

[ApiController, RawTargetRouteValues]
[Route("api/[controller]")]
public class TopicsController : ControllerBase
{
    private readonly ILogger<TopicsController> _logger;

    public TopicsController(ILogger<TopicsController> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets the current messaging provider from ConnectionsController.
    /// Returns null if no provider is connected.
    /// </summary>
    private IMessagingProvider? GetProvider() => RequestConnection.Of(HttpContext, ConnectionsController.Registry).Provider;

    /// <summary>
    /// Returns a BadRequest response indicating no provider is connected.
    /// </summary>
    private ActionResult NoProviderConnected()
    {
        return BadRequest(new { message = "No messaging provider connected. Please connect to a provider first." });
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ITopicEntity>>> GetTopics()
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        var topics = await provider.GetTopicsAsync();
        return Ok(topics);
    }

    [HttpGet("{name}")]
    public async Task<ActionResult<ITopicEntity>> GetTopic(string name)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        var topic = await provider.GetTopicAsync(name, HttpContext.RequestAborted);
        if (topic == null)
            return NotFound();

        return Ok(topic);
    }

    [HttpPost]
    public Task<ActionResult> CreateTopic([FromBody] CreateTopicRequest request) => Add(GetProvider(), _logger, request);

    [HttpPatch("{name}")]
    public async Task<ActionResult<ITopicEntity>> UpdateTopic(string name, [FromBody] TopicUpdateOptions options) =>
        await Change(GetProvider(), _logger, name, options, HttpContext.RequestAborted);

    [HttpDelete("{name}")]
    public Task<ActionResult> DeleteTopic(string name) => Remove(GetProvider(), name);

    /// <summary>
    /// The create of a topic, shared by the route and by the create_topic tool: 400 when no provider is connected or
    /// the name is blank, 201 with no body when created, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise.
    /// </summary>
    internal static async Task<ActionResult> Add(IMessagingProvider? provider, ILogger logger, CreateTopicRequest request)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return EntityAdministrationResults.NameRequired();

        var options = request.Options?.ToOptions();

        var name = request.Name;
        try
        {
            if (options == null)
                await provider.CreateTopicAsync(name);
            else
                await provider.CreateTopicAsync(name, options);
            return new CreatedAtActionResult(nameof(GetTopic), null, new { name }, null);
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "topic", name, "topic");
        }
    }

    /// <summary>
    /// The edit of a topic, shared by the route and by the update_topic tool: the topic as read after the edit, 404
    /// when it is gone, 400 when the provider cannot update, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise.
    /// </summary>
    internal static async Task<ActionResult> Change(IMessagingProvider? provider, ILogger logger, string name, TopicUpdateOptions options, CancellationToken cancellationToken)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        try
        {
            await provider.UpdateTopicAsync(name, options, cancellationToken);
            var topic = await provider.GetTopicAsync(name, cancellationToken);
            return topic == null ? EntityAdministrationResults.NotFound("topic") : new OkObjectResult(topic);
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.NotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "topic", name, "topic");
        }
    }

    /// <summary>
    /// The delete of a topic, shared by the route and by the delete_topic tool: 204 when deleted; a failure is thrown
    /// to the caller, which for the route is the error handler of the application.
    /// </summary>
    internal static async Task<ActionResult> Remove(IMessagingProvider? provider, string name)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        await provider.DeleteTopicAsync(name);
        return new NoContentResult();
    }

    [HttpPost("{name}/messages")]
    public async Task<ActionResult> SendMessage(string name, [FromBody] SendMessageRequest message)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();
        if (EntityAdministrationResults.BodyNotAccepted(provider, [message]) is { } refused)
            return refused;

        try
        {
            var sequenceNumber = await provider.SendMessageAsync(name, message);
            return Ok(new { success = true, sequenceNumber });
        }
        catch (EntityDisabledException)
        {
            return EntityAdministrationResults.EntityDisabled();
        }
        catch (InvalidEntityConfigurationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{name}/messages/batch")]
    public Task<ActionResult> SendMessages(string name, [FromBody] List<SendMessageRequest> messages) =>
        QueuesController.SendBatch(this, name, messages, HttpContext.RequestAborted);

    /// <summary>
    /// Cancels scheduled messages of the topic by their sequence numbers: a scheduled message stays in the topic until
    /// it is due, so it is cancelled on the topic, never on a subscription.
    /// </summary>
    [HttpPost("{name}/messages/cancel-scheduled")]
    public Task<ActionResult> CancelScheduledMessages(string name, [FromBody] CancelScheduledRequest request) =>
        QueuesController.CancelScheduled(GetProvider(), _logger, name, request, HttpContext.RequestAborted);

    // Subscriptions
    [HttpGet("{topicName}/subscriptions")]
    public async Task<ActionResult<IEnumerable<SubscriptionInfo>>> GetSubscriptions(string topicName)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        var subscriptions = await provider.GetSubscriptionsAsync(topicName);
        return Ok(subscriptions);
    }

    [HttpGet("{topicName}/subscriptions/{subscriptionName}")]
    public async Task<ActionResult<SubscriptionInfo>> GetSubscription(string topicName, string subscriptionName)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        var subscription = await provider.GetSubscriptionAsync(topicName, subscriptionName);
        if (subscription == null)
            return NotFound();

        return Ok(subscription);
    }

    [HttpPost("{topicName}/subscriptions")]
    public Task<ActionResult> CreateSubscription(string topicName, [FromBody] CreateSubscriptionRequest request) =>
        AddSubscription(GetProvider(), _logger, topicName, request);

    [HttpPatch("{topicName}/subscriptions/{subscriptionName}")]
    public async Task<ActionResult<SubscriptionInfo>> UpdateSubscription(string topicName, string subscriptionName, [FromBody] SubscriptionUpdateOptions options) =>
        await ChangeSubscription(GetProvider(), _logger, topicName, subscriptionName, options, HttpContext.RequestAborted);

    [HttpDelete("{topicName}/subscriptions/{subscriptionName}")]
    public Task<ActionResult> DeleteSubscription(string topicName, string subscriptionName) =>
        RemoveSubscription(GetProvider(), topicName, subscriptionName);

    /// <summary>
    /// The create of a subscription, shared by the route and by the create_subscription tool: 400 when no provider is
    /// connected or the name is blank, 201 with no body when created, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise, 404 naming the topic.
    /// </summary>
    internal static async Task<ActionResult> AddSubscription(IMessagingProvider? provider, ILogger logger, string topicName, CreateSubscriptionRequest request)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return EntityAdministrationResults.NameRequired();

        var options = request.Options?.ToOptions();

        var subscriptionName = request.Name;
        try
        {
            if (options == null)
                await provider.CreateSubscriptionAsync(topicName, subscriptionName);
            else
                await provider.CreateSubscriptionAsync(topicName, subscriptionName, options);
            return new CreatedAtActionResult(nameof(GetSubscription), null, new { topicName, subscriptionName }, null);
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "subscription", $"{topicName}/{subscriptionName}", "topic");
        }
    }

    /// <summary>
    /// The edit of a subscription, shared by the route and by the update_subscription tool: the subscription as read
    /// after the edit, 404 when it is gone, 400 when the provider cannot update, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise.
    /// </summary>
    internal static async Task<ActionResult> ChangeSubscription(IMessagingProvider? provider, ILogger logger, string topicName, string subscriptionName, SubscriptionUpdateOptions options, CancellationToken cancellationToken)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        try
        {
            await provider.UpdateSubscriptionAsync(topicName, subscriptionName, options, cancellationToken);
            var subscription = await provider.GetSubscriptionAsync(topicName, subscriptionName);
            return subscription == null ? EntityAdministrationResults.NotFound("subscription") : new OkObjectResult(subscription);
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.NotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "subscription", $"{topicName}/{subscriptionName}", "subscription");
        }
    }

    /// <summary>
    /// The delete of a subscription, shared by the route and by the delete_subscription tool: 204 when deleted; a
    /// failure is thrown to the caller, which for the route is the error handler of the application.
    /// </summary>
    internal static async Task<ActionResult> RemoveSubscription(IMessagingProvider? provider, string topicName, string subscriptionName)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        await provider.DeleteSubscriptionAsync(topicName, subscriptionName);
        return new NoContentResult();
    }

    [HttpGet("{topicName}/subscriptions/{subscriptionName}/rules")]
    public async Task<ActionResult<IReadOnlyList<SubscriptionRuleInfo>>> GetRules(string topicName, string subscriptionName)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        try
        {
            return Ok(await provider.GetRulesAsync(topicName, subscriptionName, HttpContext.RequestAborted));
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.RulesNotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, _logger, "rule", $"{topicName}/{subscriptionName}", "subscription");
        }
    }

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/rules")]
    public async Task<ActionResult<SubscriptionRuleInfo>> CreateRule(string topicName, string subscriptionName, [FromBody] SubscriptionRuleRequest request) =>
        await AddRule(GetProvider(), _logger, topicName, subscriptionName, request, HttpContext.RequestAborted);

    [HttpPut("{topicName}/subscriptions/{subscriptionName}/rules/{ruleName}")]
    public async Task<ActionResult<SubscriptionRuleInfo>> UpdateRule(string topicName, string subscriptionName, string ruleName, [FromBody] SubscriptionRuleRequest request) =>
        await ChangeRule(GetProvider(), _logger, topicName, subscriptionName, ruleName, request, HttpContext.RequestAborted);

    [HttpDelete("{topicName}/subscriptions/{subscriptionName}/rules/{ruleName}")]
    public Task<ActionResult> DeleteRule(string topicName, string subscriptionName, string ruleName) =>
        RemoveRule(GetProvider(), _logger, topicName, subscriptionName, ruleName, HttpContext.RequestAborted);

    /// <summary>The answer when a rule body names another rule than the one it replaces.</summary>
    internal const string RuleRenamed = "name must be absent or equal to the rule name in the path; a rule cannot be renamed.";

    /// <summary>
    /// The add of a rule to a subscription, shared by the route and by the create_rule tool: 201 with the rule as the
    /// provider answered it, 400 when the provider has no rules, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise, 404 naming the subscription.
    /// </summary>
    internal static async Task<ActionResult> AddRule(IMessagingProvider? provider, ILogger logger, string topicName, string subscriptionName, SubscriptionRuleRequest request, CancellationToken cancellationToken)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        try
        {
            var rule = await provider.CreateRuleAsync(topicName, subscriptionName, request.ToRule(), cancellationToken);
            return new CreatedAtActionResult(nameof(GetRules), null, new { topicName, subscriptionName }, rule);
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.RulesNotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "rule", $"{topicName}/{subscriptionName}/{request.Name}", "subscription");
        }
    }

    /// <summary>
    /// The replace of a rule, shared by the route and by the update_rule tool: 400 when the body renames the rule or
    /// the provider has no rules, the rule as the provider answered it, and the answers of
    /// <see cref="EntityAdministrationResults.Failure"/> otherwise.
    /// </summary>
    internal static async Task<ActionResult> ChangeRule(IMessagingProvider? provider, ILogger logger, string topicName, string subscriptionName, string ruleName, SubscriptionRuleRequest request, CancellationToken cancellationToken)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        if (request.Name != null && request.Name != ruleName)
            return new BadRequestObjectResult(new { message = RuleRenamed });

        try
        {
            return new OkObjectResult(await provider.UpdateRuleAsync(topicName, subscriptionName, ruleName, request.ToRule(), cancellationToken));
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.RulesNotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "rule", $"{topicName}/{subscriptionName}/{ruleName}", "rule");
        }
    }

    /// <summary>
    /// The delete of a rule, shared by the route and by the delete_rule tool: 204 when deleted, 400 when the provider
    /// has no rules, and the answers of <see cref="EntityAdministrationResults.Failure"/> otherwise.
    /// </summary>
    internal static async Task<ActionResult> RemoveRule(IMessagingProvider? provider, ILogger logger, string topicName, string subscriptionName, string ruleName, CancellationToken cancellationToken)
    {
        if (provider == null)
            return new BadRequestObjectResult(new { message = "No messaging provider connected. Please connect to a provider first." });
        try
        {
            await provider.DeleteRuleAsync(topicName, subscriptionName, ruleName, cancellationToken);
            return new NoContentResult();
        }
        catch (NotSupportedException)
        {
            return EntityAdministrationResults.RulesNotSupported();
        }
        catch (Exception ex)
        {
            return EntityAdministrationResults.Failure(ex, logger, "rule", $"{topicName}/{subscriptionName}/{ruleName}", "rule");
        }
    }

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/search")]
    public Task<ActionResult<MessageSearchResult>> SearchSubscriptionMessages(
        string topicName, string subscriptionName, [FromBody] MessageSearchRequest request) =>
        Search(topicName, subscriptionName, request, MessageSubQueue.Active);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deadletter/search")]
    public Task<ActionResult<MessageSearchResult>> SearchSubscriptionDeadLetterMessages(
        string topicName, string subscriptionName, [FromBody] MessageSearchRequest request) =>
        Search(topicName, subscriptionName, request, MessageSubQueue.DeadLetter);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/transferdeadletter/search")]
    public Task<ActionResult<MessageSearchResult>> SearchSubscriptionTransferDeadLetterMessages(
        string topicName, string subscriptionName, [FromBody] MessageSearchRequest request) =>
        Search(topicName, subscriptionName, request, MessageSubQueue.TransferDeadLetter);

    private async Task<ActionResult<MessageSearchResult>> Search(string topicName, string subscriptionName, MessageSearchRequest request, MessageSubQueue subQueue)
    {
        var provider = GetProvider();
        if (provider == null) return NoProviderConnected();
        if (EntityAdministrationResults.SubQueueNotSupported(provider, subQueue) is { } notSupported) return notSupported;
        if (EntityAdministrationResults.SearchNotSupported(provider) is { } cannotSearch) return cannotSearch;
        try
        {
            var result = await provider.SearchMessagesAsync(topicName, request, subQueue, subscriptionName, HttpContext.RequestAborted);
            return Ok(result);
        }
        catch (EntityDisabledException)
        {
            return EntityAdministrationResults.EntityDisabled();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Search {SubQueue} subscription messages failed for {TopicName}/{SubscriptionName}", subQueue, topicName, subscriptionName);
            return EntityAdministrationResults.Unhandled(ex);
        }
    }

    [HttpGet("{topicName}/subscriptions/{subscriptionName}/messages")]
    public Task<ActionResult<IEnumerable<IMessage>>> PeekMessages(string topicName, string subscriptionName, [FromQuery] int count = 10, [FromQuery] string? fromSequenceNumber = null) =>
        Peek(topicName, subscriptionName, count, MessageSubQueue.Active, fromSequenceNumber, null);

    [HttpGet("{topicName}/subscriptions/{subscriptionName}/deadletter")]
    public Task<ActionResult<IEnumerable<IMessage>>> PeekDeadLetterMessages(string topicName, string subscriptionName, [FromQuery] int count = 10, [FromQuery] string? fromSequenceNumber = null, [FromQuery] string? includeBody = null) =>
        Peek(topicName, subscriptionName, count, MessageSubQueue.DeadLetter, fromSequenceNumber, includeBody);

    [HttpGet("{topicName}/subscriptions/{subscriptionName}/transferdeadletter")]
    public Task<ActionResult<IEnumerable<IMessage>>> PeekTransferDeadLetterMessages(string topicName, string subscriptionName, [FromQuery] int count = 10, [FromQuery] string? fromSequenceNumber = null, [FromQuery] string? includeBody = null) =>
        Peek(topicName, subscriptionName, count, MessageSubQueue.TransferDeadLetter, fromSequenceNumber, includeBody);

    private async Task<ActionResult<IEnumerable<IMessage>>> Peek(string topicName, string subscriptionName, int count, MessageSubQueue subQueue, string? fromSequenceNumber, string? includeBody)
    {
        count = Math.Clamp(count, 1, 1000);

        var provider = GetProvider();
        if (provider == null) return NoProviderConnected();
        if (EntityAdministrationResults.PeekPosition(provider, subQueue, fromSequenceNumber, out var from) is { } refused) return refused;
        if (EntityAdministrationResults.IncludeBody(includeBody, out var withBody) is { } badBody) return badBody;
        if (EntityAdministrationResults.SubQueueNotSupported(provider, subQueue) is { } notSupported) return notSupported;

        try
        {
            var messages = await provider.PeekMessagesAsync(topicName, count, subQueue, subscriptionName, from, withBody, HttpContext.RequestAborted);
            return Ok(messages);
        }
        catch (EntityDisabledException)
        {
            return EntityAdministrationResults.EntityDisabled();
        }
        catch (MessageReadFailedException ex)
        {
            return EntityAdministrationResults.ReadFailed(ex, _logger, $"{topicName}/{subscriptionName}", subQueue);
        }
    }

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/receive")]
    public async Task<ActionResult<IEnumerable<IMessage>>> ReceiveMessages(string topicName, string subscriptionName, [FromQuery] int count = 10)
    {
        if (count < 1) count = 1;
        if (count > 1000) count = 1000;

        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        try
        {
            var messages = await provider.ReceiveMessagesAsync(topicName, count, subscriptionName);
            return Ok(messages);
        }
        catch (EntityDisabledException)
        {
            return EntityAdministrationResults.EntityDisabled();
        }
        catch (MessageReadFailedException ex)
        {
            return EntityAdministrationResults.ReadFailed(ex, _logger, $"{topicName}/{subscriptionName}", MessageSubQueue.Active);
        }
    }

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/deadletter-batch")]
    public Task<ActionResult> DeadLetterMessages(string topicName, string subscriptionName, [FromBody] DeferredBatchRequest request) =>
        QueuesController.DeadLetterBatch(GetProvider(), _logger, topicName, subscriptionName, request, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/defer-batch")]
    public Task<ActionResult> DeferMessages(string topicName, string subscriptionName, [FromBody] DeferredBatchRequest request) =>
        QueuesController.ActiveBatch(GetProvider(), _logger, $"{topicName}/{subscriptionName}", request,
            c => c.SupportsDeferral ? null : EntityAdministrationResults.DeferralNotSupported(),
            p => p.DeferMessagesAsync(topicName, request.SequenceNumbers, subscriptionName, HttpContext.RequestAborted));

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deferred/delete-batch")]
    public Task<ActionResult> DeleteDeferredMessages(string topicName, string subscriptionName, [FromBody] DeferredBatchRequest request) =>
        QueuesController.DeferredBatch(this, _logger, $"{topicName}/{subscriptionName}", request,
            p => p.DeleteDeferredMessagesAsync(topicName, request.SequenceNumbers, subscriptionName, HttpContext.RequestAborted));

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deferred/resubmit-batch")]
    public Task<ActionResult> ResubmitDeferredMessages(string topicName, string subscriptionName, [FromBody] DeferredBatchRequest request) =>
        QueuesController.DeferredBatch(this, _logger, $"{topicName}/{subscriptionName}", request,
            p => p.ResubmitDeferredMessagesAsync(topicName, request.SequenceNumbers, subscriptionName, request.NewMessageIdOnDuplicateDetection, HttpContext.RequestAborted));

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deferred/deadletter-batch")]
    public Task<ActionResult> DeadLetterDeferredMessages(string topicName, string subscriptionName, [FromBody] DeferredBatchRequest request) =>
        QueuesController.DeferredBatch(this, _logger, $"{topicName}/{subscriptionName}", request,
            p => p.DeadLetterDeferredMessagesAsync(topicName, request.SequenceNumbers, subscriptionName, request.Reason, request.Description, HttpContext.RequestAborted));

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deadletter/{sequenceNumber}/resubmit")]
    public async Task<ActionResult> ResubmitDeadLetterMessage(string topicName, string subscriptionName, long sequenceNumber, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ResubmitMessageRequest? request = null)
    {
        var provider = GetProvider();
        if (provider == null)
            return NoProviderConnected();

        try
        {
            await provider.ResubmitDeadLetterMessageAsync(topicName, sequenceNumber, subscriptionName, request?.NewMessageIdOnDuplicateDetection ?? false);
            return Ok(new { success = true });
        }
        catch (EntityDisabledException)
        {
            return EntityAdministrationResults.EntityDisabled();
        }
        catch (InvalidEntityConfigurationException ex)
        {
            _logger.LogWarning(ex, "Resubmit dead-letter was refused for {TopicName}/{SubscriptionName} seq {SequenceNumber}", topicName, subscriptionName, sequenceNumber);
            return BadRequest(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resubmit dead-letter failed for {TopicName}/{SubscriptionName} seq {SequenceNumber}", topicName, subscriptionName, sequenceNumber);
            return EntityAdministrationResults.Unhandled(ex);
        }
    }

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deadletter/resubmit-batch")]
    public Task<ActionResult> ResubmitDeadLetterMessages(string topicName, string subscriptionName, [FromBody] ResubmitBatchRequest request) =>
        QueuesController.ResubmitBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.DeadLetter, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/transferdeadletter/resubmit-batch")]
    public Task<ActionResult> ResubmitTransferDeadLetterMessages(string topicName, string subscriptionName, [FromBody] ResubmitBatchRequest request) =>
        QueuesController.ResubmitBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.TransferDeadLetter, HttpContext.RequestAborted);

    [HttpDelete("{topicName}/subscriptions/{subscriptionName}/messages")]
    public Task<ActionResult> PurgeMessages(string topicName, string subscriptionName) =>
        QueuesController.Purge(GetProvider(), _logger, topicName, subscriptionName, MessageSubQueue.Active, HttpContext.RequestAborted);

    [HttpDelete("{topicName}/subscriptions/{subscriptionName}/deadletter")]
    public Task<ActionResult> PurgeDeadLetterMessages(string topicName, string subscriptionName) =>
        QueuesController.Purge(GetProvider(), _logger, topicName, subscriptionName, MessageSubQueue.DeadLetter, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/delete-batch")]
    public Task<ActionResult> DeleteMessages(string topicName, string subscriptionName, [FromBody] DeleteBatchRequest request) =>
        QueuesController.DeleteBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.Active, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deadletter/delete-batch")]
    public Task<ActionResult> DeleteDeadLetterMessages(string topicName, string subscriptionName, [FromBody] DeleteBatchRequest request) =>
        QueuesController.DeleteBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.DeadLetter, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/transferdeadletter/delete-batch")]
    public Task<ActionResult> DeleteTransferDeadLetterMessages(string topicName, string subscriptionName, [FromBody] DeleteBatchRequest request) =>
        QueuesController.DeleteBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.TransferDeadLetter, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/messages/move-batch")]
    public Task<ActionResult> MoveMessages(string topicName, string subscriptionName, [FromBody] MoveBatchRequest request) =>
        QueuesController.MoveBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.Active, HttpContext.RequestAborted);

    [HttpPost("{topicName}/subscriptions/{subscriptionName}/deadletter/move-batch")]
    public Task<ActionResult> MoveDeadLetterMessages(string topicName, string subscriptionName, [FromBody] MoveBatchRequest request) =>
        QueuesController.MoveBatch(GetProvider(), _logger, topicName, subscriptionName, request, MessageSubQueue.DeadLetter, HttpContext.RequestAborted);
}
