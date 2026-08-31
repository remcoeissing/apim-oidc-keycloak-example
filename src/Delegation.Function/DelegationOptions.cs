namespace Delegation.Function;

public sealed record DelegationOptions(
    string ValidationKey,
    string KeycloakIssuer,
    string KeycloakClientId,
    string KeycloakClientSecret,
    string OidcCallbackUrl,
    string ApimResourceId,
    string DeveloperPortalUrl)
{
    public static DelegationOptions FromEnvironment() => new(
        GetRequired("DELEGATION_VALIDATION_KEY"),
        GetRequired("KEYCLOAK_ISSUER").TrimEnd('/'),
        GetRequired("KEYCLOAK_DELEGATION_CLIENT_ID"),
        GetRequired("KEYCLOAK_DELEGATION_CLIENT_SECRET"),
        GetRequired("OIDC_CALLBACK_URL"),
        GetRequired("APIM_RESOURCE_ID").TrimEnd('/'),
        GetRequired("APIM_DEVELOPER_PORTAL_URL").TrimEnd('/'));

    private static string GetRequired(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Required setting '{name}' is missing.");
}