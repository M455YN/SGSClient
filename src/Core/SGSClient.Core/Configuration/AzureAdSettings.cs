namespace SGSClient.Core.Configuration;

public sealed class AzureAdSettings
{
    public const string SectionName = "AzureAd";

    public bool Enabled { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string TenantName { get; set; } = string.Empty;
    public string SigninPolicy { get; set; } = string.Empty;
    public string PasswordResetPolicy { get; set; } = string.Empty;

    /// <summary>User flow opened by "Utwórz konto". Falls back to <see cref="SigninPolicy"/> when empty.</summary>
    public string SignUpPolicy { get; set; } = string.Empty;

    public string[] Scopes { get; set; } = ["openid", "offline_access"];

    /// <summary>
    /// API audience / App ID URI used when validating access tokens. Defaults to ClientId when empty.
    /// </summary>
    public string ApiAudience { get; set; } = string.Empty;

    public string Domain => $"{TenantName}.onmicrosoft.com";

    public string Authority =>
        $"https://{TenantName}.b2clogin.com/tfp/{Domain}/{SigninPolicy}";

    public string SignUpAuthority =>
        $"https://{TenantName}.b2clogin.com/tfp/{Domain}/{(string.IsNullOrWhiteSpace(SignUpPolicy) ? SigninPolicy : SignUpPolicy)}";

    public string PasswordResetAuthority =>
        $"https://{TenantName}.b2clogin.com/tfp/{Domain}/{PasswordResetPolicy}";

    public string MetadataAddress =>
        $"https://{TenantName}.b2clogin.com/{Domain}/{SigninPolicy}/v2.0/.well-known/openid-configuration";

    // Entra External ID (external tenant). The API accepts both providers while both are set;
    // the client signs in with External ID as soon as it is set.
    public string ExternalTenantName { get; set; } = string.Empty;
    public string ExternalTenantId { get; set; } = string.Empty;
    public string ExternalClientId { get; set; } = string.Empty;

    /// <summary>Migrated players: <c>externalObjectId=b2cSub</c> pairs separated by <c>;</c>.</summary>
    public string ExternalUserMap { get; set; } = string.Empty;

    public string ExternalAuthority =>
        $"https://{ExternalTenantName}.ciamlogin.com/{ExternalTenantId}/v2.0";

    // Scopes may name an API in the B2C tenant, which External ID refuses (AADSTS500207). The API takes the ID token.
    public string[] SignInScopes => IsExternalConfigured ? ["openid", "offline_access"] : Scopes;

    public string ExternalMetadataAddress => $"{ExternalAuthority}/.well-known/openid-configuration";

    public IReadOnlyDictionary<string, string> ParseExternalUserMap() =>
        ExternalUserMap
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', StringSplitOptions.TrimEntries) is [{ Length: > 0 } id, { Length: > 0 } sub]
                ? (id, sub)
                : throw new FormatException($"AzureAd:ExternalUserMap: '{pair}' is not externalObjectId=b2cSub."))
            .ToDictionary(x => x.id, x => x.sub, StringComparer.OrdinalIgnoreCase);

    public bool IsB2CConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(TenantName)
        && !string.IsNullOrWhiteSpace(SigninPolicy);

    public bool IsExternalConfigured =>
        Enabled
        && !string.IsNullOrWhiteSpace(ExternalTenantName)
        && !string.IsNullOrWhiteSpace(ExternalTenantId)
        && !string.IsNullOrWhiteSpace(ExternalClientId);

    public bool IsConfigured => IsB2CConfigured || IsExternalConfigured;
}
