using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Delegation.Core;

namespace Delegation.Function;

public sealed class ApimUserClient(
    HttpClient httpClient,
    DefaultAzureCredential credential,
    DelegationOptions options)
{
    private const string ApiVersion = "2024-05-01";
    private static readonly TokenRequestContext ManagementScope = new(["https://management.azure.com/.default"]);

    public async Task<string> FindOrCreateAsync(ExternalIdentity identity, CancellationToken cancellationToken)
    {
        var token = await credential.GetTokenAsync(ManagementScope, cancellationToken);
        var escapedEmail = identity.Email.Replace("'", "''", StringComparison.Ordinal);
        var query = Uri.EscapeDataString($"email eq '{escapedEmail}'");
        using var findRequest = CreateRequest(HttpMethod.Get, $"{options.ApimResourceId}/users?$filter={query}&api-version={ApiVersion}", token.Token);
        using var findResponse = await httpClient.SendAsync(findRequest, cancellationToken);
        findResponse.EnsureSuccessStatusCode();

        var users = await findResponse.Content.ReadFromJsonAsync<UserList>(cancellationToken: cancellationToken);
        var existingUser = users?.Value.FirstOrDefault();
        if (existingUser is not null)
        {
            return existingUser.Name;
        }

        var userId = ApimUserIdFactory.Create(identity.Issuer, identity.Subject);
        using var createRequest = CreateRequest(HttpMethod.Put, $"{options.ApimResourceId}/users/{userId}?api-version={ApiVersion}", token.Token);
        createRequest.Content = JsonContent.Create(new
        {
            properties = new
            {
                email = identity.Email,
                firstName = identity.FirstName,
                lastName = identity.LastName,
                state = "active",
                note = "Provisioned by Keycloak developer portal delegation."
            }
        });
        using var createResponse = await httpClient.SendAsync(createRequest, cancellationToken);
        if (createResponse.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.Created))
        {
            createResponse.EnsureSuccessStatusCode();
        }

        return userId;
    }

    public async Task<string> GetSharedAccessTokenAsync(string userId, CancellationToken cancellationToken)
    {
        var token = await credential.GetTokenAsync(ManagementScope, cancellationToken);
        using var request = CreateRequest(HttpMethod.Post, $"{options.ApimResourceId}/users/{Uri.EscapeDataString(userId)}/token?api-version={ApiVersion}", token.Token);
        request.Content = JsonContent.Create(new
        {
            properties = new
            {
                keyType = "primary",
                expiry = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O")
            }
        });
        using var response = await httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<UserToken>(cancellationToken: cancellationToken);
        return result?.Value ?? throw new InvalidOperationException("APIM returned an empty shared-access token.");
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string resourcePath, string accessToken)
    {
        var request = new HttpRequestMessage(method, $"https://management.azure.com{resourcePath}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private sealed record UserList([property: System.Text.Json.Serialization.JsonPropertyName("value")] UserResult[] Value);
    private sealed record UserResult([property: System.Text.Json.Serialization.JsonPropertyName("name")] string Name);
    private sealed record UserToken([property: System.Text.Json.Serialization.JsonPropertyName("value")] string Value);
}