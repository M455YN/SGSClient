# Copies e-mail/password players from the B2C tenant to the External ID tenant and prints SGS_EXTERNAL_USER_MAP.
# Never changes or deletes anything in B2C. Without -Apply it only lists what it would do.
# Re-running is safe: players that already exist in the target are reused.
# Needs: Install-Module Microsoft.Graph.Authentication -Scope CurrentUser
# shortcut: reads one Graph page (999 users), add @odata.nextLink paging if the tenant ever grows past that.
param(
    [Parameter(Mandatory)] [string] $B2CTenantId,
    [Parameter(Mandatory)] [string] $ExternalTenantId,
    [Parameter(Mandatory)] [string] $ExternalDomain, # e.g. szyrgamestudioid.onmicrosoft.com
    [switch] $Apply
)
$ErrorActionPreference = 'Stop'
$graph = 'https://graph.microsoft.com/v1.0'

Connect-MgGraph -TenantId $B2CTenantId -Scopes 'User.Read.All' -ContextScope Process -NoWelcome
$source = (Invoke-MgGraphRequest -Uri "$graph/users?`$top=999&`$select=id,displayName,identities,accountEnabled").value
Disconnect-MgGraph | Out-Null

Connect-MgGraph -TenantId $ExternalTenantId -Scopes 'User.ReadWrite.All' -ContextScope Process -NoWelcome
$target = (Invoke-MgGraphRequest -Uri "$graph/users?`$top=999&`$select=id,identities").value
$existing = @{}
foreach ($u in $target) {
    foreach ($i in $u.identities | Where-Object signInType -eq 'emailAddress') { $existing[$i.issuerAssignedId] = $u.id }
}

$map = @()
foreach ($u in $source) {
    $email = ($u.identities | Where-Object signInType -eq 'emailAddress' | Select-Object -First 1).issuerAssignedId
    if (-not $email) { Write-Warning "SKIP   $($u.id) '$($u.displayName)': no e-mail sign-in (admin account?)"; continue }

    $id = $existing[$email]
    if ($id) { Write-Host "EXISTS $email" }
    elseif (-not $Apply) { Write-Host "WOULD  $email  (b2c id $($u.id))"; continue }
    else {
        # Throwaway password nobody knows: the player sets their own through "Forgot password".
        $password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)) + 'aA1!'
        $body = @{
            displayName      = if ($u.displayName) { $u.displayName } else { 'Player' }
            accountEnabled   = [bool]$u.accountEnabled
            mail             = $email
            identities       = @(@{ signInType = 'emailAddress'; issuer = $ExternalDomain; issuerAssignedId = $email })
            passwordProfile  = @{ password = $password; forceChangePasswordNextSignIn = $false }
            passwordPolicies = 'DisablePasswordExpiration'
        }
        $id = (Invoke-MgGraphRequest -Method POST -Uri "$graph/users" -Body ($body | ConvertTo-Json -Depth 5) -ContentType 'application/json').id
        Write-Host "CREATED $email"
    }
    $map += "$id=$($u.id)"
}
Disconnect-MgGraph | Out-Null

if ($Apply) { "`nSGS_EXTERNAL_USER_MAP=$($map -join ';')" }
else { "`nDry run. Run again with -Apply to create the accounts." }
