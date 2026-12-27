using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SGSClient.Core.DTOs.Rofw;
using SGSClient.Core.Interfaces;

namespace SGSClient.Api.Controllers.Legacy;

/// <summary>Compatibility routes from the previous SGSClient.Api (Realm of Five Winds).</summary>
[ApiController]
[AllowAnonymous]
[Route("api/rofw")]
[Route("rofw")]
public sealed class RofwController(IRofwLegacyService rofw) : ControllerBase
{
    [HttpGet("health")]
    public IActionResult Health() => Ok(new { ok = true, database = rofw.IsConfigured });

    [HttpPost("submit-score")]
    public async Task<IActionResult> SubmitScore([FromBody] RofwScoreRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.SubmitScoreAsync(request, cancellationToken);
        return Ok(new { message = "Score saved successfully!" });
    }

    [HttpGet("get-scores")]
    public async Task<IActionResult> GetScores([FromQuery] int limit = 100, CancellationToken cancellationToken = default)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var scores = await rofw.GetScoresAsync(limit, cancellationToken);
        return Ok(scores);
    }

    [HttpPost("update-achievements")]
    public async Task<IActionResult> UpdateAchievements(
        [FromBody] RofwUpdateAchievementsRequest request,
        CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.UpdateAchievementsAsync(request, cancellationToken);
        return Ok(new { message = "Achievements updated successfully!" });
    }

    [HttpPost("update-face")]
    public async Task<IActionResult> UpdateFace([FromBody] RofwUpdateFaceRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        return await rofw.UpdateFaceAsync(request, cancellationToken) switch
        {
            FaceSaveResult.Saved => Ok(new { message = "Face updated successfully!", face = request.NewFaceId }),
            FaceSaveResult.PlayerMissing => NotFound(new { error = "player_not_found" }),
            FaceSaveResult.Locked => StatusCode(StatusCodes.Status403Forbidden, new { error = "face_locked" }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    [HttpPost("save-stats")]
    public async Task<IActionResult> SaveStats([FromBody] RofwSaveStatsRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.SaveStatsAsync(request, cancellationToken);
        return Ok(new { message = "Stats saved successfully!" });
    }

    [HttpPost("update-lp")]
    public async Task<IActionResult> UpdateLp([FromBody] RofwUpdateLpRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.UpdateLpAsync(request, cancellationToken);
        return Ok(new { message = "LP updated successfully!" });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] RofwLoginRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var profile = await rofw.LoginAsync(request, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RofwRegisterRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.RegisterAsync(request, cancellationToken);
        return Ok(new { message = "Registration successful!" });
    }

    [HttpPost("update-synergies")]
    public async Task<IActionResult> UpdateSynergies(
        [FromBody] RofwUpdateSynergiesRequest request,
        CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.UpdateSynergiesAsync(request, cancellationToken);
        return Ok(new { message = "Synergies updated successfully!" });
    }

    [HttpGet("ranking")]
    public async Task<IActionResult> GetRanking(
        [FromQuery] int offset = 0,
        [FromQuery] int take = 7,
        [FromQuery] int playerId = 0,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        return Ok(await rofw.GetRankingAsync(offset, take, playerId, cancellationToken));
    }

    [HttpGet("top-runs")]
    public async Task<IActionResult> GetTopRuns(
        [FromQuery] int offset = 0,
        [FromQuery] int take = 12,
        [FromQuery] int playerId = 0,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        return Ok(await rofw.GetTopRunsAsync(offset, take, playerId, cancellationToken));
    }

    [HttpGet("player-card")]
    public async Task<IActionResult> GetPlayerCard([FromQuery] int id, CancellationToken cancellationToken = default)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var card = await rofw.GetPlayerCardAsync(id, cancellationToken);
        return card is null ? NotFound() : Ok(card);
    }

    [HttpPost("opponents")]
    public async Task<IActionResult> GetOpponents([FromBody] RofwOpponentsRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        return Ok(await rofw.GetOpponentsAsync(request, cancellationToken));
    }

    [HttpPost("coop/ghost")]
    public async Task<IActionResult> AddCoopGhost([FromBody] RofwAddGhostRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        if (request.PlayerId <= 0 || request.PartnerId <= 0 || request.PlayerId == request.PartnerId
            || request.CurrentRound is < 1 or > 40
            || string.IsNullOrEmpty(request.Comp) || request.Comp.Length > 65536)
        {
            return BadRequest();
        }

        await rofw.AddGhostAsync(request with { Ranked = false }, cancellationToken);
        return Ok();
    }

    [HttpPost("add-ghost")]
    public async Task<IActionResult> AddGhost([FromBody] RofwAddGhostRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        // Duchy par wchodzą tylko przez coop/ghost, które sprawdza dane.
        await rofw.AddGhostAsync(request with { PartnerId = 0 }, cancellationToken);
        return Ok(new { message = "Ghost saved successfully!" });
    }

    private IActionResult? Unavailable() =>
        rofw.IsConfigured
            ? null
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                errors = new[] { "ROFW database is not configured (ConnectionStrings:RofwDatabase)." }
            });
}
