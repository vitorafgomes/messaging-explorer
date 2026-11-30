using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using ServiceBusExplorer.Api.LocalBrokers;

namespace ServiceBusExplorer.Api.Controllers;

/// <summary>
/// The local test brokers in Docker: their state, and the add, start, stop and remove of each. <c>{broker}</c> is
/// exactly <c>servicebus</c> or <c>rabbitmq</c>; anything else is 404 before any command.
/// </summary>
[ApiController]
[Route("api/local-brokers")]
public class LocalBrokersController(LocalBrokerService service) : ControllerBase
{
    internal const string UnknownBroker = "There is no local broker of that name.";

    /// <summary>Docker's state and each broker's; runs no command while no broker is added.</summary>
    [HttpGet]
    public async Task<ActionResult<LocalBrokersView>> Get(CancellationToken cancellationToken) => Ok(await service.GetAsync(cancellationToken));

    /// <summary>Begins the add of a broker; 202 at once, the state says when it finished.</summary>
    [HttpPost("{broker}")]
    public IActionResult Add(string broker, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AddLocalBrokerRequest? request) =>
        LocalBrokerDefinition.Find(broker) is { } found ? Answer(service.BeginAdd(found, request?.LicenseAccepted == true)) : Unknown();

    /// <summary>Begins the start of an added broker; 202 at once, the state says when it answers.</summary>
    [HttpPost("{broker}/start")]
    public IActionResult Start(string broker) =>
        LocalBrokerDefinition.Find(broker) is { } found ? Answer(service.BeginStart(found)) : Unknown();

    /// <summary>Stops an added broker; 204 when it stopped.</summary>
    [HttpPost("{broker}/stop")]
    public async Task<IActionResult> Stop(string broker, CancellationToken cancellationToken) =>
        LocalBrokerDefinition.Find(broker) is { } found ? Answer(await service.StopAsync(found, cancellationToken)) : Unknown();

    /// <summary>Removes the containers and the volumes of a broker; 204 when they are gone. Its connection stays.</summary>
    [HttpDelete("{broker}")]
    public async Task<IActionResult> Remove(string broker, CancellationToken cancellationToken) =>
        LocalBrokerDefinition.Find(broker) is { } found ? Answer(await service.RemoveAsync(found, cancellationToken)) : Unknown();

    private NotFoundObjectResult Unknown() => NotFound(new { message = UnknownBroker });

    private IActionResult Answer(LocalBrokerAnswer answer) => answer.Message is null
        ? StatusCode(answer.StatusCode)
        : StatusCode(answer.StatusCode, new { message = answer.Message });
}
