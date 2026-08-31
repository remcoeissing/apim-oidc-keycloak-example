using System.Security.Cryptography;
using System.Text;
using Delegation.Core;
using Xunit;

namespace Delegation.Core.Tests;

public sealed class DelegationProtocolTests
{
    private const string ValidationKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    [Fact]
    public void SignatureValidatorAcceptsDocumentedApimSignature()
    {
        const string salt = "request-salt";
        const string returnUrl = "/apis";
        var signature = Convert.ToBase64String(HMACSHA512.HashData(
            Convert.FromBase64String(ValidationKey),
            Encoding.UTF8.GetBytes($"{salt}\n{returnUrl}")));

        Assert.True(DelegationSignatureValidator.IsValid(ValidationKey, salt, returnUrl, signature));
        Assert.False(DelegationSignatureValidator.IsValid(ValidationKey, salt, "/products", signature));
    }

    [Theory]
    [InlineData("/apis")]
    [InlineData("/products/starter?tab=apis")]
    public void ReturnUrlValidatorAcceptsRelativePortalPaths(string returnUrl) =>
        Assert.True(ReturnUrlValidator.IsSafe(returnUrl));

    [Theory]
    [InlineData("https://attacker.invalid/")]
    [InlineData("//attacker.invalid/")]
    [InlineData("/\\attacker.invalid")]
    [InlineData("")]
    public void ReturnUrlValidatorRejectsUnsafePaths(string returnUrl) =>
        Assert.False(ReturnUrlValidator.IsSafe(returnUrl));

    [Fact]
    public void StateProtectorRoundTripsUnexpiredStateAndRejectsTampering()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 8, 28, 12, 0, 0, TimeSpan.Zero));
        var protector = new DelegationStateProtector(ValidationKey, clock);
        var expected = new DelegationState("/apis", "verifier", "nonce", clock.GetUtcNow().AddMinutes(5));

        var protectedState = protector.Protect(expected);

        Assert.True(protector.TryUnprotect(protectedState, out var actual));
        Assert.Equal(expected, actual);
        Assert.False(protector.TryUnprotect(protectedState + "x", out _));
    }

    [Fact]
    public void StateProtectorRejectsExpiredState()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 8, 28, 12, 0, 0, TimeSpan.Zero));
        var protector = new DelegationStateProtector(ValidationKey, clock);
        var protectedState = protector.Protect(
            new DelegationState("/apis", "verifier", "nonce", clock.GetUtcNow().AddSeconds(-1)));

        Assert.False(protector.TryUnprotect(protectedState, out _));
    }

    [Fact]
    public void UserIdIsStableOpaqueAndWithinApimLimit()
    {
        var first = ApimUserIdFactory.Create("https://identity.example/realms/apim/", "user-123");
        var second = ApimUserIdFactory.Create("https://identity.example/realms/apim", "user-123");

        Assert.Equal(first, second);
        Assert.StartsWith("kc-", first);
        Assert.True(first.Length <= 80);
        Assert.DoesNotContain("user-123", first);
    }

    private sealed class FixedTimeProvider(DateTimeOffset value) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => value;
    }
}