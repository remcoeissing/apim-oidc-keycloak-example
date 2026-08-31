using System.Security.Cryptography;
using System.Text;

namespace Delegation.Core;

public static class ApimUserIdFactory
{
    public static string Create(string issuer, string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        var identity = Encoding.UTF8.GetBytes($"{issuer.TrimEnd('/')}\n{subject}");
        return $"kc-{Convert.ToHexString(SHA256.HashData(identity)).ToLowerInvariant()}";
    }
}