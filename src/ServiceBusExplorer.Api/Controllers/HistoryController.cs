using ServiceBusExplorer.Api.Connections;
using Microsoft.AspNetCore.Mvc;
using ServiceBusExplorer.Api.History;

namespace ServiceBusExplorer.Api.Controllers;

/// <summary>What <c>PUT api/history/settings</c> takes.</summary>
public sealed record HistorySettingsRequest(bool Enabled, int KeepDays);

/// <summary>The Monitoring history: its setting, what its file holds, and its deletion. A failure answers a fixed sentence.</summary>
[ApiController]
[Route("api/history")]
public class HistoryController(HistoryService history) : ControllerBase
{
    internal const string ReadFailed = "Could not read the Monitoring history.";
    internal const string SaveFailed = "Could not save the Monitoring history setting.";
    internal const string DeleteFailed = "Could not delete the Monitoring history.";
    internal const string UndefinedPeriod = "Keep the history for 1, 7, 30 or 90 days.";

    /// <summary>The setting and what the file holds.</summary>
    [HttpGet]
    public ActionResult<HistoryState> Get() => Answer(history.Get(), ReadFailed);

    /// <summary>
    /// What this app did, newest first, and the totals by kind of the last 24 hours: from the file with the history
    /// on, from this session with it off.
    /// </summary>
    [HttpGet("operations")]
    public IActionResult Operations() => history.Operations() is { } operations && history.Totals(DateTimeOffset.UtcNow.AddHours(-23)) is { } totals
        ? Ok(new { enabled = history.Enabled, operations, totals })
        : StatusCode(StatusCodes.Status500InternalServerError, new { message = ReadFailed });

    /// <summary>The last 24 hours of the connected broker and of this app, one entry per hour, oldest first.</summary>
    [HttpGet("hours")]
    public IActionResult Hours() => history.Hours(DateTimeOffset.UtcNow, RequestConnection.Of(HttpContext, ConnectionsController.Registry).ConnectionId ?? string.Empty) is { } hours
        ? Ok(new { enabled = history.Enabled, hours })
        : StatusCode(StatusCodes.Status500InternalServerError, new { message = ReadFailed });

    /// <summary>Stores the setting; turning it off deletes the history. 400 for a period that is not offered.</summary>
    [HttpPut("settings")]
    public ActionResult<HistoryState> Change(HistorySettingsRequest request) => HistoryService.Periods.Contains(request.KeepDays)
        ? Answer(history.Change(request.Enabled, request.KeepDays), SaveFailed)
        : BadRequest(new { message = UndefinedPeriod });

    /// <summary>Deletes every record; the setting stays.</summary>
    [HttpDelete]
    public IActionResult Delete() => history.Delete() ? NoContent() : StatusCode(StatusCodes.Status500InternalServerError, new { message = DeleteFailed });

    private ActionResult<HistoryState> Answer(HistoryState? state, string failure) => state is not null
        ? Ok(state)
        : StatusCode(StatusCodes.Status500InternalServerError, new { message = failure });
}
