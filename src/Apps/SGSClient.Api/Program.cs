using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SGSClient.Api.Auth;
using SGSClient.Infrastructure.Server.Services;
using Microsoft.AspNetCore.Identity;
using SGSClient.Api.Hubs;
using SGSClient.Core.Configuration;
using SGSClient.Core.Interfaces;
using SGSClient.Infrastructure.Server;
using SGSClient.Infrastructure.Server.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true, reloadOnChange: true);

builder.Services.Configure<AzureAdSettings>(builder.Configuration.GetSection(AzureAdSettings.SectionName));
builder.Services.Configure<AdminSettings>(builder.Configuration.GetSection(AdminSettings.SectionName));
builder.Services.Configure<MaintenanceSettings>(builder.Configuration.GetSection(MaintenanceSettings.SectionName));
var azureAd = builder.Configuration.GetSection(AzureAdSettings.SectionName).Get<AzureAdSettings>() ?? new AzureAdSettings();

// Offline ROFW administration never starts the web host or initializes the SGS database.
var rofwHasher = new PasswordHasher<string>(Options.Create(new PasswordHasherOptions { IterationCount = 220000 }));
if (args is ["--rofw-migrate-passwords"])
{
    await new Accounts(builder.Configuration, rofwHasher).Migrate();
    return;
}
if (args.FirstOrDefault() == "rofw-review")
{
    await new RankedRuns(new Accounts(builder.Configuration, rofwHasher)).Review(args);
    return;
}

builder.Services.AddControllers();
builder.Services.AddSingleton<Accounts>();
builder.Services.AddSingleton<RankedRuns>();
builder.Services.AddSingleton<IPasswordHasher<string>>(rofwHasher);
builder.Services.AddAuthentication()
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, RofwSessionHandler>("RofwSession", null);
builder.Services.AddSignalR();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = SGSClient.Core.Packaging.SgsPackageRules.MaxZipBytes;
});
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = SGSClient.Core.Packaging.SgsPackageRules.MaxZipBytes;
});
builder.Services.AddServerInfrastructure(builder.Configuration);
builder.Services.AddAuthorization();

if (azureAd.IsConfigured)
{
    JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

    // Fail at startup, not on the first sign-in, if the map is malformed.
    azureAd.ParseExternalUserMap();

    static string? HubToken(HttpContext http)
    {
        var accessToken = http.Request.Query["access_token"].ToString();
        return accessToken.Length > 0 && http.Request.Path.StartsWithSegments("/hubs") ? accessToken : null;
    }

    static void Configure(
        JwtBearerOptions options,
        string metadataAddress,
        string[] audiences,
        Func<TokenValidatedContext, Task> onValidated)
    {
        options.MapInboundClaims = false;
        options.MetadataAddress = metadataAddress;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            NameClaimType = "name",
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidAudiences = audiences
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                context.Token = HubToken(context.HttpContext);
                return Task.CompletedTask;
            },
            OnTokenValidated = onValidated,
            OnAuthenticationFailed = context =>
            {
                var logger = context.HttpContext.RequestServices
                    .GetService<ILoggerFactory>()
                    ?.CreateLogger("SGSClient.Api.Jwt");
                logger?.LogWarning(context.Exception, "JWT authentication failed for {Path}",
                    context.Request.Path);
                return Task.CompletedTask;
            }
        };
    }

    var auth = builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddPolicyScheme(JwtBearerDefaults.AuthenticationScheme, null, options =>
            options.ForwardDefaultSelector = context =>
            {
                // Game session tokens must not enter the JWT parser or its failure logs.
                if (context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()
                    ?.ControllerTypeInfo.AsType() == typeof(SGSClient.Api.Controllers.Legacy.RofwController))
                    return "RofwSession";
                if (!azureAd.IsB2CConfigured) return "External";
                if (!azureAd.IsExternalConfigured) return "B2C";

                // Unvalidated peek, only to pick the scheme; that scheme then checks signature, issuer and audience.
                var header = context.Request.Headers.Authorization.ToString();
                var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    ? header["Bearer ".Length..].Trim()
                    : HubToken(context);
                var handler = new JwtSecurityTokenHandler();
                return token is not null
                    && handler.CanReadToken(token)
                    && Uri.TryCreate(handler.ReadJwtToken(token).Issuer, UriKind.Absolute, out var issuer)
                    && issuer.Host.EndsWith(".ciamlogin.com", StringComparison.OrdinalIgnoreCase)
                        ? "External"
                        : "B2C";
            });

    if (azureAd.IsB2CConfigured)
    {
        // Accept app client id and optional dedicated API audience (ID vs access token).
        string[] audiences = string.IsNullOrWhiteSpace(azureAd.ApiAudience)
            ? [azureAd.ClientId]
            : [azureAd.ApiAudience, azureAd.ClientId];
        auth.AddJwtBearer("B2C", options => Configure(options, azureAd.MetadataAddress, audiences, _ => Task.CompletedTask));
    }

    if (azureAd.IsExternalConfigured)
    {
        auth.AddJwtBearer("External", options => Configure(
            options,
            azureAd.ExternalMetadataAddress,
            [azureAd.ExternalClientId],
            context => ExternalIdentity.OnTokenValidated(context, azureAd)));
    }
}
else
{
    // Without Azure AD every caller is local user 1 with admin rights: development only.
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "AzureAd is not configured. Set AzureAd:Enabled=true, AzureAd:ClientId, AzureAd:TenantName and AzureAd:SigninPolicy.");
    }

    // Always register a default scheme so AuthorizationMiddleware Challenge does not 500
    // when AzureAd is disabled (see MeController / [Authorize] without JwtBearer).
    builder.Services
        .AddAuthentication("Disabled")
        .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, DisabledAuthenticationHandler>(
            "Disabled",
            _ => { });
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Traefik / nginx / Portainer proxy sits in another container. Trust forwarded headers only from private
    // (Docker) networks and loopback, so a client on the internet cannot fake its address or scheme.
    foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" })
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static RateLimitPartition<string> PerIp(HttpContext context, string prefix, int count) =>
        RateLimitPartition.GetFixedWindowLimiter(prefix + context.Connection.RemoteIpAddress, _ =>
            new FixedWindowRateLimiterOptions { PermitLimit = count, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
    options.AddPolicy("RofwLogin", context => PerIp(context, "login:", 12));
    options.AddPolicy("RofwRequests", context => PerIp(context, "rofw:", 360));
    // One package at a time: each is copied to disk (up to 2 GB) before it is checked, and two uploads of a new
    // symbol raced past the owner check. The limiter runs before the body is read, so waiting uploads use no disk.
    options.AddConcurrencyLimiter(SGSClient.Api.Controllers.GamesController.PackageUploadPolicy, limiter =>
    {
        limiter.PermitLimit = 1;
        limiter.QueueLimit = 4;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod());
});

var app = builder.Build();

await SgsServerDbInitializer.InitializeAsync(app.Services);

app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/api/rofw/v2") || path.StartsWithSegments("/rofw/v2"))
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
    }
    await next();
});

var httpsRedirect = app.Configuration.GetValue("HttpsRedirection:Enabled", app.Environment.IsDevelopment());
if (httpsRedirect)
{
    app.UseHttpsRedirection();
}

app.UseCors();
app.UseRateLimiter();

app.MapGet("/health", (IOptionsMonitor<MaintenanceSettings> maintenance) =>
    Results.Ok(new { status = "ok", maintenance = maintenance.CurrentValue.Enabled }));

LogLegacyApi(
    app,
    app.Services.GetRequiredService<IRofwLegacyService>().IsConfigured,
    "ROFW compatibility API is enabled (/api/rofw/* and /rofw/*).",
    "ROFW compatibility API is disabled. Set ConnectionStrings:RofwDatabase to keep Realm of Five Winds working.");
LogLegacyApi(
    app,
    app.Services.GetRequiredService<IReportingoLegacyService>().IsConfigured,
    "Reportingo compatibility API is enabled (/api/reportingo/* and /reportingo/*).",
    "Reportingo compatibility API is disabled. Set ConnectionStrings:ReportingoDatabase to keep bug reports working.");

app.UseAuthentication();
app.UseMiddleware<MaintenanceMiddleware>();
app.UseAuthorization();
app.MapControllers();
app.MapHub<ChatHub>("/hubs/social");

app.Run();

public partial class Program
{
    private static void LogLegacyApi(WebApplication app, bool enabled, string enabledMessage, string disabledMessage)
    {
        if (enabled)
        {
            app.Logger.LogInformation(enabledMessage);
        }
        else
        {
            app.Logger.LogWarning(disabledMessage);
        }
    }
}
