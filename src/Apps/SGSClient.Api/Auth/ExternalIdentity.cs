using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using SGSClient.Core.Auth;
using SGSClient.Core.Configuration;
using SGSClient.Infrastructure.Server.Persistence;

namespace SGSClient.Api.Auth;

/// <summary>
/// Entra External ID tokens carry a new, per-app <c>sub</c>, while users are stored by their B2C <c>sub</c>.
/// Rewrites <c>sub</c> once, right after validation, so the rest of the API does not care which tenant signed in.
/// </summary>
public static class ExternalIdentity
{
    public static async Task OnTokenValidated(TokenValidatedContext context, AzureAdSettings settings)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<SgsServerDbContext>();
        if (await ApplyAsync(context.Principal!, settings.ParseExternalUserMap(), db) is { } error)
        {
            context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("SGSClient.Api.Jwt")
                .LogWarning("External ID sign-in refused: {Reason}", error);
            context.Fail(error);
        }
    }

    /// <summary>Returns null on success, otherwise why the sign-in must be refused.</summary>
    public static async Task<string?> ApplyAsync(
        ClaimsPrincipal principal,
        IReadOnlyDictionary<string, string> userMap,
        SgsServerDbContext db)
    {
        var oid = principal.FindFirst("oid")?.Value;
        if (string.IsNullOrWhiteSpace(oid) || principal.Identity is not ClaimsIdentity identity)
        {
            return "Token has no oid claim.";
        }

        if (!userMap.TryGetValue(oid, out var sub))
        {
            sub = oid;
            if (!await db.Users.AnyAsync(u => u.AzureSub == oid))
            {
                // A player missing from the map would otherwise get a new, empty account.
                var email = EmailClaimHelper.FromPrincipal(principal)
                    ?? EmailClaimHelper.Normalize(principal.FindFirst("preferred_username")?.Value);
                if (email is null)
                {
                    return $"oid {oid} is unknown and the token has no email (add the 'email' optional claim).";
                }

                if (await db.Users.AnyAsync(u => u.Email == email))
                {
                    return $"oid {oid} is not in ExternalUserMap, but an account with its email already exists.";
                }
            }
        }

        foreach (var claim in identity.FindAll(c => c.Type is "sub" or ClaimTypes.NameIdentifier).ToList())
        {
            identity.RemoveClaim(claim);
        }

        identity.AddClaim(new Claim("sub", sub));
        return null;
    }
}
