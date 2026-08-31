using System.Net;
using System.Security.Cryptography;
using Delegation.Core;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Delegation.Function;

public sealed class DelegationFunctions(
    DelegationOptions options,
    KeycloakOidcClient oidcClient,
    ApimUserClient apimClient,
    ILogger<DelegationFunctions> logger)
{
    [Function("Delegation")]
    public async Task<HttpResponseData> BeginAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "delegation")] HttpRequestData request)
    {
        var query = System.Web.HttpUtility.ParseQueryString(request.Url.Query);
        var operation = query["operation"];
        var returnUrl = query["returnUrl"];
        var salt = query["salt"];
        var signature = query["sig"];

        if (string.Equals(operation, "SignUp", StringComparison.OrdinalIgnoreCase))
        {
            return await TextAsync(request, HttpStatusCode.Forbidden, "Developer portal signup is disabled.");
        }

        if (!string.Equals(operation, "SignIn", StringComparison.OrdinalIgnoreCase) ||
            !ReturnUrlValidator.IsSafe(returnUrl) ||
            !DelegationSignatureValidator.IsValid(options.ValidationKey, salt ?? string.Empty, returnUrl!, signature ?? string.Empty))
        {
            return await TextAsync(request, HttpStatusCode.Unauthorized, "Invalid delegation request.");
        }

        var codeVerifier = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var codeChallenge = Base64UrlEncoder.Encode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(codeVerifier)));
        var nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));
        var protector = new DelegationStateProtector(options.ValidationKey);
        var state = protector.Protect(new DelegationState(
            returnUrl!,
            codeVerifier,
            nonce,
            DateTimeOffset.UtcNow.AddMinutes(5)));

        return Redirect(request, oidcClient.CreateAuthorizationUrl(state, nonce, codeChallenge));
    }

    [Function("DelegationCallback")]
    public async Task<HttpResponseData> CallbackAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "delegation/callback")] HttpRequestData request)
    {
        var query = System.Web.HttpUtility.ParseQueryString(request.Url.Query);
        var stateValue = query["state"];
        var code = query["code"];

        var protector = new DelegationStateProtector(options.ValidationKey);
        if (string.IsNullOrWhiteSpace(stateValue) || !protector.TryUnprotect(stateValue, out var state))
        {
            return await TextAsync(request, HttpStatusCode.BadRequest, "Invalid or expired sign-in state.");
        }

        if (!string.IsNullOrWhiteSpace(query["error"]))
        {
            logger.LogWarning("Keycloak returned an authorization error: {Error}", query["error"]);
            return await TextAsync(request, HttpStatusCode.Unauthorized, "Sign-in was not completed.");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return await TextAsync(request, HttpStatusCode.BadRequest, "The authorization code is missing.");
        }

        try
        {
            var identity = await oidcClient.ExchangeAndValidateAsync(code, state!, request.FunctionContext.CancellationToken);
            var userId = await apimClient.FindOrCreateAsync(identity, request.FunctionContext.CancellationToken);
            var token = await apimClient.GetSharedAccessTokenAsync(userId, request.FunctionContext.CancellationToken);
            var destination = $"{options.DeveloperPortalUrl}/signin-sso?token={Uri.EscapeDataString(token)}&returnUrl={Uri.EscapeDataString(state!.ReturnUrl)}";

            return Redirect(request, destination);
        }
        catch (Exception exception) when (exception is HttpRequestException or SecurityTokenException or InvalidOperationException)
        {
            logger.LogError(exception, "Delegated sign-in failed.");
            return await TextAsync(request, HttpStatusCode.BadGateway, "Sign-in could not be completed.");
        }
    }

    private static HttpResponseData Redirect(HttpRequestData request, string location)
    {
        var response = request.CreateResponse(HttpStatusCode.Found);
        response.Headers.Add("Location", location);
        response.Headers.Add("Cache-Control", "no-store");
        return response;
    }

    private static async Task<HttpResponseData> TextAsync(HttpRequestData request, HttpStatusCode status, string message)
    {
        var response = request.CreateResponse(status);
        response.Headers.Add("Cache-Control", "no-store");
        await response.WriteStringAsync(message);
        return response;
    }
}