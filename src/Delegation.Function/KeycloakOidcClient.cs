using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Delegation.Function;

public sealed record ExternalIdentity(
    string Issuer,
    string Subject,
    string Email,
    string FirstName,
    string LastName);

public sealed class KeycloakOidcClient
{
    private readonly HttpClient httpClient;
    private readonly DelegationOptions options;
    private readonly ConfigurationManager<OpenIdConnectConfiguration> configurationManager;

    public KeycloakOidcClient(HttpClient httpClient, DelegationOptions options)
    {
        this.httpClient = httpClient;
        this.options = options;
        configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
            $"{options.KeycloakIssuer}/.well-known/openid-configuration",
            new OpenIdConnectConfigurationRetriever());
    }

    public string CreateAuthorizationUrl(string state, string nonce, string codeChallenge)
    {
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = options.KeycloakClientId,
            ["redirect_uri"] = options.OidcCallbackUrl,
            ["response_type"] = "code",
            ["scope"] = "openid profile email",
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256"
        };

        return $"{options.KeycloakIssuer}/protocol/openid-connect/auth?{BuildQuery(query)}";
    }

    public async Task<ExternalIdentity> ExchangeAndValidateAsync(
        string code,
        Delegation.Core.DelegationState state,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"{options.KeycloakIssuer}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = options.KeycloakClientId,
                ["client_secret"] = options.KeycloakClientSecret,
                ["redirect_uri"] = options.OidcCallbackUrl,
                ["code"] = code,
                ["code_verifier"] = state.CodeVerifier
            }),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var tokenResponse = await JsonSerializer.DeserializeAsync<TokenResponse>(
            await response.Content.ReadAsStreamAsync(cancellationToken),
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Keycloak returned an empty token response.");

        if (string.IsNullOrWhiteSpace(tokenResponse.IdToken))
        {
            throw new InvalidOperationException("Keycloak did not return an ID token.");
        }

        var oidcConfiguration = await configurationManager.GetConfigurationAsync(cancellationToken);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(tokenResponse.IdToken, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = oidcConfiguration.Issuer,
            ValidateAudience = true,
            ValidAudience = options.KeycloakClientId,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = oidcConfiguration.SigningKeys,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        }, out _);

        if (!string.Equals(principal.FindFirst("nonce")?.Value, state.Nonce, StringComparison.Ordinal))
        {
            throw new SecurityTokenValidationException("The ID token nonce is invalid.");
        }

        var issuer = principal.FindFirst("iss")?.Value ?? throw new SecurityTokenValidationException("The issuer claim is missing.");
        var subject = principal.FindFirst("sub")?.Value ?? throw new SecurityTokenValidationException("The subject claim is missing.");
        var email = principal.FindFirst("email")?.Value ?? throw new SecurityTokenValidationException("The email claim is missing.");
        var firstName = principal.FindFirst("given_name")?.Value ?? "Developer";
        var lastName = principal.FindFirst("family_name")?.Value ?? principal.FindFirst("preferred_username")?.Value ?? "User";

        return new ExternalIdentity(issuer, subject, email, firstName, lastName);
    }

    private static string BuildQuery(IEnumerable<KeyValuePair<string, string?>> values) =>
        string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value ?? string.Empty)}"));

    private sealed record TokenResponse(
        [property: System.Text.Json.Serialization.JsonPropertyName("id_token")] string? IdToken);
}