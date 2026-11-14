using System.Security.Cryptography;
using System.Text;

namespace AdoPulse.MockAdo.Auth;

/// <summary>Compares a presented secret with the expected one without leaking length or position through timing.</summary>
public sealed class SecretComparer(string expected)
{
    private readonly byte[] _expectedHash = Hash(expected);

    public bool Matches(string? candidate) =>
        CryptographicOperations.FixedTimeEquals(_expectedHash, Hash(candidate ?? ""));

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
