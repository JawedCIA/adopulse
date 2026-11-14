using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Auth;

/// <summary>Checks a presented PAT against the configured one without leaking timing information.</summary>
public sealed class PatValidator(IOptions<MockAdoOptions> options)
{
    private readonly byte[] _expectedHash = Hash(options.Value.Pat);

    public bool IsValid(string candidate)
    {
        // Hashing first makes both inputs the same length; FixedTimeEquals then compares every byte.
        return CryptographicOperations.FixedTimeEquals(_expectedHash, Hash(candidate));
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
