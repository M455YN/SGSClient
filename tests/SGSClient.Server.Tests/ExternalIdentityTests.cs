using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SGSClient.Api.Auth;
using SGSClient.Core.Configuration;
using SGSClient.Infrastructure.Server.Persistence;
using SGSClient.Infrastructure.Server.Persistence.Entities;

namespace SGSClient.Server.Tests;

public sealed class ExternalIdentityTests
{
    [Theory]
    [InlineData("new-oid", "ala@x.pl", "b2c-sub")] // migrated player keeps the old account
    [InlineData("fresh-oid", "new@x.pl", "fresh-oid")] // new player
    [InlineData("known-oid", null, "known-oid")] // player who registered in External ID earlier
    [InlineData("unmapped-oid", "ala@x.pl", null)] // forgotten in the map: refuse, no empty duplicate
    [InlineData("fresh-oid", null, null)] // unknown and no email to check against: refuse
    [InlineData(null, "new@x.pl", null)]
    public async Task ResolvesSub(string? oid, string? email, string? expectedSub)
    {
        await using var db = new SgsServerDbContext(new DbContextOptionsBuilder<SgsServerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options);
        db.Users.AddRange(
            new UserEntity { AzureSub = "b2c-sub", DisplayName = "Ala", Email = "ala@x.pl" },
            new UserEntity { AzureSub = "known-oid", DisplayName = "Ola" });
        await db.SaveChangesAsync();

        List<Claim> claims = [new("sub", "pairwise")];
        if (oid is not null) claims.Add(new("oid", oid));
        if (email is not null) claims.Add(new("email", email));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        var settings = new AzureAdSettings { ExternalUserMap = " new-oid = b2c-sub ; " };

        var error = await ExternalIdentity.ApplyAsync(principal, settings.ParseExternalUserMap(), db);

        Assert.Equal(expectedSub is null, error is not null);
        if (expectedSub is not null)
        {
            Assert.Equal(expectedSub, Assert.Single(principal.FindAll("sub")).Value);
        }
    }

    [Fact]
    public void MalformedMapThrows() =>
        Assert.Throws<FormatException>(() => new AzureAdSettings { ExternalUserMap = "no-separator" }.ParseExternalUserMap());
}
