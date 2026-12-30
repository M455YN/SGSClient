using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using SGSClient.Infrastructure.Server.Services;
using Microsoft.AspNetCore.Mvc;
using SGSClient.Core.DTOs.Rofw;
using SGSClient.Core.Interfaces;

namespace SGSClient.Api.Controllers.Legacy;

/// <summary>Realm of Five Winds v2. Writes require a game session.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = "RofwSession")]
[RequestSizeLimit(262144)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting("RofwRequests")]
[Route("rofw/v2")]
[Route("api/rofw/v2")]
public sealed class RofwController(IRofwLegacyService rofw, Accounts accounts, RankedRuns ranks) : ControllerBase
{
    RofwLoginResponse Player => (RofwLoginResponse)HttpContext.Items[typeof(RofwLoginResponse)]!;

    static bool ValidUnlocks(string value) =>
        value is { Length: > 0 and <= 8192 } && value[0]=='S' && value[^1]=='S' &&
        value.Split('S',StringSplitOptions.RemoveEmptyEntries).All(t =>
            t.Length <= 5 && t.All(char.IsAsciiDigit) && int.TryParse(t,out _));

    [AllowAnonymous]
    [HttpGet("/api/rofw/health")]
    [HttpGet("/rofw/health")]
    public IActionResult Health() => Ok(new { ok = true, database = rofw.IsConfigured });

    [HttpGet("session")]
    public IActionResult Session() => Ok(Player);

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await accounts.Logout(Player.Token,ct);
        return NoContent();
    }

    [HttpPost("ranked/start")]
    public async Task<IActionResult> StartRanked(StartRun request,CancellationToken ct)
    {
        if (request.Fractions is < 1 or > 5) return BadRequest();
        var run = await ranks.Start(Player.Id,request,ct);
        return run is null ? Conflict() : Ok(run);
    }

    [HttpPost("ranked/submit")]
    public async Task<IActionResult> SubmitRanked(SubmitRun request,CancellationToken ct)
    {
        if (!request.Valid) return BadRequest();
        var result = await ranks.Submit(Player.Id, request, ct);
        if (result == null) return Conflict();
        return result.Pending ? Accepted(result) : Ok(result);
    }

    [AllowAnonymous]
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
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (!ValidUnlocks(request.NewValue)) return BadRequest();
        request = request with { OnlyIfLonger = true };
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
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var result = await rofw.UpdateFaceAsync(request, cancellationToken);
        return result switch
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
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (request.Round is < 0 or > 10000 || request.Win < 0 || request.Win > request.Round || request.Comp?.Length > 65536 ||
            request.Fraction is not {Length: > 0 and <= 16} || request.Fraction.Any(x => x!='0' && x!='1')) return BadRequest();
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.SaveStatsAsync(request, cancellationToken);
        return Ok(new { message = "Stats saved successfully!" });
    }

    [AllowAnonymous,EnableRateLimiting("RofwLogin")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] RofwLoginRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var profile = await accounts.Login(request, cancellationToken);
        return profile is null ? Unauthorized() : Ok(profile);
    }

    [AllowAnonymous,EnableRateLimiting("RofwLogin")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RofwRegisterRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        if (!await accounts.Register(request,cancellationToken)) return BadRequest();
        return Ok(new { message = "Registration successful!" });
    }

    [HttpPost("update-synergies")]
    public async Task<IActionResult> UpdateSynergies(
        [FromBody] RofwUpdateSynergiesRequest request,
        CancellationToken cancellationToken)
    {
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (!ValidUnlocks(request.NewValue)) return BadRequest();
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.UpdateSynergiesAsync(request, cancellationToken);
        return Ok(new { message = "Synergies updated successfully!" });
    }

    [AllowAnonymous]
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

    [AllowAnonymous]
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

    [AllowAnonymous]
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

    [AllowAnonymous]
    [HttpPost("opponents")]
    public async Task<IActionResult> GetOpponents([FromBody] RofwOpponentsRequest request, CancellationToken cancellationToken)
    {
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        var profile = HttpContext.Items[typeof(RofwLoginResponse)] as RofwLoginResponse;
        if (request.Ranked && profile == null) return Unauthorized();
        request = request with { PlayerId = profile?.Id ?? 0, PlayerName = profile?.Name ?? "", LP = profile?.LP ?? 0 };
        return Ok(await rofw.GetOpponentsAsync(request, cancellationToken));
    }

    [HttpPost("coop/ghost")]
    public async Task<IActionResult> AddCoopGhost([FromBody] RofwAddGhostRequest request, CancellationToken cancellationToken)
    {
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (request.Ranked) return Forbid("RofwSession");
        if (request.CurrentRound is < 1 or > 10000 || string.IsNullOrEmpty(request.Comp) || request.Comp.Length > 65536 || request.Version?.Length > 32) return BadRequest();
        request = request with { Name = Player.Name, FaceId = Player.Face, LP = Player.LP };
        if (Unavailable() is { } unavailable) return unavailable;
        if (request.PlayerId <= 0 || request.PartnerId <= 0 || request.PlayerId == request.PartnerId ||
            request.ThirdPlayerId < 0 || request.ThirdPlayerId == request.PlayerId || request.ThirdPlayerId == request.PartnerId ||
            request.CurrentRound is < 1 or > 40 || request.Version?.Length > 32 || string.IsNullOrEmpty(request.Comp) || request.Comp.Length > 65536)
            return BadRequest();
        await rofw.AddGhostAsync(request with { Ranked = false }, cancellationToken);
        return Ok();
    }

    [HttpPost("add-ghost")]
    public async Task<IActionResult> AddGhost([FromBody] RofwAddGhostRequest request, CancellationToken cancellationToken)
    {
        if (request.PlayerId != Player.Id) return Forbid("RofwSession");
        if (request.Ranked) return Forbid("RofwSession");
        if (request.CurrentRound is < 1 or > 10000 || string.IsNullOrEmpty(request.Comp) || request.Comp.Length > 65536 || request.Version?.Length > 32) return BadRequest();
        request = request with { Name = Player.Name, FaceId = Player.Face, LP = Player.LP };
        if (Unavailable() is { } unavailable)
        {
            return unavailable;
        }

        await rofw.AddGhostAsync(request with { PartnerId = 0, ThirdPlayerId = 0 }, cancellationToken);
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
