using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using SGSClient.Core.DTOs.Rofw;
using SGSClient.Infrastructure.Server.Services;

namespace SGSClient.Api.Auth;

public sealed class RofwSessionHandler(Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> opt,
    ILoggerFactory log, UrlEncoder encoder, Accounts accounts) : AuthenticationHandler<AuthenticationSchemeOptions>(opt,log,encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();
        var player=await accounts.Resolve(header.Substring(7),Context.RequestAborted);
        if (player==null) return AuthenticateResult.Fail("Invalid session");
        Context.Items[typeof(RofwLoginResponse)]=player;
        var identity=new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,player.Id.ToString())},Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name));
    }
}
