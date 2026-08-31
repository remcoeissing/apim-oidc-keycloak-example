using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Delegation.Core;

public sealed record DelegationState(
    string ReturnUrl,
    string CodeVerifier,
    string Nonce,
    DateTimeOffset ExpiresAtUtc);

public sealed class DelegationStateProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] KeyPurpose = Encoding.UTF8.GetBytes("apim-delegation-oidc-state-v1");
    private readonly byte[] encryptionKey;
    private readonly TimeProvider timeProvider;

    public DelegationStateProtector(string validationKey, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(validationKey);

        var keyMaterial = Convert.FromBase64String(validationKey);
        encryptionKey = HMACSHA256.HashData(keyMaterial, KeyPurpose);
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Protect(DelegationState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(state);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(encryptionKey, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, KeyPurpose);

        return string.Join('.', Base64Url.Encode(nonce), Base64Url.Encode(ciphertext), Base64Url.Encode(tag));
    }

    public bool TryUnprotect(string protectedState, out DelegationState? state)
    {
        state = null;

        try
        {
            var parts = protectedState.Split('.');
            if (parts.Length != 3)
            {
                return false;
            }

            var nonce = Base64Url.Decode(parts[0]);
            var ciphertext = Base64Url.Decode(parts[1]);
            var tag = Base64Url.Decode(parts[2]);
            if (nonce.Length != NonceSize || tag.Length != TagSize)
            {
                return false;
            }

            var plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(encryptionKey, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, KeyPurpose);

            state = JsonSerializer.Deserialize<DelegationState>(plaintext);
            return state is not null &&
                   state.ExpiresAtUtc > timeProvider.GetUtcNow() &&
                   ReturnUrlValidator.IsSafe(state.ReturnUrl) &&
                   !string.IsNullOrWhiteSpace(state.CodeVerifier) &&
                   !string.IsNullOrWhiteSpace(state.Nonce);
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            state = null;
            return false;
        }
    }
}

internal static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += (padded.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty
        };

        return Convert.FromBase64String(padded);
    }
}