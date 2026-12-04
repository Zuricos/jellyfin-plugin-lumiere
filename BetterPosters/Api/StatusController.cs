using System;
using System.Threading;
using System.Threading.Tasks;
using BetterPosters.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BetterPosters.Api;

/// <summary>
/// The settings page's live data: run progress, how many titles have posters, and the preview (admins only).
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("BetterPosters")]
public class StatusController : ControllerBase
{
    private readonly PosterService _posters;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatusController"/> class.
    /// </summary>
    /// <param name="posters">The poster service.</param>
    public StatusController(PosterService posters)
    {
        _posters = posters;
    }

    /// <summary>
    /// How the poster run is going.
    /// </summary>
    /// <returns>The status.</returns>
    [HttpGet("Status")]
    public IActionResult Status() => Ok(RunStatus.Snapshot());

    /// <summary>
    /// How many titles have a Lumière poster.
    /// </summary>
    /// <returns>Titles with a poster and titles in total.</returns>
    [HttpGet("Coverage")]
    public IActionResult Coverage()
    {
        var (done, total) = _posters.Coverage();
        return Ok(new { done, total });
    }

    /// <summary>
    /// A poster for one of the library's movies, made with the settings as they are on the page (not saved).
    /// </summary>
    /// <param name="settings">The settings on the page.</param>
    /// <param name="pick">Which movie (the page's shuffle button counts up).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The poster as a JPEG.</returns>
    [HttpPost("Preview")]
    public async Task<IActionResult> Preview([FromBody] PluginConfiguration settings, [FromQuery] int pick, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        for (var i = 0; i < 4; i++)
        {
            var item = _posters.PreviewItem(pick + i);
            if (item is null)
            {
                return NotFound();
            }

            var bytes = await _posters.PreviewAsync(item, settings, cancellationToken).ConfigureAwait(false);
            if (bytes is not null)
            {
                Response.Headers["X-Lumiere-Title"] = Uri.EscapeDataString(item.Name ?? string.Empty);
                return File(bytes, "image/jpeg");
            }
        }

        return NotFound();
    }
}
