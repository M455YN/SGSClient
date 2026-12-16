using SGSClient.Core.Configuration;

namespace SGSClient.Core.Tests;

public sealed class AzureAdSettingsTests
{
    [Fact]
    public void ExternalSignIn_DoesNotAskForTheB2CApiScope()
    {
        const string b2cScope = "https://tenant.onmicrosoft.com/SGSClient/API.Access";
        var settings = new AzureAdSettings { Enabled = true, Scopes = [b2cScope] };
        Assert.Equal([b2cScope], settings.SignInScopes);

        settings.ExternalTenantName = "t";
        settings.ExternalTenantId = "id";
        settings.ExternalClientId = "c";
        Assert.Equal(["openid", "offline_access"], settings.SignInScopes);
    }
}
