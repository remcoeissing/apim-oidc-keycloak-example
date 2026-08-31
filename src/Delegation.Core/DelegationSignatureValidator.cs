using System.Security.Cryptography;
using System.Text;

namespace Delegation.Core;

public static class DelegationSignatureValidator
{
    public static bool IsValid(string validationKey, string salt, string returnUrl, string signature)
    {
        if (string.IsNullOrWhiteSpace(validationKey) ||
            string.IsNullOrWhiteSpace(salt) ||
            string.IsNullOrWhiteSpace(returnUrl) ||
            string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        try
        {
            var key = Convert.FromBase64String(validationKey);
            var suppliedSignature = Convert.FromBase64String(signature);
            var payload = Encoding.UTF8.GetBytes($"{salt}\n{returnUrl}");
            var expectedSignature = HMACSHA512.HashData(key, payload);

            return CryptographicOperations.FixedTimeEquals(expectedSignature, suppliedSignature);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}