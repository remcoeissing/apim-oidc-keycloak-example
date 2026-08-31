[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$KeycloakUrl,

    [Parameter(Mandatory)]
    [string]$RealmName,

    [Parameter(Mandatory)]
    [string]$ApiAudience,

    [Parameter(Mandatory)]
    [string]$ApimOAuthRedirectUri,

    [Parameter(Mandatory)]
    [string]$DeveloperPortalClientSecret,

    [Parameter(Mandatory)]
    [string]$DelegationCallbackUri,

    [Parameter(Mandatory)]
    [securestring]$DelegationClientSecret,

    [Parameter(Mandatory)]
    [string]$TestUserName,

    [Parameter(Mandatory)]
    [string]$TestUserEmail,

    [Parameter(Mandatory)]
    [securestring]$TestUserPassword,

    [Parameter(Mandatory)]
    [securestring]$KeycloakAdminPassword
)

$ErrorActionPreference = 'Stop'
$templatePath = Join-Path $PSScriptRoot '..\keycloak\realm-template.json'
$secureStringToPlainText = {
    param([securestring]$Value)
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try {
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    }
}

$adminPassword = & $secureStringToPlainText $KeycloakAdminPassword
$delegationClientSecretPlainText = & $secureStringToPlainText $DelegationClientSecret
$testUserPasswordPlainText = & $secureStringToPlainText $TestUserPassword

try {
    $tokenResponse = Invoke-RestMethod -Method Post -Uri "$KeycloakUrl/realms/master/protocol/openid-connect/token" -ContentType 'application/x-www-form-urlencoded' -Body @{
        client_id = 'admin-cli'
        grant_type = 'password'
        username = 'keycloakadmin'
        password = $adminPassword
    }

    $headers = @{ Authorization = "Bearer $($tokenResponse.access_token)" }
    $delegationClient = @{
        clientId = 'developer-portal-delegation'
        name = 'APIM Developer Portal Delegation'
        enabled = $true
        protocol = 'openid-connect'
        publicClient = $false
        secret = $delegationClientSecretPlainText
        standardFlowEnabled = $true
        directAccessGrantsEnabled = $false
        implicitFlowEnabled = $false
        serviceAccountsEnabled = $false
        redirectUris = @($DelegationCallbackUri)
        webOrigins = @()
        attributes = @{
            'pkce.code.challenge.method' = 'S256'
        }
    }

    try {
        Invoke-RestMethod -Method Get -Uri "$KeycloakUrl/admin/realms/$RealmName" -Headers $headers | Out-Null
        $clients = @(Invoke-RestMethod -Method Get -Uri "$KeycloakUrl/admin/realms/$RealmName/clients?clientId=developer-portal-delegation" -Headers $headers)
        $clientJson = $delegationClient | ConvertTo-Json -Depth 10
        if ($clients.Count -eq 0) {
            Invoke-RestMethod -Method Post -Uri "$KeycloakUrl/admin/realms/$RealmName/clients" -Headers $headers -ContentType 'application/json' -Body $clientJson | Out-Null
            Write-Host "Created delegation client in existing realm '$RealmName'."
        }
        else {
            Invoke-RestMethod -Method Put -Uri "$KeycloakUrl/admin/realms/$RealmName/clients/$($clients[0].id)" -Headers $headers -ContentType 'application/json' -Body $clientJson | Out-Null
            Write-Host "Updated delegation client in existing realm '$RealmName'."
        }
        return
    }
    catch {
        if ($_.Exception.Response.StatusCode.value__ -ne 404) { throw }
    }

    $realmJson = Get-Content -Raw $templatePath
    $realmJson = $realmJson.Replace('${KEYCLOAK_REALM}', $RealmName)
    $realmJson = $realmJson.Replace('${API_AUDIENCE}', $ApiAudience)
    $realmJson = $realmJson.Replace('${APIM_OAUTH_REDIRECT_URI}', $ApimOAuthRedirectUri)
    $realmJson = $realmJson.Replace('${DEVELOPER_PORTAL_CLIENT_SECRET}', $DeveloperPortalClientSecret)
    $realmJson = $realmJson.Replace('${DELEGATION_CALLBACK_URI}', $DelegationCallbackUri)
    $realmJson = $realmJson.Replace('${DELEGATION_CLIENT_SECRET}', $delegationClientSecretPlainText)
    $realmJson = $realmJson.Replace('${TEST_USER_NAME}', $TestUserName)
    $realmJson = $realmJson.Replace('${TEST_USER_EMAIL}', $TestUserEmail)
    $realmJson = $realmJson.Replace('${TEST_USER_PASSWORD}', $testUserPasswordPlainText)

    Invoke-RestMethod -Method Post -Uri "$KeycloakUrl/admin/realms" -Headers $headers -ContentType 'application/json' -Body $realmJson | Out-Null
    Write-Host "Created Keycloak realm '$RealmName'."
}
finally {
    Remove-Variable adminPassword -ErrorAction SilentlyContinue
    Remove-Variable delegationClientSecretPlainText -ErrorAction SilentlyContinue
    Remove-Variable testUserPasswordPlainText -ErrorAction SilentlyContinue
}
